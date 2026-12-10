using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

using VectorLib;

namespace NBodyLib
{

    public interface INBodyState
    {
        double t { get; }
        int N { get; }
        double G { get; }
        double eps { get; } // softening length

        IList<double> m { get; }
        IList<Vector3> r { get; }
        IList<Vector3> v { get; }
    }

    public static class INBodyStateExtensions
    {

        static public Vector3 A_onFirstFromSecond(this INBodyState s, int first, int second)
        {
          
            var r1 = s.r[first];
            var r2 = s.r[second];

            var Rdiff = r2 - r1;

            double R2 = Rdiff * Rdiff;
            double R = Math.Sqrt(R2);
            var eps = s.eps;
            double eps2 = eps * eps;

            double factor = s.m[second] * s.G / (R * (R2 + eps*eps) );

            Rdiff *= factor;
            return Rdiff;
        }

        static public Vector3 A_onFirstFromAll(this INBodyState s, int first)
        {
            var N = s.N;

            var tmp = new Vector3();

            Vector3 acc = s.A_onFirstFromSecond(first, 0);

            for (int i = 1; i < N; i++) acc += s.A_onFirstFromSecond(first, i);

            return acc;
        }

        public static Vector3[] ComputeAccelerationVectorDirect(this INBodyState s)
        {
            var N = s.N;
            var accVector = new Vector3[N];

            // compute accelerations
            Parallel.For(0, N, i =>
            {
                accVector[i] = new Vector3();
                var avi = accVector[i];
                for (int j = 0; j < N; j++)
                    if (j != i)
                    {
                        var a = s.A_onFirstFromSecond(i, j);
                        avi.c0 += a.c0;
                        avi.c1 += a.c1;
                        avi.c2 += a.c2;
                    }
            });
            
            return accVector;
        }

        public static void Serialize(this INBodyState s, double? ekin, double? epot, StringBuilder sb)
        {
            sb.AppendLine(s.t.ToString(CultureInfo.InvariantCulture) + " # t");
            sb.AppendLine(s.N.ToString(CultureInfo.InvariantCulture) + " # N");
            sb.AppendLine(s.G.ToString(CultureInfo.InvariantCulture) + " # G");
            sb.AppendLine(s.eps.ToString(CultureInfo.InvariantCulture) + " # eps");
            ekin = ekin ?? s.Ekin();
            epot = epot ?? s.Epot();
            sb.AppendLine(ekin.Value.ToString(CultureInfo.InvariantCulture) + " # Ekin");
            sb.AppendLine(epot.Value.ToString(CultureInfo.InvariantCulture) + " # Epot");
            foreach (var m in s.m)
                sb.AppendLine(m.ToString());
            foreach (var r in s.r)
                sb.AppendLine(r.ToString());
            foreach (var v in s.v)
                sb.AppendLine(v.ToString());
        }



        static public double Etot(this INBodyState state)
        {
            double ekin = Ekin(state);
            double epot = Epot(state);
            return ekin + epot;
        }

        static public double Ekin(this INBodyState state)
        {
            var N = state.N;
            // PLINQ Sum: thread-safe reduction; the original 2012 code summed into a
            // shared double from Parallel.For, which is a data race.
            double ekin = System.Linq.Enumerable.Range(0, N).AsParallel().Sum(i =>
            {
                var v = state.v[i];
                double m = state.m[i];
                return m * (v * v);
            });
            ekin *= 0.5;
            return ekin;
        }

        static public double Epot(this INBodyState state)
        {
            var N = state.N;
            var eps2 = state.eps * state.eps;

            double epot = System.Linq.Enumerable.Range(0, N - 1).AsParallel().Sum(i =>
            {
                double local = 0.0;
                var ri = state.r[i];
                var mi = state.m[i];
                // original 2012 code looped j != i, counting each pair twice
                // (factor-2 error vs the Newtonian potential); sum i < j only.
                for (int j = i + 1; j < N; j++)
                {
                        var rj = state.r[j];
                        double d0 = rj.c0 - ri.c0;
                        double d1 = rj.c1 - ri.c1;
                        double d2 = rj.c2 - ri.c2;
                        local += mi * state.m[j] / Math.Sqrt(d0 * d0 + d1 * d1 + d2 * d2 + eps2);
                    }
                return local;
            });

            epot *= -state.G;

            return epot;
        }
    }

    public interface INBodyIntegrator
    {
        /// <summary>
        /// currentState should be available for at least [currentTMin;currentTMax]
        /// </summary>
        double currentTMin { get; }
        double currentTMax { get; }

        INBodyState currentState(double t);

        void Progress(double dt);
    }
}