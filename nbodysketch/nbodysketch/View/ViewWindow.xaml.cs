using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

using NBodyLib;

namespace nbodysketch.View
{
    /// <summary>one snapshot handed from the computing thread to the window</summary>
    public class Frame
    {
        public double t, ekin, epot;
        public int N;
        public double[] x, y, m;
    }

    /// <summary>
    /// combined live/playback window; rendering follows the 2012 SimplePlayer
    /// (Canvas of dots at mid +/- 200*pos) with trails and energy readout added.
    /// </summary>
    public partial class ViewWindow : Window
    {
        // playback
        List<EulerState> states;
        int playIndex = 0;

        // live
        BlockingCollection<Frame> liveFrames;
        bool liveMode;
        Program.Scenario scenario;
        string currentIntegrator;
        System.Threading.CancellationTokenSource runCts;
        System.Threading.Tasks.Task simTask;
        bool initializingRun;

        DispatcherTimer timer;
        Frame last;
        double etotStart = double.NaN;

        Polyline[] trails;          // null or empty => no trails (many bodies)
        int trailN;
        bool trailOn = true;
        bool trailBroken;           // trails no longer match current scale

        double scale = 200.0;       // SimplePlayer's original scale factor
        bool fitted;
        int speed = 1;

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static readonly string[] Palette =
            { "#f97316", "#2dd4bf", "#a78bfa", "#f43f5e", "#84cc16", "#38bdf8", "#eab308", "#c084fc" };
        static readonly Brush[] PaletteBrushes = MakePalette();
        static readonly Brush ManyBodies = Freeze(Color.FromRgb(0xd8, 0xd8, 0xd8));

        static Brush[] MakePalette()
        {
            var b = new Brush[Palette.Length];
            for (int i = 0; i < b.Length; i++)
                b[i] = Freeze((Color)ColorConverter.ConvertFromString(Palette[i]));
            return b;
        }

