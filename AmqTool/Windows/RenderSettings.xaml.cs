using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace AmqTool
{
    /// <summary>
    /// How many jobs render at once, with what that means for the current jobs list on this PC.
    /// Everything is applied right away (like the 2 pass switch in the ffmpeg settings), so there's no Save.
    /// </summary>
    public partial class RenderSettings : Window
    {
        public class Option
        {
            public int Count { get; set; }
            public string Time { get; set; }
            public string Speed { get; set; }
            public double Cpu { get; set; }
            public string CpuText { get; set; }
            public string Note { get; set; }
            public Brush NoteBrush { get; set; }
            public FontWeight NoteWeight { get; set; }
            public override string ToString() => $"{Count} at once"; // what screen readers read
        }

        readonly List<AmqJob> jobs;
        readonly RenderProgress progress;
        static WindowProps Conf => MainWindow.config.conf.WindowProps;
        bool filling;

        /// <param name="unfinishedJobs">what Start jobs would render</param>
        /// <param name="progress">if they're rendering right now, otherwise null</param>
        public RenderSettings(IEnumerable<AmqJob> unfinishedJobs, RenderProgress progress)
        {
            InitializeComponent();
            jobs = unfinishedJobs.ToList();
            this.progress = progress;
            filling = true;
            TwoPass.IsChecked = Conf.Use2PassEnc;
            Fill();
        }

        void Fill()
        {
            int cores = RenderEstimate.Cores, threads = RenderEstimate.Threads;
            var ram = RenderEstimate.RamGb();
            double freeRam = ram.Item2;
            if (freeRam > 0 && progress != null) freeRam += progress.JobsRunning * RenderEstimate.RamPerRenderGb; // they have theirs already
            bool twoPass = Conf.Use2PassEnc;
            var solo = jobs.Select(j => RenderEstimate.SoloSeconds(j, twoPass, Conf.RenderSpeeds)).ToList();

            var options = new List<Option>();
            for (int n = 1; n <= RenderEstimate.MaxAtOnce; n++)
            {
                double time = progress != null ? progress.TimeLeft(n) : RenderEstimate.TimeFor(new double[0], solo, n);
                double cpu = RenderEstimate.CpuLoad(n, threads) * 100;
                var o = new Option
                {
                    Count = n,
                    Time = jobs.Count == 0 ? "-" : (time < 50 ? "" : "~") + RenderEstimate.Friendly(time),
                    Speed = n == 1 ? "1x" : $"{RenderEstimate.Speedup(n, cores, threads):0.0}x",
                    Cpu = cpu,
                    CpuText = $"~{Math.Round(cpu / 5) * 5:0}%",
                    NoteWeight = FontWeights.Normal,
                };
                switch (RenderEstimate.AdviceFor(n, cores, threads, freeRam))
                {
                    case RenderEstimate.Advice.Recommended:
                        o.Note = "Recommended";
                        o.NoteBrush = Brush("#17e647");
                        o.NoteWeight = FontWeights.SemiBold;
                        break;
                    case RenderEstimate.Advice.WhenAway:
                        o.Note = "Good while you're not using the PC";
                        o.NoteBrush = Brush("#ffe24d");
                        break;
                    case RenderEstimate.Advice.NotWorthIt:
                        o.Note = "Not advised: hardly any faster";
                        o.NoteBrush = Brush("#ff8a80");
                        break;
                    case RenderEstimate.Advice.NotEnoughRam:
                        o.Note = "Not advised: not enough free RAM";
                        o.NoteBrush = Brush("#ff8a80");
                        break;
                    default:
                        o.Note = n == 1 ? "One by one, the PC stays free" : "The PC stays free for other things";
                        o.NoteBrush = Brush("#bbb");
                        break;
                }
                options.Add(o);
            }

            filling = true;
            Options.ItemsSource = options;
            Options.SelectedIndex = MainWindow.JobsAtOnce - 1;
            filling = false;

            TimeHeader.Text = progress != null ? "Time left" : "Your list takes";
            ListInfo.Text = InfoAboutList();
            PcInfo.Text = $"This PC: {cores} cores / {threads} threads" + (ram.Item1 > 0 ? $", {ram.Item2:0} of {ram.Item1:0} GB RAM free" : "")
                + ". One render keeps about 4 threads busy and needs about 0.5 GB RAM. The quality is the same no matter how many run at once.";
            EstimateInfo.Text = KnowsSpeeds(twoPass)
                ? "The times are based on how fast your last renders were."
                : $"The times are a rough guess: AmqTool learns how fast this PC is when it renders {(twoPass ? "with 2 pass" : "with 1 pass")}.";
        }

        string InfoAboutList()
        {
            var right = progress != null
                ? " Changes count right away: with more at once the next jobs start now, with fewer the running ones still finish."
                : "";
            if (jobs.Count == 0) return "There's nothing to render in the jobs list right now." + right;
            double video = jobs.Sum(j => RenderEstimate.VideoSeconds(j));
            var ret = $"{(progress != null ? "Still" : "Your list has")} {jobs.Count} job{(jobs.Count == 1 ? "" : "s")} to {(progress != null ? "finish" : "render")}, {Length(video)} of video.";
            if (jobs.Count < RenderEstimate.MaxAtOnce) ret += jobs.Count == 1 ? " More at once doesn't help with a single job." : $" More than {jobs.Count} at once doesn't help this time.";
            return ret + right;
        }

        bool KnowsSpeeds(bool twoPass)
        {
            var needed = jobs.SelectMany(j => RenderEstimate.Qualities(j)).Where(q => q != "mp3").Distinct().DefaultIfEmpty("720");
            return Conf.RenderSpeeds != null && needed.All(q => Conf.RenderSpeeds.ContainsKey(RenderEstimate.SpeedKey(q, twoPass)));
        }

        static string Length(double seconds)
        {
            var t = TimeSpan.FromSeconds(Math.Round(seconds));
            return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
        }

        static Brush Brush(string hex) => (Brush)new BrushConverter().ConvertFrom(hex);

        private void Options_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (filling || Options.SelectedIndex < 0) return;
            Conf.JobsAtOnce = Options.SelectedIndex + 1;
        }

        private void TwoPass_Changed(object sender, RoutedEventArgs e)
        {
            if (filling) return;
            Conf.Use2PassEnc = TwoPass.IsChecked == true;
            Fill();
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape || e.Key == Key.Enter) Close();
        }
    }
}
