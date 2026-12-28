using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;

namespace AmqTool
{
    /// <summary>
    /// How long renders take and how many at once make sense on this PC.
    /// "Solo seconds" = how long something takes while it's the only render running.
    /// </summary>
    public static class RenderEstimate
    {
        public const int MaxAtOnce = 8;

        public const double RamPerRenderGb = 0.45;

        /// <summary>Starting ffmpeg, finding the start time in the file and so on</summary>
        public const double StartupSeconds = 1;

        /// <summary>Share of a 2 pass render that pass 1 takes</summary>
        public const double Pass1Share = 0.05;

        // Measured on a Ryzen 9 5900X (12 cores / 24 threads) with the default ffmpeg commands, 1080p blu-ray in, 720p out,
        // the same clip 1 to 8 times at once. x = renders * 3.3 / cores, 3.3 being the threads one keeps busy on average
        // (the commands have -threads 4 / 6). Speeds are only the starting point, they get replaced by the user's own renders.
        const double ThreadsPerRender = 3.3;
        const double ThreadsInFullSwing = 4; // without starting up and the end, so what one sees most of the time
        static readonly double[] loadX = { 0.275, 0.55, 0.825, 1.1, 1.375, 1.65, 1.925, 2.2 };
        static readonly double[] slowdownY = { 1.00, 1.11, 1.25, 1.41, 1.60, 1.79, 2.04, 2.30 };
        static readonly Dictionary<string, double> defaultSpeeds = new Dictionary<string, double>
        {
            { "2pass_720", 7.0 }, { "2pass_480", 3.6 }, { "1pass_720", 1.8 }, { "1pass_480", 2.0 }, { "mp3", 0.012 },
        };

        #region This PC
        static int cores;

        public static int Threads => Environment.ProcessorCount;

