using System;
using System.Collections.Generic;
using System.Linq;

namespace AmqTool
{
    /// <summary>
    /// Keeps track of one press of Start jobs: how far everything is and how long the rest takes.
    /// Counts in solo seconds (see RenderEstimate). UI thread only.
    /// </summary>
    public class RenderProgress
    {
        class Part // the 720, 480 or mp3 of a job
        {
            public string Quality;
            public double Planned;  // solo seconds, from the estimate
            public double Fraction; // 0..1 done
            public double Clock;    // solo seconds spent on it so far
            public bool Running;
        }

        readonly Dictionary<AmqJob, List<Part>> parts = new Dictionary<AmqJob, List<Part>>();
        readonly List<AmqJob> queue;                              // not started yet, in order
        readonly HashSet<AmqJob> running = new HashSet<AmqJob>();
        readonly double plannedTotal;

        public int JobsTotal { get; }
        public int JobsDone { get; private set; }
        public int JobsRunning => running.Count;

        public RenderProgress(IEnumerable<AmqJob> jobs, bool twoPass, IDictionary<string, double> speeds)
        {
            queue = jobs.ToList();
            JobsTotal = queue.Count;
            foreach (var j in queue)
                parts[j] = RenderEstimate.Qualities(j).Select(q => new Part { Quality = q, Planned = RenderEstimate.SoloSeconds(j, q, twoPass, speeds) }).ToList();
            plannedTotal = Math.Max(1, parts.Values.Sum(x => x.Sum(p => p.Planned)));
        }

        public void JobStarted(AmqJob j)
        {
            queue.Remove(j);
            running.Add(j);
        }

        /// <summary>Done or failed; nothing of it is left to wait for</summary>
        public void JobEnded(AmqJob j)
        {
            running.Remove(j);
            foreach (var p in parts[j]) { p.Fraction = 1; p.Running = false; }
            JobsDone++;
        }

        public void PartStarted(AmqJob j, string quality) => Find(j, quality).Running = true;

        /// <returns>solo seconds per second of video it really took, to be remembered for the next estimates</returns>
        public double PartEnded(AmqJob j, string quality, double videoSeconds)
        {
            var p = Find(j, quality);
            p.Fraction = 1;
            p.Running = false;
            return Math.Max(0, p.Clock - RenderEstimate.StartupSeconds) / Math.Max(1, videoSeconds);
        }

        /// <param name="done">0..1 of the pass that's running</param>
        /// <param name="pass">1 or 2, 0 when there is only one</param>
        public void Report(AmqJob j, string quality, double done, int pass)
        {
            done = Math.Max(0, Math.Min(1, done));
            if (pass == 1) done *= RenderEstimate.Pass1Share;
            if (pass == 2) done = RenderEstimate.Pass1Share + done * (1 - RenderEstimate.Pass1Share);
            var p = Find(j, quality);
            if (p.Running && done > p.Fraction) p.Fraction = Math.Min(0.995, done); // 1 only when it really ended (audio, volume... come after)
        }

        /// <summary>Call this regularly while rendering</summary>
        /// <param name="seconds">since the last call</param>
        public void Tick(double seconds)
        {
            if (running.Count == 0) return;
            double solo = seconds / RenderEstimate.Slowdown(running.Count);
            foreach (var p in running.SelectMany(j => parts[j]).Where(p => p.Running))
            {
                p.Clock += solo;
                // ffmpeg reports nothing during pass 1, so go by the time there
                if (p.Fraction < RenderEstimate.Pass1Share)
                    p.Fraction = Math.Max(p.Fraction, Math.Min(RenderEstimate.Pass1Share * 0.95, p.Clock / p.Planned));
            }
        }

        /// <summary>0..100 of everything</summary>
        public double Percent => 100 * parts.Values.Sum(x => x.Sum(p => p.Planned * p.Fraction)) / plannedTotal;

        /// <summary>0..100 of this job</summary>
        public double PercentOf(AmqJob j)
        {
            double all = parts[j].Sum(p => p.Planned);
            return all <= 0 ? 0 : 100 * parts[j].Sum(p => p.Planned * p.Fraction) / all;
        }

        /// <summary>Seconds until this job is done if as many keep running as now</summary>
        public double TimeLeftOf(AmqJob j) => SoloLeft(j) * RenderEstimate.Slowdown(Math.Max(1, running.Count));

        /// <summary>Seconds until all jobs are done with this many at once</summary>
        public double TimeLeft(int atOnce) => RenderEstimate.TimeFor(running.Select(SoloLeft), queue.Select(SoloLeft), atOnce);

        double SoloLeft(AmqJob j) => parts[j].Sum(p => p.Planned * PaceOf(p) * (1 - p.Fraction));

        // How the plan compares to reality, 1.2 = takes 20% longer. The own numbers of a part count more the further it is,
        // before that it goes by how the others in this run did (they're mostly from the same show)
        double PaceOf(Part p)
        {
            double own = Math.Min(1, p.Fraction * 4);
            double ret = own < 1 ? OverallPace() : 0;
            return own <= 0 ? ret : ret * (1 - own) + p.Clock / (p.Planned * p.Fraction) * own;
        }

        double OverallPace()
        {
            var known = parts.Values.SelectMany(x => x).Where(p => p.Quality != "mp3" && p.Clock > 0 && p.Fraction > 0.1).ToList();
            double planned = known.Sum(p => p.Planned * p.Fraction);
            return planned < 5 ? 1 : known.Sum(p => p.Clock) / planned;
        }

        Part Find(AmqJob j, string quality) => parts[j].First(p => p.Quality == quality);
    }
}
