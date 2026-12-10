using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.IO;
using System.Globalization;
using System.Collections.Concurrent;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Serialization;

using NBodyLib;
using VectorLib;

namespace nbodysketch
{
    class Program
    {
        static volatile bool cancelled = false;

        // integrators selectable via -i (CLI) and the live window's menu
        public static readonly string[] IntegratorNames =
            { "euler", "leapfrog", "rk2", "rk4", "yo4", "yo6", "yo8", "ms2", "ms4", "ms4pc", "ms6", "ms8" };

        // all run parameters together, so the live window can restart
        // runs (integrator switch, "Neu starten") without the CLI again
        public class Scenario
        {
            public int N = 1000;
            public double G = 1.0;
            public double mass = 1.0;
            public double softeningLength = 0.1;
            public double tMax = 240.0;
            public double delta = 0.001;
            public string startup = "ring";
            public string stateFileName = null;
        }

        public static EulerState CreateStartState(Scenario sc)
        {
            var startState = new EulerState(sc.N, gravitationalConstant: sc.G, defaultMass: sc.mass, softeningLength: sc.softeningLength);
            switch (sc.startup)
            {
                case "two": StartUp_TwoOnCircle(startState); break;
                case "eight": StartUp_ThreeOnEight(startState); break;
                case "collapse": StartUp_ColdCollapse8(startState); break;
                default: StartUp_Ring(sc.N, startState); break;
            }
            return startState;
        }

        public static INBodyIntegrator CreateIntegrator(string name, EulerState startState)
        {
            switch (name)
            {
                case "euler": return new EulerIntegrator(startState);
                case "leapfrog": return new LeapFrogIntegrator(startState);
                case "rk2": return new RungeKuttaIntegrator(startState, RungeKuttaIntegrator.Flavor.rk2);
                case "rk4": return new RungeKuttaIntegrator(startState, RungeKuttaIntegrator.Flavor.rk4);
                case "yo4": return new RungeKuttaIntegrator(startState, RungeKuttaIntegrator.Flavor.yo4);
                case "yo6": return new RungeKuttaIntegrator(startState, RungeKuttaIntegrator.Flavor.yo6);
                case "yo8": return new RungeKuttaIntegrator(startState, RungeKuttaIntegrator.Flavor.yo8);
                case "ms2": return new MultiStepIntegrator(startState, MultiStepIntegrator.Flavor.ms2);
                case "ms4": return new MultiStepIntegrator(startState, MultiStepIntegrator.Flavor.ms4);
                case "ms4pc": return new MultiStepIntegrator(startState, MultiStepIntegrator.Flavor.ms4pc);
                case "ms6": return new MultiStepIntegrator(startState, MultiStepIntegrator.Flavor.ms6);
                case "ms8": return new MultiStepIntegrator(startState, MultiStepIntegrator.Flavor.ms8);
                default: throw new ArgumentOutOfRangeException("name", "unknown integrator \"" + name + "\"");
            }
        }