        public static int Cores
        {
            get
            {
                if (cores == 0) cores = Math.Max(1, Math.Min(CountCores(), Threads));
                return cores;
            }
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetLogicalProcessorInformation(IntPtr buffer, ref uint length);

        static int CountCores()
        {
            int fallback = Math.Max(1, Threads / 2);
            uint length = 0;
            GetLogicalProcessorInformation(IntPtr.Zero, ref length);
            if (length == 0) return fallback;
            var buffer = Marshal.AllocHGlobal((int)length);
            try
            {
                if (!GetLogicalProcessorInformation(buffer, ref length)) return fallback;
                int size = IntPtr.Size == 4 ? 24 : 32; // SYSTEM_LOGICAL_PROCESSOR_INFORMATION
                int found = 0;
                for (int i = 0; i + size <= length; i += size)
                    if (Marshal.ReadInt32(buffer, i + IntPtr.Size) == 0) found++; // 0 = RelationProcessorCore
                return found > 0 ? found : fallback;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        [StructLayout(LayoutKind.Sequential)]
        class MemoryStatus
        {
            public uint dwLength = (uint)Marshal.SizeOf(typeof(MemoryStatus));
            public uint dwMemoryLoad;
            public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll")]
        static extern bool GlobalMemoryStatusEx([In, Out] MemoryStatus buffer);

        /// <summary>total, free (in GB); 0, 0 if Windows doesn't tell</summary>
        public static Tuple<double, double> RamGb()
        {
            var m = new MemoryStatus();
            const double gb = 1024.0 * 1024 * 1024;
            return GlobalMemoryStatusEx(m) ? Tuple.Create(m.ullTotalPhys / gb, m.ullAvailPhys / gb) : Tuple.Create(0.0, 0.0);
        }
        #endregion

        #region Several renders at once
        static double Lookup(double[] y, double x)
        {
            if (x <= loadX[0]) return y[0];
            for (int i = 1; i < loadX.Length; i++)
                if (x <= loadX[i])
                    return y[i - 1] + (y[i] - y[i - 1]) * (x - loadX[i - 1]) / (loadX[i] - loadX[i - 1]);
            return y[y.Length - 1];
        }

        static double RawSlowdown(double x, bool twoThreadsPerCore)
        {
            if (!twoThreadsPerCore && x > 1) return Lookup(slowdownY, 1) * x; // no second thread per core to fall back on
            double last = loadX[loadX.Length - 1];
            return x > last ? slowdownY[slowdownY.Length - 1] * x / last : Lookup(slowdownY, x);
        }

        /// <summary>How much slower each render gets when this many run at the same time (1 = as fast as alone)</summary>
        public static double Slowdown(int atOnce) => Slowdown(atOnce, Cores, Threads);

        public static double Slowdown(int atOnce, int cores, int threads)
        {
            if (atOnce <= 1) return 1;
            double one = Math.Min(ThreadsPerRender, threads) / cores;
            return Math.Max(1, RawSlowdown(one * atOnce, threads > cores) / RawSlowdown(one, threads > cores));
        }

        /// <summary>How much faster than one by one, as long as there are enough jobs to keep all of them busy</summary>
        public static double Speedup(int atOnce, int cores, int threads) => atOnce / Slowdown(atOnce, cores, threads);

        /// <summary>0..1, what Task Manager shows for the renders alone</summary>
        public static double CpuLoad(int atOnce, int threads)
        {
            double wanted = Math.Min(ThreadsInFullSwing, threads) * atOnce / threads;
            // the fuller it gets the more they have to wait for each other, so it doesn't just go up to 100%
            const double free = 0.65;
            return wanted <= free ? wanted : free + (1 - free) * (1 - Math.Exp(-(wanted - free) / (1 - free)));
        }

        public enum Advice { Fine, Recommended, WhenAway, NotWorthIt, NotEnoughRam }

        /// <summary>
        /// Recommended: the last one where another render still adds a good part of its full speed.
        /// WhenAway: a bit more is possible, but the PC gets busy. NotWorthIt: hardly any faster than one less.
        /// </summary>
        public static Advice AdviceFor(int atOnce, int cores, int threads, double freeRamGb)
        {
            if (atOnce > 1 && freeRamGb > 0 && atOnce * RamPerRenderGb + 1 > freeRamGb) return Advice.NotEnoughRam;
            int best = Recommended(cores, threads, freeRamGb);
            if (atOnce < best) return Advice.Fine;
            if (atOnce == best) return Advice.Recommended;
            for (int n = best + 1; n <= atOnce; n++)
                if (Gain(n, cores, threads) < 0.15) return Advice.NotWorthIt;
            return Advice.WhenAway;
        }

        public static int Recommended(int cores, int threads, double freeRamGb)
        {
            int best = 1;
            while (best < MaxAtOnce && Gain(best + 1, cores, threads) >= 0.39
                   && (freeRamGb <= 0 || (best + 1) * RamPerRenderGb + 1 <= freeRamGb)) best++;
            return best;
        }

        // What the n-th render adds, 1 = a whole extra render at full speed
        static double Gain(int n, int cores, int threads) => Speedup(n, cores, threads) - Speedup(n - 1, cores, threads);

        /// <summary>Real seconds until everything is done: the running ones first, then the queue in order.</summary>
        /// <param name="running">solo seconds left of the jobs that are rendering already</param>
        /// <param name="queued">solo seconds of the jobs that still have to start</param>
        public static double TimeFor(IEnumerable<double> running, IEnumerable<double> queued, int atOnce)
        {
            var active = running.Where(x => x > 0).ToList();
            var queue = new Queue<double>(queued.Where(x => x > 0));
            double time = 0;
            while (true)
            {
                while (active.Count < atOnce && queue.Count > 0) active.Add(queue.Dequeue());
                if (active.Count == 0) return time;
                double next = active.Min();
                time += next * Slowdown(active.Count);
                active = active.Select(x => x - next).Where(x => x > 0.001).ToList();
            }
        }
        #endregion

        #region Jobs
        /// <summary>"00:10:44.894", "10:44.9" or "644.9" to seconds, 0 if it's something else</summary>
        public static double ToSeconds(string time)
        {
            double ret = 0;
            foreach (var part in (time ?? "").Trim().Split(':'))
            {
                double p;
                if (!double.TryParse(part, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out p)) return 0;
                ret = ret * 60 + p;
            }
            return ret;
        }

        /// <summary>Seconds of video this job renders</summary>
        public static double VideoSeconds(AmqJob j)
        {
            double len = ToSeconds(j.Timestamps.endTime_TO) - ToSeconds(j.Timestamps.startTime_SS);
            // Nothing sensible, or the "use the entire audio length" jobs, which get about an hour as their length:
            // it's a song, so count the usual 90 seconds
            return len > 0 && len < 45 * 60 ? len : 90;
        }

        public static string SpeedKey(string quality, bool twoPass) => quality == "mp3" ? "mp3" : $"{(twoPass ? "2pass" : "1pass")}_{quality}";

        /// <summary>Solo seconds this part (720/480/mp3) of the job takes</summary>
        /// <param name="speeds">learned from earlier renders: solo seconds per second of video</param>
        public static double SoloSeconds(AmqJob j, string quality, bool twoPass, IDictionary<string, double> speeds)
        {
            var key = SpeedKey(quality, twoPass);
            double speed;
            if (speeds == null || !speeds.TryGetValue(key, out speed) || speed <= 0) speed = defaultSpeeds[key];
            return StartupSeconds + VideoSeconds(j) * speed;
        }

        public static IEnumerable<string> Qualities(AmqJob j)
        {
            if (j.Render720_ChkB) yield return "720";
            if (j.Render480_ChkB) yield return "480";
            if (j.RenderMP3_ChkB) yield return "mp3";
        }

        public static double SoloSeconds(AmqJob j, bool twoPass, IDictionary<string, double> speeds) => Qualities(j).Sum(q => SoloSeconds(j, q, twoPass, speeds));

        /// <summary>"under a minute", "12 min", "1 h 5 min"</summary>
        public static string Friendly(double seconds)
        {
            if (seconds < 50) return "under a minute";
            int min = Math.Max(1, (int)Math.Round(seconds / 60));
            if (min < 60) return $"{min} min";
            return min % 60 == 0 ? $"{min / 60} h" : $"{min / 60} h {min % 60} min";
        }
        #endregion
    }
}
