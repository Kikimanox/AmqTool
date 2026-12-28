using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;

namespace AmqTool
{
    /// <summary>
    /// How far the litterbox upload of a job is. The yellow upload button shows it (JobsBTN_Uploading in App.xaml),
    /// Details is for the status bar. UI thread only.
    /// </summary>
    public class UploadProgress : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        readonly Stopwatch clock = new Stopwatch();
        readonly Queue<KeyValuePair<double, long>> recent = new Queue<KeyValuePair<double, long>>(); // time -> sent, the last seconds
        long total;
        long sent;

        /// <summary>false while it's waiting for its turn (one upload at a time)</summary>
        public bool Active { get; private set; }

        /// <summary>0..1</summary>
        public double Fraction => Active ? Math.Min(1, sent / (double)Math.Max(1, total)) : 0;

        /// <summary>"43%"</summary>
        public string Text => Active ? $"{Math.Floor(Fraction * 100):0}%" : "";

        /// <summary>"43% (3.2 of 7.5 MB, 1.2 MB/s, 4 s left)"</summary>
        public string Details
        {
            get
            {
                if (!Active) return "waiting for the upload before it";
                if (sent >= total) return $"{Text} ({Mb(total)} MB sent, waiting for litterbox to answer)";

                var first = recent.Peek();
                double seconds = clock.Elapsed.TotalSeconds - first.Key;
                double speed = seconds > 0.7 ? (sent - first.Value) / seconds : 0;
                if (speed < 1) return $"{Text} ({Mb(sent)} of {Mb(total)} MB)";

                double left = (total - sent) / speed;
                return $"{Text} ({Mb(sent)} of {Mb(total)} MB, {(speed >= 1024 * 1024 ? $"{Mb(speed)} MB/s" : $"{speed / 1024:0} KB/s")}, "
                    + $"{(left < 60 ? $"{Math.Ceiling(left):0} s" : RenderEstimate.Friendly(left))} left)";
            }
        }

        /// <param name="total">bytes of everything that gets uploaded for this job</param>
        public void Start(long total)
        {
            this.total = total;
            sent = 0;
            recent.Clear();
            recent.Enqueue(new KeyValuePair<double, long>(0, 0));
            clock.Restart();
            Active = true;
            Changed();
        }

        /// <param name="sent">bytes so far, of all files of the job together</param>
        public void Report(long sent)
        {
            if (!Active) return;
            this.sent = sent;
            double now = clock.Elapsed.TotalSeconds;
            recent.Enqueue(new KeyValuePair<double, long>(now, sent));
            while (recent.Count > 2 && now - recent.Peek().Key > 5) recent.Dequeue();
            Changed();
        }

        public void Stop()
        {
            Active = false;
            Changed();
        }

        static string Mb(double bytes) => $"{bytes / 1024 / 1024:0.0}";

        void Changed() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null)); // null = everything
    }
}