        [STAThread]
        static void Main(string[] args)
        {

            try
            {
                // throws IOException when stdout/stdin are redirected (pipes, CI)
                Console.TreatControlCAsInput = false;
            }
            catch (IOException) { }
            Console.CancelKeyPress += (s, ev) =>
            {
                Console.WriteLine("Ctrl+C pressed");
                ev.Cancel = true;
                cancelled = true;
            };



            //Vector3.Test();

            int N = 1000;
            double G = 1.0;
            double mass = 1.0;
            double softeningLength = 0.1;
            double tMax = 240.0;
            double delta = 0.001;
            string startup = "ring";
            string integratorName = "leapfrog";  // the original 2012 choice
            string outFile = null;      // default stays %TEMP%\data.txt, as in 2012
            bool show = false;          // live window while computing
            bool play = false;          // replay a stored simulation
            string playFile = null;
            for (int a = 0; a < args.Length; )
            {
                switch (args[a])
                {
                    case "-n": N = Int32.Parse(args[a + 1], CultureInfo.InvariantCulture); a += 2; break;
                    case "-t": tMax = Double.Parse(args[a + 1], CultureInfo.InvariantCulture); a += 2; break;
                    case "-d": delta = Double.Parse(args[a + 1], CultureInfo.InvariantCulture); a += 2; break;
                    case "-e": softeningLength = Double.Parse(args[a + 1], CultureInfo.InvariantCulture); a += 2; break;
                    case "-s": startup = args[a + 1]; a += 2; break;
                    case "-i": integratorName = args[a + 1]; a += 2; break;
                    case "-o": outFile = args[a + 1]; a += 2; break;
                    case "--show": show = true; a++; break;
                    case "--play":
                        play = true;
                        if (a + 1 < args.Length && !args[a + 1].StartsWith("-"))
                        {
                            playFile = args[a + 1];
                            a += 2;
                        }
                        else a++;
                        break;
                    case "-h":
                    case "--help":
                        Usage();
                        return;
                    default:
                        a++;
                        break;
                }
            }
            string stateFileName = null == outFile ? Path.Combine(Path.GetTempPath(), "data.txt") : outFile;
            var scenario = new Scenario
            {
                N = N,
                G = G,
                mass = mass,
                softeningLength = softeningLength,
                tMax = tMax,
                delta = delta,
                startup = startup,
                stateFileName = stateFileName
            };

            if (Array.IndexOf(IntegratorNames, integratorName) < 0)
            {
                Console.Error.WriteLine("unknown integrator \"{0}\"; valid: {1}", integratorName, string.Join(", ", IntegratorNames));
                return;
            }

            try
            {
                CreateStartState(scenario); // cheap early check that -n and -s fit together
            }
            catch (Exception exc)
            {
                Console.Error.WriteLine(exc.Message);
                return;
            }

            if (play)
            {
                var playApp = new System.Windows.Application();
                playApp.Run(new View.ViewWindow(playFile ?? stateFileName));
                return;
            }

            if (!show)
            {
                var startState = CreateStartState(scenario);
                RunSimulation(CreateIntegrator(integratorName, startState), startState, scenario.tMax, scenario.delta, scenario.stateFileName, null, () => cancelled);
            }
            else
            {
                // live view: the window owns the run and can restart it
                // (integrator menu, "Neu starten"); it stops the computation on close
                var liveApp = new System.Windows.Application();
                liveApp.Run(new View.ViewWindow(scenario, integratorName));
            }

            if (System.Diagnostics.Debugger.IsAttached)
            {
                Console.Error.WriteLine("Press ENTER to finish.");
                Console.ReadLine();
            }
        }

        private static void Usage()
        {
            Console.WriteLine("usage: nbodysketch [-n N] [-t tMax] [-d dt] [-e eps] [-s ring|two|eight|collapse] [-i integrator] [-o file]");
            Console.WriteLine("  integrators: " + string.Join(", ", IntegratorNames) + "  (default leapfrog)");
            Console.WriteLine("  (no flag)       compute headless, store states to %TEMP%\\data.txt (original behaviour)");
            Console.WriteLine("  --show          compute and show the simulation live in a window");
            Console.WriteLine("  --play [file]   replay a stored simulation in a window (default %TEMP%\\data.txt)");
        }

        // simulation loop as in the original 2012 Main; onStateSaved (live mode) receives
        // every state exactly when it was written to the data file
        public static void RunSimulation(INBodyIntegrator integrator, INBodyState startState,
            double tMax, double delta, string stateFileName, Action<INBodyState, double, double> onStateSaved,
            Func<bool> stop)
        {
            Exception caught = null;

            double oldTime;
            double newTime;
            INBodyState newState;
            double ekin_start = startState.Ekin();
            double epot_start = startState.Epot();
            double etot_start = ekin_start + epot_start;

            double ekin;
            double epot;
            double etot;

            int count = 0;

            Console.Error.WriteLine("Storing to \"{0}\"", stateFileName);

            const int printModulus = 50;
            const int saveModulus = 10;

            var timeProgress = new Stopwatch();
            var beginTime = DateTime.Now;

            try
            {
                using (var stateFile = new System.IO.FileStream(stateFileName, FileMode.Create, FileAccess.Write, FileShare.Read))
                using (var stateWriter = new StreamWriter(stateFile, Encoding.UTF8))
                {
                    stateWriter.AutoFlush = true;
                    
                    
                    while (!stop() && integrator.currentTMax < tMax)
                    {
                        oldTime = integrator.currentTMax;

                        timeProgress.Start();
                        integrator.Progress(delta);
                        timeProgress.Stop();

                        newTime = integrator.currentTMax;
                        newState = integrator.currentState(newTime);

                        if (0 == (count % saveModulus) || 0 == (count % printModulus))
                        {
                            ekin = newState.Ekin();
                            epot = newState.Epot();
                            etot = ekin + epot;

                            if (0 == (count % printModulus))
                            {
                                Console.WriteLine("t:{0} Ekin:{1} Epot:{2} Etot:{3} Ediff:{4}", newTime, ekin, epot, etot, etot - etot_start);
                            }

                            if (0 == count % saveModulus)
                            {
                                var sb = new StringBuilder();
                                newState.Serialize(ekin, epot, sb);
                                stateWriter.Write(sb.ToString());

                                if (null != onStateSaved)
                                    onStateSaved(newState, ekin, epot);
                            }
                        }

                        count++;
                    }
                }

                var endTime = DateTime.Now;
                var elapsedTime = endTime - beginTime;


                Console.Error.WriteLine("iterations per second: {0}", ((double)count) / elapsedTime.TotalSeconds);
                Console.Error.WriteLine("{0} seconds total time", elapsedTime.TotalSeconds);
                Console.Error.WriteLine("{0} seconds in Progress", timeProgress.Elapsed.TotalSeconds);
            }
            catch (Exception e)
            {
                caught = e;
            }
            finally
            {
            }

            if (null != caught)
            {
                Console.Error.WriteLine(caught.ToString());
            }
        }