        static Brush Freeze(Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        // ---- playback of a stored simulation ----
        public ViewWindow(string file)
        {
            InitializeComponent();
            liveMode = false;
            Title = "nbodysketch — Wiedergabe · " + file;
            ReadStates(file);
            StartTimer();
        }

        // ---- live view: the window owns the computation and can restart it ----
        // (internal: Program is the assembly-internal entry point and owns Scenario)
        internal ViewWindow(Program.Scenario s, string integratorName)
        {
            InitializeComponent();
            liveMode = true;
            scenario = s;
            currentIntegrator = integratorName;
            Title = "nbodysketch — live · speichert nach " + s.stateFileName;

            RestartButton.Visibility = Visibility.Visible;
            IntegratorLabel.Visibility = Visibility.Visible;
            IntegratorBox.Visibility = Visibility.Visible;
            initializingRun = true;
            foreach (var name in Program.IntegratorNames)
                IntegratorBox.Items.Add(name);
            IntegratorBox.SelectedItem = integratorName;
            initializingRun = false;

            Closed += (sender, e) => StopCurrentRun();
            StartTimer();
            StartRun();
        }

        void StartRun()
        {
            StopCurrentRun();

            var framesForRun = new BlockingCollection<Frame>(4096);
            liveFrames = framesForRun;
            var cts = new System.Threading.CancellationTokenSource();
            runCts = cts;

            last = null;
            etotStart = double.NaN;
            fitted = false;
            ResetTrails();
            DotsCanvas.Children.Clear();
            PlayButton.IsChecked = true;

            var startState = Program.CreateStartState(scenario);
            var integrator = Program.CreateIntegrator(currentIntegrator, startState);
            Info.Text = currentIntegrator + " · rechne…";

            simTask = System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    Program.RunSimulation(integrator, startState, scenario.tMax, scenario.delta, scenario.stateFileName,
                        (st, ek, ep) =>
                        {
                            if (cts.IsCancellationRequested)
                                return;
                            var f = new Frame { t = st.t, ekin = ek, epot = ep, N = st.N };
                            f.x = new double[st.N];
                            f.y = new double[st.N];
                            f.m = new double[st.N];
                            for (int i = 0; i < st.N; i++)
                            {
                                f.x[i] = st.r[i][0];
                                f.y[i] = st.r[i][1];
                                f.m[i] = st.m[i];
                            }
                            try
                            {
                                framesForRun.Add(f, cts.Token); // unblocks if the run is cancelled
                            }
                            catch (Exception)
                            {
                            }
                        },
                        () => cts.IsCancellationRequested);
                }
                finally
                {
                    framesForRun.CompleteAdding();
                }
            });
        }

        void StopCurrentRun()
        {
            var cts = runCts;
            var task = simTask;
            if (null != cts)
                cts.Cancel();
            if (null != task)
            {
                try
                {
                    task.Wait(); // one integrator step at most; keeps the data file unlocked
                }
                catch (Exception)
                {
                }
            }
        }

        void StartTimer()
        {
            timer = new DispatcherTimer(TimeSpan.FromMilliseconds(30), DispatcherPriority.Render, OnTick, Dispatcher);
            timer.Start();
        }

        double MidX { get { return DotsCanvas.ActualWidth / 2.0; } }
        double MidY { get { return DotsCanvas.ActualHeight / 2.0; } }

        void OnTick(object sender, EventArgs e)
        {
            bool playing = PlayButton.IsChecked == true;

            if (liveMode)
            {
                if (playing)
                {
                    // pace consumption like playback; the bounded queue throttles
                    // the computing task when the window lags behind
                    Frame f;
                    for (int k = 0; k < 3 * speed; k++)
                    {
                        if (!liveFrames.TryTake(out f))
                            break;
                        last = f;
                        EnsureTrails(f.N);
                        AddTrail(f);
                    }
                }
                if (null != last)
                {
                    if (double.IsNaN(etotStart))
                        etotStart = last.ekin + last.epot; // first frame at t=0
                    EnsureFit(last);
                    Render(last, last.ekin + last.epot);
                    Info.Text = FormatEnergy(last);
                }
                if (null != simTask && simTask.IsCompleted && liveFrames.IsAddingCompleted && 0 == liveFrames.Count)
                    Info.Text = "fertig · " + currentIntegrator + " · " + (null != last ? FormatEnergy(last) : "");
                return;
            }

            // playback
            if (!playing || null == states || 0 == states.Count)
                return;

            int step = 3 * speed;
            EulerState st = null;
            for (int k = 0; k < step; k++)
            {
                if (playIndex >= states.Count)
                {
                    playIndex = 0;
                    ResetTrails();
                }
                st = states[playIndex];
                var f = FrameOf(st);
                EnsureTrails(f.N);
                AddTrail(f);
                last = f;
                playIndex++;
            }
            EnsureFit(last);
            Render(last, st.Etot());
            Info.Text = FormatEnergy(last) + "  ·  Zustand " + (playIndex - 1) + "/" + states.Count;
        }

        static Frame FrameOf(EulerState s)
        {
            var f = new Frame { t = s.currentTime, N = s.N };
            f.x = new double[s.N];
            f.y = new double[s.N];
            f.m = new double[s.N];
            for (int i = 0; i < s.N; i++)
            {
                f.x[i] = s.r[i][0];
                f.y[i] = s.r[i][1];
                f.m[i] = s.m[i];
            }
            f.ekin = s.Ekin();
            f.epot = s.Epot();
            return f;
        }

        string FormatEnergy(Frame f)
        {
            double etot = f.ekin + f.epot;
            string de = double.IsNaN(etotStart) ? "" : "  ΔE=" + (etot - etotStart).ToString("G3", Inv);
            return "t=" + f.t.ToString("F2", Inv) + "  Etot=" + etot.ToString("G9", Inv) + de;
        }

        void EnsureFit(Frame f)
        {
            if (fitted || MidX < 10 || MidY < 10)
                return;
            double extent = 0.5;
            for (int i = 0; i < f.N; i++)
            {
                if (Math.Abs(f.x[i]) > extent) extent = Math.Abs(f.x[i]);
                if (Math.Abs(f.y[i]) > extent) extent = Math.Abs(f.y[i]);
            }
            scale = Math.Min(MidX, MidY) * 0.9 / extent;
            fitted = true;
        }

        double ScreenX(Frame f, int i) { return MidX + scale * f.x[i]; }
        double ScreenY(Frame f, int i) { return MidY - scale * f.y[i]; }

        void EnsureTrails(int N)
        {
            if (null != trails)
                return;
            trails = new Polyline[0];
            if (N <= 16 && trailOn)
            {
                trails = new Polyline[N];
                for (int i = 0; i < N; i++)
                {
                    var line = new Polyline
                    {
                        Stroke = PaletteBrushes[i % PaletteBrushes.Length],
                        StrokeThickness = 1.3,
                        Opacity = 0.75,
                        StrokeLineJoin = PenLineJoin.Round
                    };
                    trails[i] = line;
                    TrailCanvas.Children.Add(line);
                }
                trailN = N;
            }
        }

        void AddTrail(Frame f)
        {
            if (!trailOn || null == trails || 0 == trails.Length || trailBroken)
                return;
            for (int i = 0; i < trailN && i < f.N; i++)
                trails[i].Points.Add(new Point(ScreenX(f, i), ScreenY(f, i)));
        }

        void ResetTrails()
        {
            TrailCanvas.Children.Clear();
            trails = null;
            trailN = 0;
            trailBroken = false;
        }

        void Render(Frame f, double etot)
        {
            DotsCanvas.Children.Clear();
            bool colored = null != trails && trails.Length > 0;
            for (int i = 0; i < f.N; i++)
            {
                double w = Math.Max(2.0, 5.0 * f.m[i]);
                var dot = new Ellipse
                {
                    Width = w,
                    Height = w,
                    Fill = colored ? PaletteBrushes[i % PaletteBrushes.Length] : ManyBodies
                };
                Canvas.SetLeft(dot, ScreenX(f, i) - w / 2.0);
                Canvas.SetTop(dot, ScreenY(f, i) - w / 2.0);
                DotsCanvas.Children.Add(dot);
            }
            if (!liveMode || double.IsNaN(etotStart))
                return;
        }

        void ReadStates(string fileName)
        {
            states = new List<EulerState>();
            Console.WriteLine("Reading from \"{0}\"", fileName);
            try
            {
                using (var file = new FileStream(fileName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var reader = new StreamReader(file, true))
                {
                    while (!reader.EndOfStream)
                    {
                        try
                        {
                            states.Add(new EulerState(reader));
                        }
                        catch (Exception exc)
                        {
                            Info.Text = exc.Message;
                            PlayButton.IsChecked = false;
                            break;
                        }
                    }
                }
            }
            catch (Exception exc)
            {
                Info.Text = "Kann nicht lesen: " + exc.Message;
                PlayButton.IsChecked = false;
                return;
            }
            if (states.Count > 0)
                etotStart = states[0].Etot();
            else
                Info.Text = "Datei leer: " + fileName;
        }

        // ---- controls ----
        private void IntegratorBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!liveMode || initializingRun)
                return;
            var name = IntegratorBox.SelectedItem as string;
            if (null == name || name == currentIntegrator)
                return;
            currentIntegrator = name;
            StartRun();
        }

        private void RestartButton_Click(object sender, RoutedEventArgs e)
        {
            if (liveMode)
                StartRun();
        }

        private void SpeedButton_Click(object sender, RoutedEventArgs e)
        {
            speed = 1 == speed ? 3 : 8 == speed ? 1 : 8;
            SpeedButton.Content = "Tempo " + speed + "×";
        }

        private void TrailButton_Click(object sender, RoutedEventArgs e)
        {
            trailOn = TrailButton.IsChecked == true;
            ResetTrails();
            if (null != last)
                EnsureTrails(last.N);
        }

        private void FitButton_Click(object sender, RoutedEventArgs e)
        {
            fitted = false;
            if (null != last)
                EnsureFit(last);
            ResetTrails();
            if (null != last)
                EnsureTrails(last.N);
        }

        private void ZoomWheel(object sender, MouseWheelEventArgs e)
        {
            double factor = e.Delta > 0 ? 1.15 : 1.0 / 1.15;
            scale = Math.Max(2.0, Math.Min(20000.0, scale * factor));
            fitted = true;
            ResetTrails();
            if (null != last)
                EnsureTrails(last.N);
            if (null != last)
                Render(last, last.ekin + last.epot);
        }
    }
}
