using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace AmqTool
{
    /// <summary>
    /// One of the renders that run at the same time: its colour (tab + border of its job in the list) and its console output.
    /// A lane does one job after the other. UI thread only.
    /// </summary>
    public class RenderLane : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        private void Changed([CallerMemberName] string name = "") => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        // As many as RenderEstimate.MaxAtOnce. No green or red: those mean done / failed in the jobs list
        static readonly Brush[] colors = MakeColors("#00a6ff", "#ff9d2e", "#c98bff", "#ffe24d", "#ff7eb6", "#2ee6d6", "#b4c6d8", "#c79a6b");

        static Brush[] MakeColors(params string[] hex)
        {
            var ret = new Brush[hex.Length];
            for (int i = 0; i < hex.Length; i++)
            {
                ret[i] = (Brush)new BrushConverter().ConvertFrom(hex[i]);
                ret[i].Freeze();
            }
            return ret;
        }

        readonly Paragraph text = new Paragraph();
        Run progressLine; // ffmpeg's "frame= ..." line gets updated in place instead of adding a new one every half second

        private string title = "";
        private string status = "";
        private double percent;
        private bool busy;

        /// <param name="index">0 based</param>
        public RenderLane(int index)
        {
            Number = index + 1;
            Color = colors[index % colors.Length];
            Output = new RichTextBox
            {
                Style = (Style)Application.Current.Resources["ConsoleBox"],
                Document = new FlowDocument(text),
                IsUndoEnabled = false,
                Visibility = Visibility.Collapsed,
            };
        }

        public int Number { get; }
        public Brush Color { get; }
        public RichTextBox Output { get; }

        /// <summary>The job it's rendering, or the last one it did</summary>
        public AmqJob Job { get; private set; }

        /// <summary>1 or 2 while it's rendering with 2 passes, otherwise 0</summary>
        public int Pass { get; set; }

        /// <summary>Length of what it's rendering</summary>
        public double VideoSeconds { get; set; }
        /// <summary>VideoSeconds is what the job says, ffmpeg hasn't told the length of the file yet</summary>
        public bool VideoSecondsUnsure { get; set; }

        public bool BitrateTooHigh { get; set; }

        public string Title { get => title; private set { title = value; Changed(); Changed(nameof(Hint)); } }
        public string Status { get => status; set { if (status == value) return; status = value; Changed(); Changed(nameof(Hint)); } }
        /// <summary>With many tabs neither of them fits</summary>
        public string Hint => $"{Title}\n{Status}\n\nClick to see what ffmpeg says";
        public double Percent { get => percent; set { percent = value; Changed(); } }
        public bool Busy { get => busy; private set { busy = value; Changed(); } }

        public void Start(AmqJob job)
        {
            Job = job;
            Title = job.OutFileName;
            Status = "starting";
            Percent = 0;
            Busy = true;
        }

        public void Finish(string how)
        {
            Status = how;
            BitrateTooHigh = false;
            Busy = false;
        }

        public void Write(string line)
        {
            bool isProgress = IsProgressLine(line);
            if (isProgress && progressLine != null)
            {
                progressLine.Text = line;
                return;
            }
            var run = new Run(line);
            text.Inlines.Add(run);
            text.Inlines.Add(new LineBreak());
            progressLine = isProgress ? run : null;
            Output.ScrollToEnd();
        }

        public override string ToString() => $"{Title} {Status}"; // what screen readers read

        public static bool IsProgressLine(string line) => line.StartsWith("frame=") || line.StartsWith("size=");
    }
}
