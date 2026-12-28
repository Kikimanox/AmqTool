using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

namespace AmqTool
{
    /// <summary>A category of the jobs list: a header that can be collapsed, with its jobs below it (AmqJob.Category = Name)</summary>
    public class JobCategory : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        private void Changed([CallerMemberName] string property = "") => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));

        private string name = "";
        private bool expanded = true;
        private bool isSelected;
        private string count = "";
        private int toStart;
        private bool canStart = true;
        private bool canDelete = true;

        public string Name { get => name; set { name = value; Changed(); } }
        public bool Expanded { get => expanded; set { expanded = value; Changed(); } }

        /// <summary>The one new jobs go into. Only JobCategories sets it</summary>
        [JsonIgnore] public bool IsSelected { get => isSelected; set { isSelected = value; Changed(); } }
        /// <summary>"4 jobs", while they're rendering "4 jobs, 1 rendering, 2 waiting"</summary>
        [JsonIgnore] public string Count { get => count; set { if (count == value) return; count = value; Changed(); } }
        /// <summary>How many of its jobs are neither rendered nor part of the run that's going on. Its small start button shows this</summary>
        [JsonIgnore] public int ToStart { get => toStart; set { if (toStart == value) return; toStart = value; Changed(); } }
        /// <summary>false while anything is rendering</summary>
        [JsonIgnore] public bool CanStart { get => canStart; set { if (canStart == value) return; canStart = value; Changed(); } }
        /// <summary>false while its jobs are rendering</summary>
        [JsonIgnore] public bool CanDelete { get => canDelete; set { if (canDelete == value) return; canDelete = value; Changed(); } }

        public override string ToString() => $"{Name}, {Count}"; // what screen readers read
    }

    /// <summary>
    /// All categories in the order they're shown, and which one new jobs go into. Saved in job_categories.json next to jobs.json:
    /// {"Selected": "Some Show", "Categories": [{"Name": "Some Show", "Expanded": true}]}
    /// Scripts write that file too (while AmqTool is closed), so keep the names. A name exists only once, no matter how it's capitalized.
    /// </summary>
    public class JobCategories
    {
        const string FileName = "job_categories.json";
        /// <summary>For jobs without a category</summary>
        public const string OlderJobs = "Older jobs";
        /// <summary>Made by Add job if there's no category at all</summary>
        public const string DefaultName = "Jobs";

        class Saved
        {
            public string Selected { get; set; }
            public List<JobCategory> Categories { get; set; }
        }

        readonly List<JobCategory> all = new List<JobCategory>();

        public IReadOnlyList<JobCategory> All => all;

        /// <summary>The one new jobs go into. There always is one, except when there are no categories</summary>
        public JobCategory Selected { get; private set; }

        /// <summary>
        /// Reads the file and makes sure that every job is in a category that exists. A missing or broken file is no problem, the
        /// jobs know their categories. On the first start after the update there's no file and they don't: then they get sorted by show.
        /// </summary>
        public JobCategories(IEnumerable<AmqJob> jobs)
        {
            bool firstStart = !File.Exists(FileName);
            Saved saved = null;
            try
            {
                if (!firstStart) saved = JsonConvert.DeserializeObject<Saved>(File.ReadAllText(FileName));
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Can't read {FileName}: {ex.Message}");
            }

            foreach (var c in saved?.Categories ?? new List<JobCategory>())
                if (!string.IsNullOrWhiteSpace(c?.Name)) Add(c.Name).Expanded = c.Expanded;

            foreach (var j in jobs)
            {
                var name = j.Category;
                if (string.IsNullOrWhiteSpace(name)) name = firstStart ? ShowOf(j.ShowTitleFullPath) : OlderJobs;
                j.Category = Add(name).Name;
            }

            Select(Find(saved?.Selected) ?? all.LastOrDefault());
            if (saved == null) // nothing to remember, so only the newest one is open
                foreach (var c in all) c.Expanded = c == Selected;
        }

        // What comes after the name of the show in a file name (with spaces instead of dots): S01E02, S2, Ep 5, 2026, 1080p, BD... or
        // " - 05" or a bracket. No years from 2040 on, those are part of a name (Cyberpunk 2077)
        static readonly Regex afterShow = new Regex(@"(^|[\s-])(S\d{1,2}(\s?-?E\d{1,4})*(v\d)?|(Ep|Episode)\s?\d+(v\d)?|(19[5-9]|20[0-3])\d|\d{3,4}[pi]|BD([\s-]?(Rip|Remux))?|Blu[\s-]?ray|WEB([\s-]?(DL|Rip))?|HDTV)(?![a-z0-9])"
            + @"|(^|\s)-\s\d{1,4}(v\d)?(?![a-z0-9])|[\[({\uFF08\u3010]", RegexOptions.IgnoreCase);

        /// <summary>"[Group] Some.Show.S01E02.1080p.mkv" -> "Some Show", or OlderJobs if there's no name in it</summary>
        public static string ShowOf(string videoPath)
        {
            var name = MainWindow.getTitleFromAnimePath(videoPath ?? ""); // the file name without [Group] and extension
            name = Regex.Replace(name, @"[\s._]+", " ");
            var rest = afterShow.Match(name);
            if (rest.Success) name = name.Substring(0, rest.Index);
            name = name.Trim(' ', '-');
            return name.Any(char.IsLetterOrDigit) ? name : OlderJobs;
        }

        public JobCategory Find(string name) => all.FirstOrDefault(x => string.Equals(x.Name, name?.Trim(), StringComparison.OrdinalIgnoreCase));

        /// <summary>The category this job is in</summary>
        public JobCategory Of(AmqJob job) => Find(job?.Category);

        /// <summary>Makes a new one at the end, or gives back the one that has this name already</summary>
        public JobCategory Add(string name)
        {
            var c = Find(name);
            if (c == null) all.Add(c = new JobCategory { Name = name.Trim() });
            return c;
        }

        /// <summary>From now on new jobs go into this one</summary>
        public void Select(JobCategory category)
        {
            Selected = category;
            foreach (var c in all) c.IsSelected = c == category;
        }

        public void Remove(JobCategory category)
        {
            all.Remove(category);
            if (category == Selected) Select(all.LastOrDefault());
        }

        /// <summary>Position of the job's category</summary>
        public int IndexOf(AmqJob job) => all.IndexOf(Of(job));

        /// <summary>Sorted the way the list shows them: category after category, and inside of a category like they were</summary>
        public IEnumerable<AmqJob> InOrder(IEnumerable<AmqJob> jobs) => jobs.OrderBy(IndexOf);

        public void Save()
        {
            var json = JsonConvert.SerializeObject(new Saved { Selected = Selected?.Name ?? "", Categories = all }, Formatting.Indented);
            try
            {
                File.WriteAllText(FileName, json);
            }
            catch (Exception ex)
            {
                // Something else is reading it right now. Not worth a popup, it gets saved again with the next change
                Console.WriteLine($"Can't save {FileName}: {ex.Message}");
            }
        }
    }

    /// <summary>The jobs list has two kinds of rows: the header of a category (JobCategory) and a job (AmqJob)</summary>
    public class JobRowStyles : StyleSelector
    {
        public Style Category { get; set; }
        public Style Job { get; set; }

        public override Style SelectStyle(object item, DependencyObject container) => item is JobCategory ? Category : Job;
    }
}
