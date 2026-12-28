using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AmqTool
{
    /// <summary>Asks for the name of a new category of the jobs list, or for a new name for one</summary>
    public partial class CategoryName : Window
    {
        readonly JobCategories categories;
        readonly JobCategory toRename;

        /// <param name="toRename">null = it's for a new one</param>
        /// <returns>null if it was cancelled. For a new one it can be a name that exists already, for renaming it can't</returns>
        public static string Ask(Window owner, JobCategories categories, JobCategory toRename = null)
        {
            var w = new CategoryName(categories, toRename) { Owner = owner };
            return w.ShowDialog() == true ? w.TypedName : null;
        }

        string TypedName => NameBox.Text.Trim();

        CategoryName(JobCategories categories, JobCategory toRename)
        {
            InitializeComponent();
            this.categories = categories;
            this.toRename = toRename;
            if (toRename != null)
            {
                Title = "Rename category";
                OK_BTN.Content = "Rename";
                NameBox.Text = toRename.Name;
                NameBox.SelectAll();
            }
            ShowHint();
        }

        private void NameBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (categories != null) ShowHint();
        }

        void ShowHint()
        {
            var same = categories.Find(TypedName);
            bool taken = toRename != null && same != null && same != toRename;
            OK_BTN.IsEnabled = TypedName != "" && !taken;

            if (taken) Hint.Text = "Another category has this name already.";
            else if (toRename == null) Hint.Text = same != null ? "You have this one already." : "For example the show or movie you're working on.";
            else Hint.Text = "";
            if (toRename == null) OK_BTN.Content = same != null ? "Use it" : "Create";
            Hint.Foreground = (Brush)new BrushConverter().ConvertFrom(taken ? "#ff8a80" : same != null ? "#ffe24d" : "#999");
        }

        private void OK_Click(object sender, RoutedEventArgs e) => DialogResult = true;
    }
}