        private static void StartUp_Ring(int N, EulerState startState)
        {
            var rand = new Random();
            for (int particle = 0; particle < N; particle++)
            {
                double angle = particle * 2.0 * Math.PI / (N - 2);
                double a = 0.01 * rand.NextDouble();
                double b = 0.01 * rand.NextDouble();
                double rFactor = 1.0 + (particle % 10) * 0.1; 
                startState.position[particle] = new Vector3(1.0 * Math.Sin(angle), 1.0 * Math.Cos(angle), 0.0) * rFactor;
                startState.velocity[particle] = new Vector3( a - 0.1 * Math.Cos(angle), b + 0.1 * Math.Sin(angle), 0.0) * rFactor * rFactor;
                //startState.position[particle] = new Vector3(2 - 4 * rand.NextDouble(), 2 - 4 * rand.NextDouble(), 0.0);
                //startState.velocity[particle] = new Vector3(0.0, 0.0, 0.0);
                startState.mass[particle] = 0.0005;
            }
        }

        private static void StartUp_TwoOnCircle(EulerState startState)
        {
            if (2 != startState.N)
                throw new ArgumentOutOfRangeException("Need two bodies here.");

            // two in a circle
            startState.position[0][0] = -1.0;
            startState.velocity[0][1] = -0.5;

            startState.position[1][0] = 1.0;
            startState.velocity[1][1] = 0.5;
        }

        private static void StartUp_ThreeOnEight(EulerState startState)
        {
            if (3 != startState.N)
                throw new ArgumentOutOfRangeException("Need three bodies here.");
            // three in an eight
            startState.position[0] = new Vector3(0.9700436, -0.24308753);
            startState.velocity[0] = new Vector3(0.466203685, 0.43236573);

            startState.position[1] = new Vector3(-0.9700436, 0.24308753);
            startState.velocity[1] = new Vector3(0.466203685, 0.43236573);

            startState.position[2] = new Vector3();
            startState.velocity[2] = new Vector3(-0.93240737, -0.86473146);
        }

        private static void StartUp_ColdCollapse8(EulerState startState)
        {
            if (8 != startState.N)
                throw new ArgumentOutOfRangeException("Need eight bodies here.");
            for (int i = 0; i < 8; i++)
            {
                double x = (i & 1) * 1.0;
                double y = (i & 2) * 0.5;
                double z = (i & 4) * 0.25;
                startState.position[i] = new Vector3(x, y, z);
                startState.velocity[i] = new Vector3();
                startState.mass[i] = 1.0 + i * 0.1;
            }
        }


        private static void CheckComputationOfEpot(INBodyState newState, double epot)
        {
            var revState = new LeapFrogState(newState as LeapFrogState);
            revState.position.Reverse();
            revState.velocity.Reverse();
            revState.mass.Reverse();
            var revEpot = revState.Epot();
            if (!CompareDouble(revEpot, epot))
            {
                Console.Error.WriteLine("Epot = {0}, Epot rev = {1}", epot, revEpot);
            }
        }

        private static bool CompareDouble(double left, double right, double delta = 1.0e-5)
        {
            Debug.Assert(delta > 0.0);

            var relativeError = Math.Abs(left - right) / (0.5 * (Math.Abs(left) + Math.Abs(right)));

            return relativeError < delta;
        }
    }
}
