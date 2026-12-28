using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace AmqTool
{
    /// <summary>
    /// Jobs from scripts or other programs, also while AmqTool is open: they put a .json file into the folder "newJobs" in the
    /// default output path. MainWindow looks there every few seconds, adds the jobs to the list and moves the file to newJobs\done,
    /// or to newJobs\failed if it can't be read. In the file:
    /// {"Category": "Some Show", "Select": true, "Jobs": [ rows like in jobs.json ]}
    /// </summary>
    public class NewJobs
    {
        /// <summary>Gets made if it doesn't exist. Without a name the jobs go where Add job puts them</summary>
        public string Category { get; set; }
        /// <summary>Add job puts new jobs into that category too from now on</summary>
        public bool Select { get; set; }
        public List<AmqJob> Jobs { get; set; }

        public class InboxFile
        {
            public string Path;
            public string Text;
            /// <summary>Why it can't be read, otherwise null</summary>
            public string Error;
            public string Name => System.IO.Path.GetFileName(Path);
        }

        // Files that couldn't be moved out of the way. They'd be added again every few seconds
        static readonly HashSet<string> leftBehind = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        static string Key(string file) => $"{file}|{File.GetLastWriteTimeUtc(file).Ticks}";

        /// <summary>The files that are waiting, oldest first. Makes the folder if it's missing. Can take a moment, so not on the UI thread</summary>
        public static List<InboxFile> Find(string defaultOutPath)
        {
            var ret = new List<InboxFile>();
            if (!Directory.Exists(defaultOutPath)) return ret; // don't make that one, jobs get checked for it
            var folder = Path.Combine(defaultOutPath, "newJobs");
            Directory.CreateDirectory(folder);
            foreach (var file in Directory.GetFiles(folder, "*.json").OrderBy(File.GetLastWriteTimeUtc).ThenBy(x => x))
            {
                try
                {
                    if (leftBehind.Contains(Key(file))) continue;
                    // FileShare.Read: fails as long as somebody is still writing it
                    using (var reader = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read)))
                        ret.Add(new InboxFile { Path = file, Text = reader.ReadToEnd() });
                }
                catch (IOException) { } // in use, try again next time
                catch (Exception ex)
                {
                    ret.Add(new InboxFile { Path = file, Error = ex.Message });
                }
            }
            return ret;
        }

        /// <summary>Throws if there's anything wrong with it, so nothing gets added halfway. UI thread only (the jobs have brushes)</summary>
        public static NewJobs Parse(InboxFile file)
        {
            if (file.Error != null) throw new Exception(file.Error);
            var ret = JsonConvert.DeserializeObject<NewJobs>(file.Text);
            if (ret == null || (ret.Jobs == null && string.IsNullOrWhiteSpace(ret.Category))) throw new Exception("there are no jobs in it");
            if (ret.Jobs == null) ret.Jobs = new List<AmqJob>();
            for (int i = 0; i < ret.Jobs.Count; i++)
            {
                var j = ret.Jobs[i];
                if (j == null || string.IsNullOrWhiteSpace(j.OutFileName) || j.ShowTitle == null || string.IsNullOrWhiteSpace(j.ShowTitleFullPath)
                    || string.IsNullOrWhiteSpace(j.Timestamps.startTime_SS) || string.IsNullOrWhiteSpace(j.Timestamps.endTime_TO)
                    || (j.FromState != States.Clips && j.FromState != States.Process))
                    throw new Exception($"job {i + 1} is not like the ones in jobs.json");
            }
            return ret;
        }

        /// <param name="where">done/failed</param>
        /// <returns>false if it couldn't be moved. It's ignored from then on (until it changes or AmqTool restarts)</returns>
        public static bool MoveTo(InboxFile file, string where)
        {
            try
            {
                var folder = Path.Combine(Path.GetDirectoryName(file.Path), where);
                Directory.CreateDirectory(folder);
                var target = Path.Combine(folder, file.Name);
                for (int i = 2; File.Exists(target); i++) // the same name again
                    target = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(file.Path)} ({i}).json");
                File.Move(file.Path, target);
                return true;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Can't move {file.Path}: {ex.Message}");
                try { leftBehind.Add(Key(file.Path)); } catch { }
                return false;
            }
        }
    }
}
