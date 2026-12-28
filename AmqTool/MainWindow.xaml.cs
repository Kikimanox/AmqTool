using Microsoft.Win32;
using Microsoft.WindowsAPICodePack.Dialogs;
using Mpv.NET.Player;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Newtonsoft.Json;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shapes;
using System.Windows.Forms.Integration;
using System.Windows.Interop;
using System.Xml.Serialization;
using Mpv.Net.Wpf;
using System.Net;
using System.Collections.Specialized;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Globalization;
using System.Diagnostics.Contracts;
using System.Windows.Shell;
using System.Windows.Threading;

namespace AmqTool
{
    public partial class MainWindow : Window, INotifyPropertyChanged
    {
        #region Globals        
        public static bool isOnConsole = false;
        public MyLocker locker = new MyLocker();
        public static Random random = new Random();
        public static bool window_closing = false;
        public bool playerLoaded = false;
        public bool canRun = true;
        public bool isProcessing = false;
        public static string tmpPath;
        public static Config config;
        public static PrivateConfig privateConfig;
        public static string[] backgroundImgs;
        static Random rng = new Random();
        public static State state = new State();
        public static State previousState = new State();
        //public Process process = new Process();
        public static List<Process> processList = new List<Process>();
        static readonly object processListLock = new object(); // RunCommandAndGetOutput runs on several threads at once
        public static List<Dictionary<string, Tuple<Key, string>>> SetKeybinds = new List<Dictionary<string, Tuple<Key, string>>>();
        ObservableCollection<AmqJob> JobsOBS = new ObservableCollection<AmqJob>();
        public string[] allFiles;
        public double DisplayWidthBackup = 0;
        public double DisplayHeightBackup = 0;
        public string time_len_txt_existed = "";

        public event PropertyChangedEventHandler PropertyChanged;
        public void Changed([CallerMemberName] string name = "") => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        private string startTime = "00:00:00.000";
        public string StartTime { get => startTime; set { startTime = value; Changed(); } }

        private string endTime = "00:00:00.000";
        public string EndTime { get => endTime; set { endTime = value; Changed(); } }

        private string timeLen = "TimeLen(-t)";
        public string TimeLen { get => timeLen; set { timeLen = value; Changed(); } }

        private string processFileInPath = "I know the video file path (priority over player)";
        public string ProcessFileInPath { get => processFileInPath; set { processFileInPath = value; Changed(); } }

        private string getClipsOutFileTbx = "outFileNameHere";
        public string GetClipsOutFileTbx { get => getClipsOutFileTbx; set { getClipsOutFileTbx = value; Changed(); } }

        private double progBar_Jobs_Val = 0;
        public double ProgBar_Jobs_Val { get => progBar_Jobs_Val; set { progBar_Jobs_Val = value; Changed(); } }

        // Bound from the jobs DataTemplate (the out sub-folder textbox), toggled in the Edit menu
        public bool ShowOutSubfolder
        {
            get => config?.conf.WindowProps.ShowOutSubfolderTextbox ?? true;
            set { config.conf.WindowProps.ShowOutSubfolderTextbox = value; config.UpdateConfig(); Changed(); }
        }

        public int mkvmp4_done_num = 0;
        public int mkvmp4_total = 0;
        public int extractAudio_done_num = 0;
        public int extractAudio_total = 0;
        #endregion
        public MainWindow()
        {
            // If there are errors when loading this in a fresh VS instance. Click on App.xaml and change the build action to ApplicationDefinition.

            try
            {
                OldInstallImport.OfferIfFirstRun();
                privateConfig = new PrivateConfig("private_config.json");
                config = new Config("config.json");
                if (config.conf.WindowProps.LastStarted == "-1")
                {
                    canRun = new ConfigSetup().ShowDialog() ?? false;
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(Application.Current.MainWindow, ex.Message, "Failed to load config file. Exiting.", MessageBoxButton.OK, MessageBoxImage.Error);
                canRun = false; // exit through the same path as a cancelled setup below (everything after it needs the config)
            }

            InitializeComponent();
            BuildingLBX.Visibility = Visibility.Collapsed;

            if (!canRun)
            {
                if (config != null) // the config error above already said why
                    MessageBox.Show(Application.Current.MainWindow, "Can not start without a valid setup config.", "No or invalid config", MessageBoxButton.OK, MessageBoxImage.Warning);
                Application.Current.Shutdown();
                return;
            }

            config.conf.WindowProps.LastStarted = DateTime.Now.ToString("dd-MM-yyyyTHH:mm:ssK");

            tmpPath = config.conf.Folders.TmpPath;
            ToolTipService.ShowDurationProperty.OverrideMetadata(
                typeof(DependencyObject), new FrameworkPropertyMetadata(Int32.MaxValue));
            Mpv.Net.Wpf.MpvDisplay.GetDataFromMpvDisplay += MpvDisplay_GetDataFromMpvDisplay;
            Mpv.Net.Wpf.MpvPlayer.GetJumpTime += MpvPlayer_GetJumpTime;
            Mpv.Net.Wpf.MpvPlayer.PlayerLoaded += MpvPlayer_PlayerLoaded;
            Mpv.Net.Wpf.MpvPlayer.MediaError += MpvPlayer_MediaError;
            VolumeJobs.LoadIntoPlayer += VolumeJobs_LoadIntoPlayer;
            VolumeJobs.ShowDetailedInfo += VolumeJobs_ShowDetailedInfo;
            VolumeJobs.SetStatusBar += VolumeJobs_SetStatusBar;
            DataContext = this;

            //restore jobs
            if (!File.Exists("jobs.json")) File.Create("jobs.json").Close();
            JobsOBS = JsonConvert.DeserializeObject<ObservableCollection<AmqJob>>(File.ReadAllText("jobs.json")) ?? new ObservableCollection<AmqJob>();
            SetupCategories();
            RenderTabs.ItemsSource = renderLanes;
            foreach (var j in JobsOBS)
                j.EnableBasics();
            ReCheckJobs();
        }


        private void VolumeJobs_SetStatusBar(object sender, string text, bool left)
        {
            Dispatcher.Invoke(() =>
            {
                SetStatusBarText(text, left ? SB.left : SB.right);
            });
        }

        private void VolumeJobs_ShowDetailedInfo(object sender, string details)
        {
            outputBox.Document.Blocks.Clear();
            foreach (var line in details.Split('\n'))
            {
                outputBox.AppendText(line);
                outputBox.AppendText("\u2028");
            }
            outputBox.ScrollToEnd();
            ToggleToConsole();
        }

        private void VolumeJobs_LoadIntoPlayer(object sender, string path)
        {
            LoadVideoIntoPlayer(path);
        }

        #region WindowStateSaving
        private void Window_SourceInitialized(object sender, EventArgs e)
        {
            if (!canRun) return; // shutting down (setup cancelled / config broken), there may not even be a config
            cleanTmp();
            Application.Current.MainWindow.Height = config.conf.WindowProps.Y;
            Application.Current.MainWindow.Width = config.conf.WindowProps.X;
            Application.Current.MainWindow.Top = config.conf.WindowProps.Top;
            Application.Current.MainWindow.Left = config.conf.WindowProps.Left;
            Application.Current.MainWindow.WindowState = config.conf.WindowProps.Fullscreen ? WindowState.Maximized : WindowState.Normal;

            showHome();
            setRandomBg(firstTime: true);
            setupAdvancedCbx();
            setupKeybinds();
            ToggleOnTextBoxClearing(updateConfFile: false);
            ToggleOutSubfolderField(updateConfFile: false);

            UpdateStartButton();
            CheckForUpdatesInBackground();
            newJobsTimer.Tick += (s, ee) => LookForNewJobs();
            newJobsTimer.Start();
            LookForNewJobs();

            //_AdvCbx.ItemsSource = advExtensions;
            //_AdvCbx.SelectedIndex = 0;
        }

        private async void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (!canRun) return;
            window_closing = true;
            newJobsTimer.Stop();
            try
            {
                KillRenders();
                lock (processListLock)
                {
                    processList = processList.Where(x => x != null).ToList();
                    foreach (var p in processList)
                    {
                        try
                        {
                            p?.Kill();
                            p?.Dispose();
                        }
                        catch {; }
                    }
                }
            }
            catch {; }
            config.conf.WindowProps.Y = Convert.ToInt32(Application.Current.MainWindow.Height);
            config.conf.WindowProps.X = Convert.ToInt32(Application.Current.MainWindow.Width);
            config.conf.WindowProps.Top = Convert.ToInt32(Application.Current.MainWindow.Top);
            config.conf.WindowProps.Left = Convert.ToInt32(Application.Current.MainWindow.Left);
            config.SaveUponClosing();
            if (Player != null)
            {
                if (Player.isPlaying())
                {
                    Player.isClosing = true;
                }
                Player.Stop();
                await Task.Delay(1000);
                Player.Dispose();
            }
            cleanTmp();
        }

        private void cleanTmp()
        {
            if (tmpPath != null && Directory.Exists(tmpPath))
            {
                foreach (FileInfo f in new DirectoryInfo(tmpPath).GetFiles())
                    try
                    {
                        f.Delete();
                    }
                    catch { }
            }
        }

        private void ToggleOnTextBoxClearing(bool updateConfFile)
        {
            if (updateConfFile)
                config.conf.WindowProps.DontClearTextBoxes = !config.conf.WindowProps.DontClearTextBoxes;
            if (config.conf.WindowProps.DontClearTextBoxes)
                _Dont_clear_textboxes.Icon = new Image { Source = new BitmapImage(new Uri("Assets/Icons/checkmark.png", UriKind.Relative)) };
            else
                _Dont_clear_textboxes.Icon = null;
            if (updateConfFile)
                config.UpdateConfig();
        }

        private void ToggleOutSubfolderField(bool updateConfFile)
        {
            if (updateConfFile)
                ShowOutSubfolder = !ShowOutSubfolder;
            if (ShowOutSubfolder)
                _Show_out_subfolder.Icon = new Image { Source = new BitmapImage(new Uri("Assets/Icons/checkmark.png", UriKind.Relative)) };
            else
                _Show_out_subfolder.Icon = null;
        }

        private void SetIntoVegasMp4Path()
        {
            var folder = getFolderPathFromOfd(config.conf.Folders.IntoVegasMp4Path);
            if (folder != null)
            {
                //var tmp = folder.Split('\\'); Whoops, the commented parts take one path less because of the media selecting
                //config.conf.WindowProps.IntoVegasMp4Path = string.Join("\\", tmp.Take(tmp.Length - 1));
                config.conf.Folders.IntoVegasMp4Path = folder;
                config.UpdateConfig();
                MessageBox.Show(Application.Current.MainWindow, $"Into vegas mp4 main path is set to:\n\n{folder}", "Feedback", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            config.UpdateConfig();
        }
        private void SetFromVegasFlacPath()
        {
            var folder = getFolderPathFromOfd(config.conf.Folders.FromVegasFlacPath);
            if (folder != null)
            {
                //var tmp = folder.Split('\\'); Whoops, the commented parts take one path less because of the media selecting
                //config.conf.WindowProps.FromVegasFlacPath = string.Join("\\", tmp.Take(tmp.Length - 1));
                config.conf.Folders.FromVegasFlacPath = folder;
                config.UpdateConfig();
                MessageBox.Show(Application.Current.MainWindow, $"Vegas flac source main path is set to:\n\n{folder}", "Feedback", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            config.UpdateConfig();
        }
        private void SetDefaultOutPath()
        {
            var folder = getFolderPathFromOfd(config.conf.Folders.DefaultOutPath);
            if (folder != null)
            {
                //var tmp = folder.Split('\\'); Whoops, the commented parts take one path less because of the media selecting
                //config.conf.WindowProps.FromVegasFlacPath = string.Join("\\", tmp.Take(tmp.Length - 1));
                config.conf.Folders.DefaultOutPath = folder;
                config.UpdateConfig();
                MessageBox.Show(Application.Current.MainWindow, $"Default render output path is set to:\n\n{folder}", "Feedback", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            config.UpdateConfig();
        }

        private void setupAdvancedCbx()
        {
            //foreach (var adv in config.conf.Extensions) 
            //    advExtensions.Add($" {adv.Name} v{adv.Version}");
        }

        public static readonly string[] BackgroundImageTypes = { "jpg", "jpeg", "png", "webp", "bmp" };

        private void setRandomBg(bool firstTime = false)
        {
            var folder = config.conf.Folders.BgsPath;
            if (!firstTime && !Directory.Exists(folder))
            {
                var r = MessageBox.Show(Application.Current.MainWindow, $"The background pictures folder doesn't exist (anymore):\n\n{folder}\n\nDo you want to pick a new one?", "Can't change background image", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (r != MessageBoxResult.Yes) return;
                var picked = getFolderPathFromOfd();
                if (picked == null) return;
                config.conf.Folders.BgsPath = folder = picked;
                config.UpdateConfig();
            }

            backgroundImgs = GetFilesFrom(folder, BackgroundImageTypes, config.conf.Folders.BgsIncludeSubfolders);
            if (!firstTime)
            {
                var where = config.conf.Folders.BgsIncludeSubfolders ? "this folder (or its sub-folders)" : "this folder";
                if (backgroundImgs.Length == 1)
                {
                    var res = MessageBox.Show(Application.Current.MainWindow, $"Only one background picture exists in {where}:\n\n{folder}\n\nDo you want to open the folder and add more to it?", "Can't change background image", MessageBoxButton.YesNo, MessageBoxImage.Question);
                    if (res == MessageBoxResult.Yes) Process.Start(folder);
                    return;
                }
                if (backgroundImgs.Length == 0)
                {
                    var res = MessageBox.Show(Application.Current.MainWindow, $"No background pictures ({string.Join(", ", BackgroundImageTypes)}) found in {where}:\n\n{folder}\n\nDo you want to open the folder and add some?", "Can't change background image", MessageBoxButton.YesNo, MessageBoxImage.Question);
                    if (res == MessageBoxResult.Yes) Process.Start(folder);
                    return;
                }
            }

            // random order, skipping files that can't be loaded (broken, or e.g. webp on a PC without the webp codec)
            foreach (var path in backgroundImgs.OrderBy(_ => rng.Next()))
            {
                try
                {
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.UriSource = new Uri(path, UriKind.Absolute);
                    bmp.CacheOption = BitmapCacheOption.OnLoad; // decode now (so errors land here) and don't keep the file locked
                    bmp.EndInit();
                    _Home_Grid_BG.ImageSource = bmp;
                    return;
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Can't use {path} as a background: {ex.Message}");
                }
            }
        }

        private void Window_StateChanged(object sender, EventArgs e)
        {
            if (WindowState == WindowState.Normal)
            {
                config.conf.WindowProps.Fullscreen = false;
                _Top_Menu.Visibility = Visibility.Visible;
                _Status_SP.Visibility = Visibility.Visible;
            }
            if (WindowState == WindowState.Maximized)
            {
                config.conf.WindowProps.Fullscreen = true;
                if (ResizeMode != ResizeMode.NoResize) return;
                _Top_Menu.Visibility = Visibility.Collapsed;
                _Status_SP.Visibility = Visibility.Collapsed;
            }
        }
        private void File_Exit_Click(object sender, RoutedEventArgs e)
        {
            Application.Current.Shutdown();
        }
        #endregion

        #region Updates
        /// <summary>Silent check on startup, only changes the Help menu (and status bar) if there is a newer release</summary>
        private async void CheckForUpdatesInBackground()
        {
            if (!config.conf.WindowProps.CheckForUpdatesOnStartup) return;
            try
            {
                var latest = await Updater.GetLatestReleaseAsync();
                if (!latest.IsNewer) return;
                _About_Menu.Header = "_Help (update available!)";
                _About_Menu.FontWeight = FontWeights.Bold;
                _Check_Updates.Header = $"_Update to v{latest.Version}";
                SetStatusBarText($"AmqTool v{latest.Version} is available, see Help > Update", SB.left);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Update check failed: {ex.Message}"); // offline, no releases yet etc. Not worth a popup
            }
        }

        private async void CheckForUpdates_Click(object sender, RoutedEventArgs e)
        {
            Updater.ReleaseInfo latest;
            try
            {
                SetStatusBarText("Checking for updates...", SB.left);
                latest = await Updater.GetLatestReleaseAsync();
            }
            catch (Exception ex)
            {
                SetStatusBarText("", SB.left);
                var r = MessageBox.Show(this, $"Couldn't check for updates:\n\n{ex.Message}\n\nOpen the releases page in your browser instead?", "Check for updates", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                if (r == MessageBoxResult.Yes) Process.Start(Updater.ReleasesPageUrl);
                return;
            }
            SetStatusBarText("", SB.left);

            if (!latest.IsNewer)
            {
                MessageBox.Show(this, $"You have the latest version (v{Updater.CurrentVersion}).", "No updates", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var notes = latest.Notes.Length > 1500 ? latest.Notes.Substring(0, 1500) + "..." : latest.Notes;
            var header = $"AmqTool v{latest.Version} is available (you have v{Updater.CurrentVersion}).\n\n{notes}";

            if (latest.ZipUrl == null || !Updater.CanWriteToAppFolder())
            {
                var why = latest.ZipUrl == null
                    ? "This release can't be installed automatically."
                    : $"AmqTool can't update itself because it isn't allowed to write to its own folder:\n{AppDomain.CurrentDomain.BaseDirectory}\n\nInstall it with the new AmqTool-Setup exe instead, that installs to a folder where updating works (your settings can be imported on first start).";
                var r = MessageBox.Show(this, $"{header}\n\n{why}\n\nOpen the download page?", "Update available", MessageBoxButton.YesNo, MessageBoxImage.Information);
                if (r == MessageBoxResult.Yes) Process.Start(latest.PageUrl);
                return;
            }

            var res = MessageBox.Show(this, $"{header}\n\nUpdate now? AmqTool will close, update and open again by itself. Your settings and jobs are kept.", "Update available", MessageBoxButton.YesNo, MessageBoxImage.Information);
            if (res != MessageBoxResult.Yes) return;
            if (isProcessing)
            {
                MessageBox.Show(this, "Jobs are rendering right now. Update once they're done (or stopped).", "Update", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                _Top_Menu.IsEnabled = false;
                var progress = new Progress<int>(p =>
                {
                    SetStatusBarText($"Downloading update... {p}%", SB.left);
                    TaskbarItemInfo.ProgressState = TaskbarItemProgressState.Normal;
                    TaskbarItemInfo.ProgressValue = p / 100.0;
                });
                await Updater.DownloadAndStartUpdateAsync(latest, progress);
                Application.Current.Shutdown();
            }
            catch (Exception ex)
            {
                _Top_Menu.IsEnabled = true;
                SetStatusBarText("", SB.left);
                TaskbarItemInfo.ProgressState = TaskbarItemProgressState.None;
                MessageBox.Show(this, $"Update failed:\n\n{ex.Message}\n\nYou can download it manually from:\n{latest.PageUrl}", "Update failed", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
        #endregion

        #region GeneralIOFunc
        private static string[] GetFilesFrom(string searchFolder, string[] filters, bool isRecursive = false)
        {
            List<string> filesFound = new List<string>();
            // walk folders one by one instead of SearchOption.AllDirectories, which gives up completely on the first
            // sub-folder it can't read
            var folders = new Stack<string>();
            folders.Push(searchFolder);
            while (folders.Count > 0)
            {
                var folder = folders.Pop();
                try
                {
                    foreach (var filter in filters)
                        filesFound.AddRange(Directory.GetFiles(folder, string.Format("*.{0}", filter)));
                    if (isRecursive)
                        foreach (var sub in new DirectoryInfo(folder).GetDirectories())
                            if (!sub.Attributes.HasFlag(FileAttributes.ReparsePoint)) // junctions can loop back to a parent
                                folders.Push(sub.FullName);
                }
                catch (Exception e)
                {
                    Console.WriteLine($"Exception in GetFilesFrom: {e.Message}");
                }
            }
            return filesFound.ToArray();
        }

        /// <summary>
        /// Get a folder path
        /// </summary>
        /// <param name="initDir">Leave empty for "config.conf.WindowProps.LastFolderPickerPath"</param>
        /// <returns></returns>
        public static string getFolderPathFromOfd(string initDir = "")
        {
            string initDirWas = initDir;
            if (initDir == "")
            {
                initDir = config.conf.Folders.LastFolderPickerPath;
            }
            CommonOpenFileDialog dialog = new CommonOpenFileDialog();
            dialog.InitialDirectory = initDir;
            dialog.Multiselect = false;
            dialog.IsFolderPicker = true;
            if (dialog.ShowDialog() == CommonFileDialogResult.Ok)
            {
                if (initDirWas == "")
                {
                    var tmp = dialog.FileNames.First().Split('\\');
                    config.conf.Folders.LastFolderPickerPath = string.Join("\\", tmp.Take(tmp.Length - 1));
                    config.UpdateConfig();
                }
                return dialog.FileNames.First();
            }
            return null;
        }

        /// <summary>
        /// Get a media file path
        /// </summary>
        /// <param name="initDir">Leave empty for "config.conf.WindowProps.LastFolderPickerPath"</param>
        /// <returns></returns>
        public static string getMediaPathFromOfd(string initDir = "", string filter = "*.mkv; *.mp4; *.webm; *.mp3; *.flac")
        {
            string initDirWas = initDir;
            if (initDir == "")
            {
                initDir = config.conf.Folders.LastFolderPickerPath;
            }
            OpenFileDialog ofd = new OpenFileDialog();

            ofd.Title = "Open media";
            var f2 = filter;
            var f1 = f2.Replace(';', ',');
            ofd.Filter = $"Media files ({f1}) | {f2}";
            ofd.InitialDirectory = initDir;
            ofd.Multiselect = false;

            ofd.ShowDialog();
            string fileName = ofd.FileName; // C:\\Users\\Kiki\\Desktop\\SomeImg.png            
            if (fileName != "")
            {
                if (initDirWas == "")
                {
                    var tmp = fileName.Split('\\');
                    config.conf.Folders.LastFolderPickerPath = string.Join("\\", tmp.Take(tmp.Length - 1));
                    config.UpdateConfig();
                }
                return fileName;
            }
            return "</:?NoFileSelected*|>";
        }

        public static string[] getMultipleMediaPathFromOfd(string initDir = "", string filter = "*.mkv")
        {
            string initDirWas = initDir;
            if (initDir == "")
            {
                initDir = config.conf.Folders.LastFolderPickerPath;
            }
            OpenFileDialog ofd = new OpenFileDialog();

            ofd.Title = "Select multiple files";
            var f2 = filter;
            var f1 = f2.Replace(';', ',');
            ofd.Filter = $"Media files ({f1}) | {f2}";
            ofd.InitialDirectory = initDir;
            ofd.Multiselect = true;

            ofd.ShowDialog();
            var fileNames = ofd.FileNames;
            if (fileNames.Length > 0)
            {
                if (initDirWas == "")
                {
                    var tmp = fileNames.First().Split('\\');
                    config.conf.Folders.LastFolderPickerPath = string.Join("\\", tmp.Take(tmp.Length - 1));
                    config.UpdateConfig();
                }
                return fileNames;
            }
            return null;
        }
        #endregion

        #region ViewChanging
        private void showHome()
        {
            foreach (Grid child in _Top_Level_Grid.Children)
                child.Visibility = Visibility.Collapsed;
            _Top_Level_Grid.Children[(int)state.CurrentState].Visibility = Visibility.Visible;
        }

        private void ChangeView(bool firstTime = false)
        {
            if (isProcessing)
            {
                MessageBox.Show(Application.Current.MainWindow, "Can not change view while processing.", "Jobs not done", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            // Enable the state switching menu
            var mitems = _Mode_Menu.Items.OfType<MenuItem>();
            foreach (var item in mitems)
            {
                item.Icon = null;
                if (firstTime) item.IsEnabled = true;
            }

            // Checkmark the new state
            mitems.ToArray()[(int)state.CurrentState].Icon = new Image { Source = new BitmapImage(new Uri("Assets/Icons/checkmark.png", UriKind.Relative)) };

            // Collapse all grids -- in this case just _Home_Grid and _NonHomeGrid
            foreach (Grid child in _Top_Level_Grid.Children)
                child.Visibility = Visibility.Collapsed;

            // Collapse all stack panels inside non home grid
            foreach (var sp in Non_Home_Grid.Children.OfType<StackPanel>())
                sp.Visibility = Visibility.Collapsed;

            // Make the _Home_Grid or _NonHomeGrid grid visible
            int idx = state.CurrentState == States.Home ? 0 : 1;
            _Top_Level_Grid.Children[idx].Visibility = Visibility.Visible;

            int st = (int)state.CurrentState;
            if (st > 0) // if the state is not Home state
            {
                foreach (var sp in Non_Home_Grid.Children.OfType<StackPanel>())
                {
                    if (sp.Name.EndsWith("JobsRelated_") && st != (int)States.Volume)
                    {
                        sp.Visibility = Visibility.Visible;
                        if (state.CurrentState == States.Clips)
                            SetupBottomLeftForClipsMode(sp);
                        if (state.CurrentState == States.Process)
                            SetupBottomLeftForProcessMode(sp);
                        continue;
                    }
                    if (sp.Name.EndsWith(st.ToString()) && st != (int)States.Home)
                    {
                        sp.Visibility = Visibility.Visible;
                        continue;
                    }
                }
            }
            if (st == (int)States.Volume)
            {
                VolumeJobs.Visibility = Visibility.Visible;
                TR_JobsRelated_.Visibility = Visibility.Visible;
                JobsLV.Visibility = Visibility.Collapsed;
                BR_JobsRelated_.Visibility = Visibility.Visible;
                CLIPS_START_JOBS.Visibility = Visibility.Collapsed;
                RENDER_SETTINGS.Visibility = Visibility.Collapsed;
                CLEAR_ALL_JOBS.Visibility = Visibility.Visible;
                UPLOAD_ALL_JOBS.Visibility = Visibility.Collapsed; // volume jobs have their own upload buttons

                MULTI_INPUT_VOLUME.Visibility = Visibility.Visible;
            }
            if (st != (int)States.Volume)
            {
                VolumeJobs.Visibility = Visibility.Collapsed;
                JobsLV.Visibility = Visibility.Visible;
                CLIPS_START_JOBS.Visibility = Visibility.Visible;
                RENDER_SETTINGS.Visibility = Visibility.Visible;
                UPLOAD_ALL_JOBS.Visibility = isOnConsole ? Visibility.Collapsed : Visibility.Visible;

                MULTI_INPUT_VOLUME.Visibility = Visibility.Collapsed;
            }
            if (previousState.CurrentState == States.Volume && state.CurrentState != States.Volume)
            {
                ToggleToMpv();
            }
        }

        private void SetupBottomLeftForClipsMode(StackPanel sp)
        {
            // Make everything collapsed except for what you need
            foreach (var s in sp.Children.OfType<StackPanel>())
                foreach (var el in s.Children)
                    (el as FrameworkElement).Visibility = Visibility.Collapsed;

            /// <Get_Clips>
            // timestamps
            GET_CLIPS_START.Visibility = Visibility.Visible;
            GET_CLIPS_END.Visibility = Visibility.Visible;
            MPV_Reset_GC.Visibility = Visibility.Visible;

            // out file name
            GET_CLIPS_OUT_TBX.Visibility = Visibility.Visible;
            MPV_ADD_JOB_GET_CLIPS.Visibility = Visibility.Visible;
            ADD_JOB_TARGET.Visibility = Visibility.Visible;

            // Frame movements
            OneFrameBackPreviewerGC.Visibility = Visibility.Visible;
            OneFrameForwardPreviewerGC.Visibility = Visibility.Visible;
            AnotherCheckStartButton.Visibility = Visibility.Visible;
            OneFrameBackPreviewerGC2.Visibility = Visibility.Visible;
            OneFrameForwardPreviewerGC2.Visibility = Visibility.Visible;
            AnotherCheckStartButton2.Visibility = Visibility.Visible;

            // The hint in GC
            GC_Max_pos_hint.Visibility = Visibility.Visible;
            /// </Get_Clips>

        }

        private void SetupBottomLeftForProcessMode(StackPanel sp)
        {
            foreach (var s in sp.Children.OfType<StackPanel>())
                foreach (var el in s.Children)
                    (el as FrameworkElement).Visibility = Visibility.Collapsed;

            /// <Get_Clips>
            // timestamps
            GET_CLIPS_START.Visibility = Visibility.Visible;
            GET_CLIPS_END.Visibility = Visibility.Collapsed;
            MPV_Reset_GC.Visibility = Visibility.Collapsed;

            // out file name
            GET_CLIPS_OUT_TBX.Visibility = Visibility.Visible;
            MPV_ADD_JOB_GET_CLIPS.Visibility = Visibility.Visible;
            ADD_JOB_TARGET.Visibility = Visibility.Visible;

            // Frame movements
            OneFrameBackPreviewerGC.Visibility = Visibility.Visible;
            OneFrameForwardPreviewerGC.Visibility = Visibility.Visible;
            AnotherCheckStartButton.Visibility = Visibility.Visible;
            OneFrameBackPreviewerGC2.Visibility = Visibility.Collapsed;
            OneFrameForwardPreviewerGC2.Visibility = Visibility.Collapsed;
            AnotherCheckStartButton2.Visibility = Visibility.Collapsed;

            // The hint in GC
            GC_Max_pos_hint.Visibility = Visibility.Collapsed;
            /// </Get_Clips>

            /// <Process>
            PROCESS_TIME_T.Visibility = Visibility.Visible;
            Process_FileNameHint.Visibility = Visibility.Visible;
            I_Know_the_process_input_file_name.Visibility = Visibility.Visible;
            I_Know_the_hint.Visibility = Visibility.Visible;

            PreviewIKnowPathBTN.Visibility = Visibility.Visible;
            LoadProcessVideoSource.Visibility = Visibility.Visible;
            CopyProcessVideoPath.Visibility = Visibility.Visible;
            ProcessClearCbx.Visibility = Visibility.Visible;
            /// </Process>
        }

        private void MenuItem_Click(object sender, RoutedEventArgs e)
        {
            var menuItem = sender as MenuItem;
            var vi1 = "_Home";
            var vi2 = "_Volume";
            var vi3 = "_Get clips";
            var vi4 = "_Process";
            // Mode
            previousState.CurrentState = state.CurrentState;
            if (menuItem.Header.ToString() == vi1) state.CurrentState = States.Home;
            if (menuItem.Header.ToString() == vi2) state.CurrentState = States.Volume;
            if (menuItem.Header.ToString() == vi3) state.CurrentState = States.Clips;
            if (menuItem.Header.ToString() == vi4) state.CurrentState = States.Process;
            var h = menuItem.Header.ToString();
            if (h == vi1 || h == vi2 || h == vi3 || h == vi4)
            {
                if (Player != null)
                {
                    Player.PauseIfPlaying();
                }
                ChangeView();
            }

            // View
            //if (menuItem.Header.ToString() == "_Toggle dark theme") MessageBox.Show(Application.Current.MainWindow, "Currently not implemented");
            if (menuItem.Header.ToString() == "_Randomize home background") setRandomBg();

            // Edit
            if (menuItem.Header.ToString() == "_Keybindings") new KeybindSettings().ShowDialog();
            if (menuItem.Header.ToString() == "_Edit all config")
            {
                var oldBgs = (config.conf.Folders.BgsPath, config.conf.Folders.BgsIncludeSubfolders);
                // show the new pictures right away if the background folder settings changed
                if (new ConfigSetup().ShowDialog() == true && oldBgs != (config.conf.Folders.BgsPath, config.conf.Folders.BgsIncludeSubfolders))
                    setRandomBg(firstTime: true);
            }
            if (menuItem.Header.ToString() == "_From vegas flac path") SetFromVegasFlacPath();
            if (menuItem.Header.ToString() == "_Into vegas mp4 path") SetIntoVegasMp4Path();
            if (menuItem.Header.ToString() == "_Default render output path") SetDefaultOutPath();
            if (menuItem.Header.ToString() == "_Don't clear textboxes on focus") ToggleOnTextBoxClearing(true);
            if (menuItem.Header.ToString() == "_Show output sub-folder field on jobs") ToggleOutSubfolderField(true);
            if (menuItem.Header.ToString() == "_ffmpeg settings")
            {
                var savePressed = new editffmpegstuff().ShowDialog() ?? false;
                if (savePressed)
                {
                    // nothing here for now
                }
                config.UpdateConfig(); // so that the 1/2 pass boolean gets updated
                UpdateStartButton();
                return;
            }
            if (menuItem.Header.ToString() == "_Render settings (jobs at once)") OpenRenderSettings();

            // Help
            if (menuItem.Header.ToString() == "_About") new About().ShowDialog();
            if (menuItem.Header.ToString() == "_Open AmqTool folder (config files)") Process.Start(AppDomain.CurrentDomain.BaseDirectory);

            // Context menu on image in organizing mode
            //if (menuItem.Header.ToString() == "_Copy Image") copyImageToClipboard();
            //if (menuItem.Header.ToString() == "_Delete Image") deleteImage();
            //if (menuItem.Header.ToString() == "_Rotate right") rotateImageRight();
            //if (menuItem.Header.ToString() == "_Open in editing mode") enterEditingMode(PicHandler.CurrentImage.imageSrc);
            //if (menuItem.Header.ToString() == "_Open in advanced mode") enterAdvancedMode(PicHandler.CurrentImage.imageSrc);

            // File
            if (menuItem.Header.ToString() == "_Open media")
            {
                if (state.CurrentState == States.Home)
                {
                    var res = MessageBox.Show(Application.Current.MainWindow, "Opening a file while on the home screen will send you to GET CLIPS mode.\n\n" +
                        "Do you wish to continue?", "Drag event", MessageBoxButton.YesNo, MessageBoxImage.Question);
                    if (res == MessageBoxResult.No) return;
                }
                var files = new string[] { getMediaPathFromOfd() };
                if (files.Length > 0 && (files[0] == null || files[0] == ""))
                {
                    MessageBox.Show(Application.Current.MainWindow, "Something went wrong when opening this file.", "Error!", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                if (files.Length > 0 && files[0] == "</:?NoFileSelected*|>")
                {
                    return;
                }
                // from the home screen actually go to get clips (like the question above says); enterGetClipsMode loads the file itself
                enterGetClipsMode(files, ActuallyDontChangeView: state.CurrentState != States.Home);
                return;
            }
            if (menuItem.Header.ToString() == "_Open default render output directory")
            {
                var path = config.conf.Folders.DefaultOutPath;
                if (Directory.Exists(path))
                    Process.Start(path);
                else
                    MessageBox.Show(Application.Current.MainWindow, $"{path}\n\nDeafult render output path doesn't exist", "Please fix in Edit > Default output path (or Edit all config)", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            if (menuItem.Header.ToString() == "_Open default volume checker directory")
            {
                var path = config.conf.Folders.VolumeCheckerPath;
                if (Directory.Exists(path))
                    Process.Start(path);
                else
                    MessageBox.Show(Application.Current.MainWindow, $"{path}\n\nDeafult volume checker out path doesn't exist", "Please fix in Edit > Edit all config", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            if (menuItem.Header.ToString() == "_Export current jobs list")
            {

            }

            if (menuItem.Header.ToString() == "_Import expored jobs json")
            {
                //getMediaPathFromOfd TODODODODODODODODODODDODO
            }
            //if (menuItem.Header.ToString() == "_Save") _Edi_Save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            //if (menuItem.Header.ToString() == "_Save as") saveThePic(true);
        }

        private async void Selec_Mode_Button_Click(object sender, RoutedEventArgs e)
        {
            var btn = sender as Button;
            if (btn.Name == "B_Mp4_to_mkv")
            {
                var files = await Mp4ToMkv();
                if (files == null) return;
                TaskbarItemInfo.ProgressState = TaskbarItemProgressState.Normal;
                TaskbarItemInfo.ProgressValue = 1;
                var res = MessageBox.Show(Application.Current.MainWindow, string.Join("\n", files) + "\n\nDo you want to open the output folder?", "Done converting to MP4", MessageBoxButton.YesNo, MessageBoxImage.Question);
                TaskbarItemInfo.ProgressState = TaskbarItemProgressState.None;
                TaskbarItemInfo.ProgressValue = 0;
                if (res == MessageBoxResult.Yes && Directory.Exists(config.conf.Folders.IntoVegasMp4Path))
                    Process.Start(config.conf.Folders.IntoVegasMp4Path);
                return;
            }

            if (btn.Name == "B_Extract_audio")
            {
                var files = await AnythingToAudio();
                if (files == null) return;
                TaskbarItemInfo.ProgressState = TaskbarItemProgressState.Normal;
                TaskbarItemInfo.ProgressValue = 1;
                var res = MessageBox.Show(Application.Current.MainWindow, string.Join("\n", files) + "\n\nDo you want to open the output folder?", "Done extracting audio", MessageBoxButton.YesNo, MessageBoxImage.Question);
                TaskbarItemInfo.ProgressState = TaskbarItemProgressState.None;
                TaskbarItemInfo.ProgressValue = 0;
                if (res == MessageBoxResult.Yes && Directory.Exists(config.conf.Folders.IntoVegasMp4Path))
                    Process.Start(config.conf.Folders.IntoVegasMp4Path);
                return;
            }

            if (Player != null)
                Player.Stop();
            if (btn.Name == "B_Volume")
                if (!enterVolumeMode()) return;
            if (btn.Name == "B_Clips")
                if (!enterGetClipsMode()) return;
            if (btn.Name == "B_Process")
                if (!enterProcessMode()) return;

            ChangeView(true);
        }

        private async Task<string[]> Mp4ToMkv()
        {
            var files = getMultipleMediaPathFromOfd(filter: "*.mkv; *.ts; *.webm");
            if (files == null) return null;
            mkvmp4_total += files.Length;
            foreach (var f in files)
            {
                MkvToMp4Hint.Text = $"processing... Done with {mkvmp4_done_num}/{mkvmp4_total}";
                var o = f.Split('\\').Last().Replace(".mkv", "");
                o = $"{config.conf.Folders.IntoVegasMp4Path}\\{o}.mp4";
                string _ = await Task.Run(() => RunCommandAndGetOutput("ffmpeg", mkv_to_mp4_for_vegas(f, o)));
                mkvmp4_done_num++;
                MkvToMp4Hint.Text = $"processing... Done with {mkvmp4_done_num}/{mkvmp4_total}";
            }
            if (mkvmp4_done_num == mkvmp4_total)
            {
                mkvmp4_done_num = 0;
                mkvmp4_total = 0;
                MkvToMp4Hint.Text = "Select files to convert to mp4";
            }
            return files;
        }

        private async Task<string[]> AnythingToAudio()
        {
            var files = getMultipleMediaPathFromOfd(filter: "*.mkv; *.ts; *.mp4; *.webm; *.avi; *.m4a; *.mp3; *.flac"); ;
            if (files == null) return null;
            extractAudio_total += files.Length;
            foreach (var f in files)
            {
                ExtractAudioHint.Text = $"processing... Done with {extractAudio_done_num}/{extractAudio_total}";
                var o = System.IO.Path.GetFileNameWithoutExtension(f); // not Split('.').First(): "Show.S01E01.mkv" and "Show.S01E02.mkv" would both become "Show"
                o = $"{config.conf.Folders.IntoVegasMp4Path}\\{o}.flac";
                string _ = await Task.Run(() => RunCommandAndGetOutput("ffmpeg", make_audio_from_input(f, o)));
                extractAudio_done_num++;
                ExtractAudioHint.Text = $"processing... Done with {extractAudio_done_num}/{extractAudio_total}";
            }
            if (extractAudio_done_num == extractAudio_total)
            {
                extractAudio_done_num = 0;
                extractAudio_total = 0;
                ExtractAudioHint.Text = "Select files to convert to flac";
            }
            return files;

        }
        #endregion

        #region Some Events
        private void ProcessVideoSource_Click(object sender, RoutedEventArgs e)
        {
            var btn = sender as Button;
            if (btn.Name == "LoadProcessVideoSource")
            {
                var path = getMediaPathFromOfd();
                if (File.Exists(path))
                {
                    I_Know_the_process_input_file_name.Text = path;
                    // PROCESS_TIME_T.Text = "TimeLen(-t)";
                }
            }
            if (btn.Name == "CopyProcessVideoPath")
                CopyFeedback.Copy(I_Know_the_process_input_file_name.Text, btn, "path");
            if (btn.Name == "ProcessClearCbx")
                I_Know_the_process_input_file_name.Text = "I know the video file path (priority over player)";
            if (btn.Name == "PreviewIKnowPathBTN")
            {
                time_len_txt_existed = PROCESS_TIME_T.Text; // because media loaded event will overwrite it, don't want that here
                LoadVideoIntoPlayer(I_Know_the_process_input_file_name.Text);
                Player.PlayIfPaused();
            }
        }

        private async void OneFramePreviewerGC_Click(object sender, RoutedEventArgs e)
        {
            var btn = (sender as Button);
            if (Player._player.Duration == TimeSpan.FromSeconds(0)) return;

            OneFrameBackPreviewerGC.IsEnabled = false;
            OneFrameForwardPreviewerGC.IsEnabled = false;
            AnotherCheckStartButton.IsEnabled = false;

            bool isPlaying = Player.isPlaying();
            Player.PauseIfPlaying();

            bool blue = true;
            // blue
            if (btn.Name == "OneFrameBackPreviewerGC")
            {
                Player._player.Position = Player.startTimestamp.Time;
                while (Player._player.Position == Player.startTimestamp.Time)
                {
                    if (Player._player.Position == TimeSpan.FromSeconds(0))
                        break;
                    Player._player.PreviousFrame();
                    await Task.Delay(2);
                }
            }
            if (btn.Name == "OneFrameForwardPreviewerGC")
            {
                Player._player.Position = Player.startTimestamp.Time;
                while (Player._player.Position == Player.startTimestamp.Time)
                {
                    if (Player._player.Position == Player._player.Duration)
                        break;
                    Player._player.NextFrame();
                    await Task.Delay(2);
                }
            }

            // orange
            if (btn.Name == "OneFrameBackPreviewerGC2")
            {
                if (Player.endTimestamp.Time < Player._player.Duration)
                {
                    blue = false;
                    if (Player.maxPossible != null)
                        Player.maxPossible = TimeSpan.MaxValue;

                    Player._player.Position = Player.endTimestamp.Time;
                    while (Player._player.Position == Player.endTimestamp.Time)
                    {
                        if (Player._player.Position == TimeSpan.FromSeconds(0))
                            break;
                        Player._player.PreviousFrame();
                        await Task.Delay(2);
                    }
                    if (Player.maxPossible != null)
                        Player.maxPossible = Player._player.Position;
                }
                else
                {
                    MessageBox.Show(Application.Current.MainWindow, "Functionality currently disabled when the end timestamp is at max because of mpv's buggy behaviour.");
                }

            }
            if (btn.Name == "OneFrameForwardPreviewerGC2")
            {
                if (Player.endTimestamp.Time < Player._player.Duration)
                {
                    blue = false;
                    if (Player.maxPossible != null)
                        Player.maxPossible = TimeSpan.MaxValue;

                    Player._player.Position = Player.endTimestamp.Time;
                    while (Player._player.Position == Player.endTimestamp.Time)
                    {
                        if (Player._player.Position == Player._player.Duration)
                            break;
                        Player._player.NextFrame();
                        await Task.Delay(2);
                    }
                    if (Player.maxPossible != null)
                        Player.maxPossible = TimeSpan.MaxValue;
                }
                else
                {
                    MessageBox.Show(Application.Current.MainWindow, "Functionality currently disabled when the end timestamp is at max because of mpv's buggy behaviour.");
                }
            }

            await Task.Delay(5);
            var str = Player._player.Position.ToString().TrimEnd('0');
            if (!Player._player.Position.ToString().Contains(".")) str = Player._player.Position.ToString();

            if (blue)
            {
                Player.startTimestamp.UpdateTime(str);
                GET_CLIPS_START.Text = str;
            }
            else
            {
                Player.endTimestamp.UpdateTime(str);
                GET_CLIPS_END.Text = str;
            }

            if (isPlaying) Player.PlayIfPaused();

            OneFrameBackPreviewerGC.IsEnabled = true;
            OneFrameForwardPreviewerGC.IsEnabled = true;
            AnotherCheckStartButton.IsEnabled = true;
        }

        private void AnotherCheckStartButton_Click(object sender, RoutedEventArgs e)
        {
            var btn = sender as Button;
            if (btn.Name == "AnotherCheckStartButton2")
            {
                Player.maxPossible = Player.endTimestamp.Time;

                Player._player.Position = TimeSpan.FromSeconds(Player.endTimestamp.Time.TotalSeconds - 3);
                //Player.MoveBySeconds(-4);
                Player.PlayIfPaused();
            }
            else
            {
                Player._player.Position = Player.startTimestamp.Time;
                Player.PlayIfPaused();
            }
        }
        private void Player_Grid_MouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (Player != null)
            {
                int _chg = 5;
                int change = e.Delta > 0 ? _chg : -_chg;
                Player.ChangeVolume(change);
            }

        }

        private void TXT_Chg(object sender, TextChangedEventArgs e)
        {
            var tbx = (sender as TextBox);
            if (tbx.Name == "GET_CLIPS_START")
            {
                if (Player == null) return;
                Player.startTimestamp.UpdateTime(tbx.Text);
            }
            if (tbx.Name == "GET_CLIPS_END")
            {
                if (Player == null) return;
                Player.endTimestamp.UpdateTime(tbx.Text);
            }
            if (tbx.Name == "I_Know_the_process_input_file_name")
            {
                if (tbx.Text != "I know the video file path (priority over player)" && tbx.Text != "")
                {
                    if (File.Exists(tbx.Text))
                    {
                        //PROCESS_TIME_T.Text = "TimeLen(-t)"; // clear for the new timestamps to be inputted
                        I_Know_the_hint.Text = "Path is valid.";
                        PreviewIKnowPathBTN.Style = (Style)Application.Current.Resources["JobsBTN_CheckVideo_ik_valid"];
                    }
                    else
                    {
                        I_Know_the_hint.Text = "Invalid path!";
                        PreviewIKnowPathBTN.Style = (Style)Application.Current.Resources["JobsBTN_CheckVideo_ik_invalid"];
                    }
                }
                if (tbx.Text == "I know the video file path (priority over player)")
                {
                    I_Know_the_hint.Text = "";
                    PreviewIKnowPathBTN.Style = (Style)Application.Current.Resources["JobsBTN_CheckVideo_ik_invalid"];
                }

            }
        }

        public string tmp_txt = "";
        private void TXT_GotFocus(object sender, RoutedEventArgs e)
        {
            if (config.conf.WindowProps.DontClearTextBoxes) return;
            var tbx = (sender as TextBox);
            if (tbx.IsReadOnly) return;
            if (tbx.ToolTip?.ToString() == "Set output file name. (anything but 'outFileNameHere' is allowed)" && tbx.Text != "outFileNameHere") return;
            if (tbx.ToolTip?.ToString() == "Set output sub folder name. (anything but 'outFileSubDirectory' is allowed)") return;
            if (tbx.Name == "I_Know_the_process_input_file_name") tbx.MinWidth = tbx.ActualWidth;

            tmp_txt = tbx.Text;
            tbx.Text = "";
        }

        private void TXT_LostFocus(object sender, RoutedEventArgs e)
        {
            if (config.conf.WindowProps.DontClearTextBoxes) return;
            var tbx = (sender as TextBox);
            if (tbx.IsReadOnly) return;
            if (tbx.ToolTip?.ToString() == "Set output file name. (anything but 'outFileNameHere' is allowed)" && tbx.Text != "" && tmp_txt != "outFileNameHere") return;
            if (tbx.ToolTip?.ToString() == "Set output sub folder name. (anything but 'outFileSubDirectory' is allowed)") return;
            if (tbx.Name == "I_Know_the_process_input_file_name") tbx.MinWidth = 235; // same as in xaml


            if (tbx.Text == "" && tmp_txt != "")
            {
                tbx.Text = tmp_txt;
                tmp_txt = "";
            }
        }

        private async void MPV_Btn_Click(object sender, RoutedEventArgs e)
        {
            var btn = (sender as Button);

            if (btn.Name == "MULTI_INPUT_VOLUME")
            {
                new MultiInputWindow().ShowDialog();
            }

            if (btn.Name == "STOP_JOBS")
            {
                if (MessageBox.Show(Application.Current.MainWindow, "Are you sure?", "Cancel all jobs", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                KillRenders();
                // MessageBox.Show(Application.Current.MainWindow, "Jobs stopped.", "", MessageBoxButton.OK, MessageBoxImage.Information);
                // SwitchToMpv(); No need to do this here because RenderJobs() does it once everything has stopped
                return;
            }

            if (btn.Name == "UPLOAD_ALL_JOBS")
            {
                await UploadAllNotUploaded();
                return;
            }

            if (btn.Name == "CLEAR_ALL_JOBS")
            {
                if (state.CurrentState == States.Volume)
                {
                    VolumeJobs.ClearJobsOBS();
                    return;
                }

                if (JobsOBS.Count == 0)
                {
                    MessageBox.Show(Application.Current.MainWindow, "There are no jobs in the list right now.", "No jobs to clear", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                var res = MessageBox.Show(Application.Current.MainWindow, $"Are you sure that you want to clear the entire jobs list ({JobCount(JobsOBS.Count)}, all categories)?\nThis action can not be undone!", "Clearing jobs", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (res == MessageBoxResult.Yes)
                {
                    JobsOBS.Clear();
                    UpdateJobsJsonFile();
                }

                return;
            }

            if (btn.Name == "MPV_Reset_GC")
            {
                Player.PauseIfPlaying();
                Player.startTimestamp.Reset(Player._player, start: true);
                Player.endTimestamp.Reset(Player._player, start: false);
                StartTime = "00:00:00.000";
                EndTime = Player.endTimestamp.StrVal;
            }

            if (btn.Name == "CLIPS_START_JOBS")
                await StartJobs();
        }

        /// <summary>Checks all jobs that aren't rendered yet and renders them. With a category only the ones in it</summary>
        private async Task StartJobs(JobCategory only = null)
        {
            var jobs = (only == null ? JobsOBS : JobsIn(only)).Where(x => !x.JobFinished).ToList();
            if (jobs.Count == 0)
            {
                MessageBox.Show(Application.Current.MainWindow, "There are no unprocessed jobs in the list.", "Cancelling.", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // Names typed into the jobs list skip the Add job checks. A '_' shifts the file name parsing of the
            // volume edit (it would delete the 0 volume render and misname the new one), invalid characters fail the render.
            foreach (var j in jobs)
            {
                var name = j.OutFileName ?? "";
                if (name.Contains('_') || name.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0)
                {
                    ShowJob(j);
                    MessageBox.Show(Application.Current.MainWindow, $"{j.ShowTitle}\n\nThe out file name \"{name}\" can't be used: no _ (underscore) and none of these: \\ / : * ? \" < > |\n\nRename it in the jobs list and start again.", "Invalid out file name", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
            }

            string t = ((int)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds).ToString();
            BackupJobsJsonFile(t);

            List<string> test = new List<string>();
            var outFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase); // several render at once, two must never write the same file
            foreach (var j in jobs)
            {
                bool isOK = true;

                foreach (var q in new string[] { "720", "480", "mp3" })
                {
                    // This isgnores the subdirectory setting
                    var aa = j.BuildFinalOutName(q, 0, true);
                    // Only what's ticked gets written. (Process mode renders lose the TMP-- in the end)
                    if (RenderEstimate.Qualities(j).Contains(q) && !outFiles.Add(aa.Replace("TMP--", "")) && q != "mp3")
                    {
                        isOK = false;
                        j.DisableJob();
                        UpdateJobsJsonFile();
                        ShowJob(j);
                        var res = MessageBox.Show(Application.Current.MainWindow, $"Why are you trying to render this same file twice? Disabling and skipping this job.\n\n{aa}\n\nStart/continue render process anyway?", "Invalid job.", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                        if (res == MessageBoxResult.No) return;
                        break;
                    }
                    test.Add(aa);
                }
                if (!isOK) continue;

                var err = j.ValidateJob(); // Check here if job is fine
                if (err == "") continue;
                j.DisableJob();
                UpdateJobsJsonFile();
                ShowJob(j);
                j.JobFinished = true;
                MessageBox.Show(Application.Current.MainWindow, $"{j.ShowTitleToolTip}\n\n{err}", "Invalid job. Re-add it or just delete it.", MessageBoxButton.OK, MessageBoxImage.Warning);
                j.ShowTitleToolTip += $"   DISABLED BECASUE:   {err}";
                return;
            }
            LogWhichTimestampWhatWasDone(t, string.Join("\n", test));
            test.Clear();

            await RenderJobs(jobs);
        }

        #region Rendering the jobs
        // Everything here runs on the UI thread, only the ffmpegs (RunRenderFfmpeg) are waited for on threads of their own.
        // isProcessing is true while jobs are rendering, setting it to false (KillRenders) stops them.

        readonly ObservableCollection<RenderLane> renderLanes = new ObservableCollection<RenderLane>(); // the tabs above the console
        RenderProgress renderProgress; // null when nothing is rendering
        readonly HashSet<AmqJob> renderRun = new HashSet<AmqJob>(); // the jobs of the run that's going on, also the ones that are done or still waiting
        readonly Stopwatch renderClock = new Stopwatch();
        double renderClockRead;
        readonly List<string> renderFailed = new List<string>();
        readonly SemaphoreSlim mp3Lock = new SemaphoreSlim(1, 1);

        readonly List<Process> renderProcesses = new List<Process>(); // the ffmpegs that are rendering right now
        readonly object renderLock = new object();

        /// <summary>How many jobs render at the same time, set in the render settings</summary>
        public static int JobsAtOnce => Math.Max(1, Math.Min(RenderEstimate.MaxAtOnce, config.conf.WindowProps.JobsAtOnce));

        /// <summary>Renders the unfinished ones of these jobs and tells when it's done</summary>
        private async Task RenderJobs(IEnumerable<AmqJob> jobs)
        {
            var todo = new Queue<AmqJob>(jobs.Where(x => !x.JobFinished));
            renderRun.UnionWith(todo);
            renderProgress = new RenderProgress(todo, config.conf.WindowProps.Use2PassEnc, config.conf.WindowProps.RenderSpeeds);
            renderClock.Restart();
            renderClockRead = 0;
            renderFailed.Clear();
            ProgBar_Jobs_Val = 0;
            RENDER_INFO.Text = "";
            TaskbarItemInfo.ProgressState = TaskbarItemProgressState.Paused;
            TaskbarItemInfo.ProgressValue = 0;

            IsFalseAllPropsJobs();
            PrepareSubpathsForJobOutputs();
            foreach (var j in JobsOBS) j.UnlockWhileOthersRender(); // the ones that were finished before
            SwitchToConsole();
            isProcessing = true;

            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            timer.Tick += (s, e) =>
            {
                try { ShowRenderProgress(); } catch { } // it only shows something, that must never get in the way of the renders
            };
            timer.Start();

            var running = new List<Task>();
            bool first = true;
            while (running.Count > 0 || (isProcessing && todo.Count > 0))
            {
                // JobsAtOnce is read every time, so it can be changed while the jobs are rendering
                while (isProcessing && todo.Count > 0 && running.Count < JobsAtOnce)
                    running.Add(RenderJob(todo.Dequeue(), FreeLane()));
                if (first)
                {
                    first = false;
                    // bring the ones that just started into view, the finished jobs above them can be a long list
                    ScrollToJob(renderLanes.Last().Job);
                    JobsLV.UpdateLayout();
                    ScrollToJob(renderLanes[0].Job);
                    RenderTabs.SelectedIndex = 0;
                    try { ShowRenderProgress(); } catch { }
                }
                await Task.WhenAny(running.Concat(new[] { Task.Delay(500) }));
                running.RemoveAll(x => x.IsCompleted);
            }
            timer.Stop();
            if (window_closing) return;

            bool stopped = !isProcessing;
            if (!stopped)
            {
                ProgBar_Jobs_Val = 100;
                RENDER_INFO.Text = "";
            }
            TaskbarItemInfo.ProgressState = stopped ? TaskbarItemProgressState.Error : TaskbarItemProgressState.Normal;
            TaskbarItemInfo.ProgressValue = 1;

            var msg = "Job process has finished.";
            if (!stopped)
                msg += $"\n\n{renderProgress.JobsTotal} job{(renderProgress.JobsTotal == 1 ? "" : "s")} in {RenderEstimate.Friendly(renderClock.Elapsed.TotalSeconds)}.";
            if (renderFailed.Count > 0)
                msg += $"\n\nSomething went wrong with (see the red 720/480/mp3 in the jobs list):\n{string.Join("\n", renderFailed)}";
            MessageBox.Show(Application.Current.MainWindow, msg, stopped ? "Terminated" : "Done", MessageBoxButton.OK, renderFailed.Count > 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);

            TaskbarItemInfo.ProgressState = TaskbarItemProgressState.None;
            TaskbarItemInfo.ProgressValue = 0;

            foreach (var j in JobsOBS)
                j.WeDone();
            UpdateJobsJsonFile();
            config.UpdateConfig(); // the learned render speeds

            renderProgress = null;
            renderRun.Clear();
            isProcessing = false;
            RefreshCategories();
            SwitchToMpv();
        }

        /// <summary>A tab nobody is rendering in, or a new one</summary>
        private RenderLane FreeLane()
        {
            var lane = renderLanes.FirstOrDefault(x => !x.Busy);
            if (lane == null)
            {
                lane = new RenderLane(renderLanes.Count);
                renderLanes.Add(lane);
                RenderOutputs.Children.Add(lane.Output);
            }
            return lane;
        }

        private async Task RenderJob(AmqJob j, RenderLane lane)
        {
            TickRenderClock();
            renderProgress.JobStarted(j);
            lane.Start(j);
            j.RenderingBrush = lane.Color;
            RefreshCategories();

            bool ok = true;
            try
            {
                if (j.Render720_ChkB) ok &= await RenderVideo("720", j, lane);
                else j.AboveChkbx7 = new AboveChbxRenderStatus().skipping;

                if (isProcessing)
                {
                    if (j.Render480_ChkB) ok &= await RenderVideo("480", j, lane);
                    else j.AboveChkbx4 = new AboveChbxRenderStatus().skipping;
                }
                if (isProcessing)
                {
                    if (j.RenderMP3_ChkB) ok &= await RenderMp3(j, lane);
                    else j.AboveChkbx3 = new AboveChbxRenderStatus().skipping;
                }
                if (isProcessing) // otherwise it was stopped somewhere in the middle, so it's not finished
                {
                    j.JobFinished = true;
                    j.UnlockWhileOthersRender();
                    UpdateJobsJsonFile();
                }
            }
            catch (Exception ex) // whatever it was, the other jobs go on
            {
                ok = false;
                lane.Write(ex.Message);
            }

            TickRenderClock();
            if (isProcessing)
            {
                renderProgress.JobEnded(j);
                lane.Percent = 100;
                if (!ok) renderFailed.Add(j.OutFileName);
            }
            lane.Finish(!isProcessing ? "stopped" : ok ? "done" : "failed");
            RefreshCategories();
        }

        /// <param name="quality">720/480</param>
        /// <returns>false if it failed</returns>
        private async Task<bool> RenderVideo(string quality, AmqJob j, RenderLane lane)
        {
            var crf = quality == "720" ? j.Crf720 : j.Crf480;
            bool twoPass = config.conf.WindowProps.Use2PassEnc;
            bool ok = false;
            StartPart(j, quality, lane);
            try
            {
                await Task.Delay(200);
                var outF = j.BuildFinalOutName(quality, 0);
                var bs = GetOrFixUpOutDirForThisJob(j);
                var o1 = $"{bs}\\{outF}";
                string ss = j.Timestamps.startTime_SS, to = j.Timestamps.endTime_TO, aid = (j.UsedAudioId_Warning1Based - 1).ToString();

                lane.VideoSecondsUnsure = true;
                if (twoPass)
                {
                    var log = PassLogFor(lane);
                    lane.Pass = 1;
                    await RunRenderFfmpeg(lane, render_gcP1(ss, to, j.ShowTitleFullPath, aid, crf, quality, o1, log));
                    lane.Pass = 2;
                    await RunRenderFfmpeg(lane, render_gcP2(ss, to, j.ShowTitleFullPath, aid, crf, quality, o1, log));
                    DeletePassLog(log);
                }
                else
                {
                    await RunRenderFfmpeg(lane, render_gcJust1(ss, to, j.ShowTitleFullPath, aid, crf, quality, o1));
                }

                if (!isProcessing) return true;
                if (quality == "720")
                {
                    j.Rendered720File = o1;
                    j.Rendered720File_VOL0 = j.Rendered720File;
                }
                if (quality == "480")
                {
                    j.Rendered480File = o1;
                    j.Rendered480File_VOL0 = j.Rendered480File;
                }
                if (!File.Exists(o1) || new FileInfo(o1).Length == 0)
                {
                    var er = File.Exists(o1) ? "file size is 0" : "file doesn't exist";
                    throw new Exception($"Something went wrong. ({er}) ({o1})");
                }

                if (j.FromState == States.Process)
                {
                    var fin = $"{bs}\\{outF.Substring(5)}"; // Remove the TMP-- from thhe file name
                    await RunRenderFfmpeg(lane, put_flac_on_vid(o1, j.AudioReplacementPath, fin));
                    if (quality == "720")
                    {
                        j.Rendered720File = fin;
                        j.Rendered720File_VOL0 = j.Rendered720File;
                    }
                    if (quality == "480")
                    {
                        j.Rendered480File = fin;
                        j.Rendered480File_VOL0 = j.Rendered480File;
                    }
                }

                if (!isProcessing) return true;
                if (j.VolumeChangeValue != 0)
                {
                    string actualFin = "";
                    if (quality == "720")
                    {
                        j.Rendered720File_VOL0 = j.Rendered720File;
                        actualFin = await make_new_changedvolume_media(j.VolumeChangeValue, j.Rendered720File);
                        j.Rendered720File = actualFin;
                    }
                    if (quality == "480")
                    {
                        j.Rendered480File_VOL0 = j.Rendered480File;
                        actualFin = await make_new_changedvolume_media(j.VolumeChangeValue, j.Rendered480File);
                        j.Rendered480File = actualFin;
                    }
                    j.maxVolume_meanVolume = await get_volume_data_db_only_video(actualFin);
                }

                if (!isProcessing) return true;
                if (quality == "720")
                {
                    j.FixUpBitrates(quality, await get_video_bitrate(j.Rendered720File));
                    j.__Rendered720File = true;
                    j.AboveChkbx7 = new AboveChbxRenderStatus().done;
                }
                if (quality == "480")
                {
                    j.FixUpBitrates(quality, await get_video_bitrate(j.Rendered480File));
                    j.__Rendered480File = true;
                    j.AboveChkbx4 = new AboveChbxRenderStatus().done;
                }
                ok = true;
            }
            catch (Exception ex)
            {
                if (quality == "720")
                    j.AboveChkbx7 = new AboveChbxRenderStatus().failed;
                if (quality == "480")
                    j.AboveChkbx4 = new AboveChbxRenderStatus().failed;
                lane.Write(ex.Message);
            }
            finally
            {
                EndPart(j, quality, lane, ok ? RenderEstimate.SpeedKey(quality, twoPass) : null);
            }
            return ok;
        }

        /// <returns>false if it failed</returns>
        private async Task<bool> RenderMp3(AmqJob j, RenderLane lane)
        {
            // One mp3 at a time: jobs with the same out name (but other crfs) have the same mp3 file. It only takes a moment anyway
            await mp3Lock.WaitAsync();
            bool ok = false;
            try
            {
                StartPart(j, "mp3", lane);
                if (!isProcessing) return true;
                // TODO IN the check before check if the audio time is actually the same as the input
                var outF = j.BuildFinalOutName("mp3", 0);
                var bs = GetOrFixUpOutDirForThisJob(j);
                var o1 = $"{bs}\\{outF}";

                if (j.FromState == States.Clips) // the job's mode, not the mode the window happens to be in
                {
                    await Task.Delay(200);
                    await RunRenderFfmpeg(lane, make_audio_from_input_ss_to(j.Timestamps.startTime_SS, j.Timestamps.endTime_TO, j.ShowTitleFullPath, (j.UsedAudioId_Warning1Based - 1).ToString(), o1));
                }
                if (j.FromState == States.Process)
                {
                    await RunRenderFfmpeg(lane, make_audio_from_input(j.AudioReplacementPath, o1));
                }

                if (!isProcessing) return true; // cut off in the middle
                if (!File.Exists(o1) || new FileInfo(o1).Length == 0)
                {
                    var er = File.Exists(o1) ? "file size is 0" : "file doesn't exist";
                    throw new Exception($"Something went wrong. ({er}) ({o1})");
                }

                j.RenderedMP3File_VOL0 = o1;
                if (j.VolumeChangeValue != 0)
                    o1 = await make_new_changedvolume_media(j.VolumeChangeValue, o1);
                j.RenderedMP3File = o1;
                j.AboveChkbx3 = new AboveChbxRenderStatus().done;
                ok = true;
            }
            catch (Exception ex)
            {
                j.AboveChkbx3 = new AboveChbxRenderStatus().failed;
                lane.Write(ex.Message);
            }
            finally
            {
                mp3Lock.Release();
                EndPart(j, "mp3", lane, null);
            }
            return ok;
        }

        private void StartPart(AmqJob j, string quality, RenderLane lane)
        {
            TickRenderClock();
            renderProgress.PartStarted(j, quality);
            lane.Pass = 0;
            lane.VideoSeconds = RenderEstimate.VideoSeconds(j);
            lane.VideoSecondsUnsure = false;
            j.RenderingNow = quality; // highlights the job in the list
        }

        /// <param name="speedKey">what to remember the speed as, null = don't</param>
        private void EndPart(AmqJob j, string quality, RenderLane lane, string speedKey)
        {
            j.RenderingNow = null;
            lane.Pass = 0;
            lane.BitrateTooHigh = false;
            TickRenderClock();
            double speed = renderProgress.PartEnded(j, quality, lane.VideoSeconds);
            if (speedKey == null || lane.VideoSeconds < 15) return; // short tests are mostly ffmpeg starting up
            var conf = config.conf.WindowProps;
            if (conf.RenderSpeeds == null) conf.RenderSpeeds = new Dictionary<string, double>();
            double before;
            conf.RenderSpeeds[speedKey] = Math.Round(conf.RenderSpeeds.TryGetValue(speedKey, out before) ? (before + speed) / 2 : speed, 2);
        }

        private void TickRenderClock()
        {
            double now = renderClock.Elapsed.TotalSeconds;
            renderProgress.Tick(Math.Min(5, now - renderClockRead)); // (not the whole night if the PC was asleep)
            renderClockRead = now;
        }

        /// <summary>Every second while rendering</summary>
        private void ShowRenderProgress()
        {
            if (renderProgress == null) return;
            TickRenderClock();
            foreach (var lane in renderLanes.Where(x => x.Busy))
            {
                lane.Percent = renderProgress.PercentOf(lane.Job);
                var part = lane.Job.RenderingNow ?? "";
                if (lane.Pass > 0) part += $" pass {lane.Pass}/2";
                lane.Status = $"{lane.Percent:0}%  ·  {part}  ·  {TimeLeftText(renderProgress.TimeLeftOf(lane.Job))}";
            }
            ProgBar_Jobs_Val = renderProgress.Percent;
            RENDER_INFO.Text = $"{TimeLeftText(renderProgress.TimeLeft(JobsAtOnce))}  ·  {renderProgress.JobsDone}/{renderProgress.JobsTotal} done";
            TaskbarItemInfo.ProgressValue = ProgBar_Jobs_Val / 100;
        }

        private static string TimeLeftText(double seconds) => $"{(seconds < 50 ? "" : "~")}{RenderEstimate.Friendly(seconds)} left";

        /// <summary>Runs one ffmpeg with its output in the lane's tab. Doesn't start it if the jobs were stopped in the meantime.</summary>
        private Task RunRenderFfmpeg(RenderLane lane, string args)
        {
            bool several = JobsAtOnce > 1;
            // A thread of its own: with many at once, blocked pool threads would hold up everything else that uses them
            return Task.Factory.StartNew(() =>
            {
                using (var process = new Process())
                {
                    process.StartInfo.FileName = config.conf.Execs.First(x => x.Name == "ffmpeg").Path;
                    process.StartInfo.Arguments = args;
                    process.StartInfo.UseShellExecute = false;
                    process.StartInfo.CreateNoWindow = true;
                    process.StartInfo.RedirectStandardOutput = true;
                    process.StartInfo.RedirectStandardError = true;
                    void show(string line)
                    {
                        if (line != null && !window_closing) Dispatcher.BeginInvoke(new Action(() => OnRenderOutput(lane, line)));
                    }
                    process.OutputDataReceived += (s, e) => show(e.Data);
                    process.ErrorDataReceived += (s, e) => show(e.Data); // for some reason ffmpeg likes to output to error? :thinking:

                    lock (renderLock)
                    {
                        if (!isProcessing) return;
                        process.Start();
                        renderProcesses.Add(process);
                    }
                    try
                    {
                        // several at once can use the whole CPU, this keeps the rest of the PC usable
                        if (several) process.PriorityClass = ProcessPriorityClass.BelowNormal;
                    }
                    catch { } // done already
                    process.BeginOutputReadLine();
                    process.BeginErrorReadLine();
                    process.WaitForExit(); // (also waits until all output has gone through show)
                    lock (renderLock) renderProcesses.Remove(process);
                    show($"process exited with code {process.ExitCode}\n");
                }
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }

        /// <summary>Stops all renders. RenderJobs() then finishes by itself</summary>
        private void KillRenders()
        {
            lock (renderLock)
            {
                isProcessing = false; // no job starts another ffmpeg after this
                foreach (var p in renderProcesses)
                    try { p.Kill(); } catch { } // just exited by itself
            }
        }

        /// <summary>One line from the ffmpeg of this lane</summary>
        private void OnRenderOutput(RenderLane lane, string line)
        {
            lane.Write(line);
            if (renderProgress == null || !lane.Busy || lane.Job.RenderingNow == null) return;

            if (lane.VideoSecondsUnsure && line.Contains("Duration:"))
            {
                // the end of the job can be after the end of the file ("use the entire audio length" jobs)
                lane.VideoSecondsUnsure = false;
                double fileEnd = RenderEstimate.ToSeconds(Regex.Match(line, @"Duration:\s*([\d:.]+)").Groups[1].Value);
                double start = RenderEstimate.ToSeconds(lane.Job.Timestamps.startTime_SS), end = RenderEstimate.ToSeconds(lane.Job.Timestamps.endTime_TO);
                if (fileEnd > start && fileEnd < end) lane.VideoSeconds = fileEnd - start;
            }

            if (!RenderLane.IsProgressLine(line) || lane.VideoSeconds <= 0) return;
            var time = Regex.Match(line, @"time=(\d[\d:.]+)");
            if (time.Success)
                renderProgress.Report(lane.Job, lane.Job.RenderingNow, RenderEstimate.ToSeconds(time.Groups[1].Value) / lane.VideoSeconds, lane.Pass);

            // the taskbar icon is red while something goes over 6000 kb/s
            var bitrate = Regex.Match(line, @"bitrate=\s*(\d+)");
            lane.BitrateTooHigh = bitrate.Success && int.TryParse(bitrate.Groups[1].Value, out int kbs) && kbs > 6000;
            TaskbarItemInfo.ProgressState = renderLanes.Any(x => x.BitrateTooHigh) ? TaskbarItemProgressState.Error : TaskbarItemProgressState.Paused;
        }

        // Where a 2 pass render keeps the results of pass 1 (ffmpeg makes <this>-0.log out of it)
        private static string PassLogFor(RenderLane lane)
        {
            var dir = config.conf.Folders.TmpPath;
            if (!Directory.Exists(dir)) dir = System.IO.Path.GetTempPath();
            return System.IO.Path.Combine(dir, $"amqtool_2pass_{lane.Number}");
        }

        private static void DeletePassLog(string log)
        {
            try
            {
                foreach (var f in Directory.GetFiles(System.IO.Path.GetDirectoryName(log), $"{System.IO.Path.GetFileName(log)}-*"))
                    File.Delete(f);
            }
            catch { } // the tmp folder gets emptied when closing anyway
        }

        private void RenderTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var selected = RenderTabs.SelectedItem as RenderLane;
            if (selected == null) return; // the player is showing instead (ToggleToMpv), or the run is over
            foreach (var lane in renderLanes)
                lane.Output.Visibility = lane == selected ? Visibility.Visible : Visibility.Collapsed;
            if (!isOnConsole) ToggleToConsole(); // back from previewing a finished job
            if (selected.Job != null) ScrollToJob(selected.Job);
        }

        private void RenderSettings_Click(object sender, RoutedEventArgs e) => OpenRenderSettings();

        private void OpenRenderSettings()
        {
            new RenderSettings(JobsOBS.Where(x => !x.JobFinished), renderProgress) { Owner = this }.ShowDialog();
            config.UpdateConfig();
            UpdateStartButton();
        }

        private void UpdateStartButton()
        {
            int waiting = JobsOBS.Count(x => !x.JobFinished);
            CLIPS_START_JOBS.Content = (waiting == 0 ? "Start jobs" : $"Start {JobCount(waiting)}") + (config.conf.WindowProps.Use2PassEnc ? "\n(2 pass)" : "");
            RENDER_SETTINGS.Content = JobsAtOnce.ToString();
        }
        #endregion

        private string GetOrFixUpOutDirForThisJob(AmqJob j)
        {
            var bs = config.conf.Folders.DefaultOutPath;
            if (!string.IsNullOrEmpty(j.OutFileSubDirectory) && j.OutFileSubDirectory != "outFileSubDirectory")
            {
                var sub = $"{config.conf.Folders.DefaultOutPath}\\{j.OutFileSubDirectory}";
                Directory.CreateDirectory(sub);
                return sub;
            }
            return bs;
        }

        private void IsFalseAllPropsJobs()
        {
            foreach (AmqJob item in JobsOBS)
            {
                item.SetAllToFalse();
            }
        }

        private void PrepareSubpathsForJobOutputs()
        {
            foreach (AmqJob item in JobsOBS)
            {
                item.SetAllToFalse();
            }
        }

        private StackPanel GetTopSPParent(FrameworkElement sp)
        {
            if (sp.Parent is DockPanel) return GetTopSPParent(sp.Parent as FrameworkElement); // for the duplicate btn
            if (sp.Parent == null) return sp as StackPanel;
            return GetTopSPParent(sp.Parent as StackPanel);
        }

        // The ID set inside the AmqJob (could not be the same as the current index!)
        private int MyID(FrameworkElement sender) => (int)GetTopSPParent(sender.Parent as FrameworkElement).Children.OfType<Label>().First().Content;

        // The index of the JobsOBS array
        private int MyIdxById(int id) => JobsOBS.IndexOf(JobsOBS.First(x => x.Id == id));


        private void Slider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            //int val = Convert.ToInt32(e.NewValue);
            double val = Convert.ToDouble(e.NewValue);
            Slider curSlid = sender as Slider;
            var tbx1 = (curSlid.Parent as StackPanel).Children.OfType<TextBlock>().First();
            var txt = $"{val}dB";
            if (val >= 0) txt = "+" + txt;
            tbx1.Text = txt;
        }

        private void Window_DragEnter(object sender, DragEventArgs e)
        {
            e.Effects = DragDropEffects.Copy;
        }

        private void ValidateCRF(object sender, TextChangedEventArgs e)
        {
            var tbx = (sender as TextBox);
            if (tbx.Text.Length > 2)
            {
                MessageBox.Show(Application.Current.MainWindow, "Crf may not be more than a 2 digit number (also try to keep it between 4-63 for VPX if you want the ffmpeg commands to work", "Warning", MessageBoxButton.OK, MessageBoxImage.Warning);
                tbx.Text = tbx.Text.Substring(0, 2);
                e.Handled = true;
            }
        }

        private void Window_Drop(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                string[] files = new string[] { "" };
                try
                {
                    files = (string[])e.Data.GetData(DataFormats.FileDrop);
                }
                catch
                {
                    MessageBox.Show(Application.Current.MainWindow, "Something went wrong at drag and drop. Maybe try loading the file with File > Open instead.", "Error!", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                if (state.CurrentState == States.Home)
                {
                    //var res = MessageBox.Show(Application.Current.MainWindow, "Dragging in a file while on the home screen will send you to GET CLIPS mode.\n\n" +
                    //    "Do you wish to continue?", "Drag event", MessageBoxButton.YesNo, MessageBoxImage.Question);
                    //if (res == MessageBoxResult.No) return;
                    enterGetClipsMode(files);
                    return;
                }
                if (state.CurrentState == States.Volume)
                {
                    var toCheck = new List<MultiInputWindow.VolumeCheckerFromRTB>();
                    foreach (var r in files)
                        toCheck.Add(new MultiInputWindow.VolumeCheckerFromRTB() { CatboxUrl = r });
                    toCheck = toCheck.GroupBy(o => new { o.CatboxUrl, o.SaveFileName }).Select(o => o.FirstOrDefault()).ToList();
                    CheckTheseMV?.Invoke(toCheck);
                    return;
                }
                allFiles = files;
                if (isProcessing && isOnConsole) ToggleToMpv(); // the console is in the player's place while rendering
                Player.LoadFile(files[0]);
                SetStatusBarText(files[0], SB.left);
                SetStatusBarText($"1/{allFiles.Length}", SB.right);
                Player.PlayIfPaused();
            }
            if (e.Data.GetDataPresent(DataFormats.Text))
            {

                var recv = e.Data.GetData(DataFormats.Text) as string;
                recv = checkIfActuallyUrl(recv);
                if (recv != "")
                {
                    if (isProcessing && isOnConsole) ToggleToMpv();
                    Player.LoadFile(recv);
                    SetStatusBarText(recv, SB.left);
                    SetStatusBarText($"1/1", SB.right);
                    Player.PlayIfPaused();
                }
                else
                {
                    MessageBox.Show(Application.Current.MainWindow, "The player will not be able to play this url. Are you sure that you are not missing http or https at the start?", "Invalid url dropped?", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
        }
        private void TBX_MouseDown(object sender, MouseButtonEventArgs e)
        {
            var tbx = (sender as TextBox);
            if (tbx.Name == "Volume_TBX_Intro")
            {
                if (tbx.Text == "Media web url") tbx.Text = "";
            }
        }
        #endregion

        #region Not needed rn
        //private void Go_Back_Click(object sender, RoutedEventArgs e)
        //{
        //    if ((sender as Button).Name == "_Edi_Go_Back")
        //    {
        //        var conf = MessageBox.Show(Application.Current.MainWindow, "Going back will discard any changes\nAre you sure you want to to back?", "Go back and discard changes", MessageBoxButton.YesNo, MessageBoxImage.Question);
        //        if (conf == MessageBoxResult.No) return;
        //        ResetEditingMode(false);
        //        ImageE = null;
        //    }
        //    var tmp = state.CurrentState;
        //    state.CurrentState = previousState.CurrentState;
        //    ChangeView();
        //    previousState.CurrentState = tmp;
        //}        
        #endregion

        #region EnterModes        
        private bool enterVolumeMode()
        {
            previousState.CurrentState = state.CurrentState;
            state.CurrentState = States.Volume;
            ChangeView();
            return true;
        }

        // I guess this is a shortcut for now
        public void LoadVideoIntoPlayer(string path) => enterGetClipsMode(new string[] { path }, ActuallyDontChangeView: true);

        private bool enterGetClipsMode(string[] file_paths = null, bool ActuallyDontChangeView = false)
        {
            if (MPV_Clips.Visibility != Visibility.Visible)
                ToggleToMpv();
            string path;
            if (file_paths == null)
            {
                path = getMediaPathFromOfd();
                if (path == "</:?NoFileSelected*|>")
                {
                    return false;
                }
            }
            else
            {
                path = file_paths[0];
            }

            Player.LoadFile(path);
            SetStatusBarText(path, SB.left);
            allFiles = file_paths ?? new string[] { path };
            SetStatusBarText($"1/{allFiles.Length}", SB.right);
            EndTime = Player.endTimestamp.StrVal;
            Player.PlayPause();

            if (!ActuallyDontChangeView && !isProcessing) // the mode can't change while jobs are rendering, but the video can play
            {
                previousState.CurrentState = state.CurrentState;
                state.CurrentState = States.Clips;
                ChangeView(previousState.CurrentState == States.Home);
            }
            return true;
        }

        private void MpvPlayer_MediaError(object sender, string stackTrace)
        {
            MessageBox.Show(Application.Current.MainWindow, stackTrace, "Media error!", MessageBoxButton.OK, MessageBoxImage.Error);
        }

        private void MpvPlayer_PlayerLoaded(object sender, string type, object extra_payload = null)
        {
            StartTime = "00:00:00.000";
            EndTime = Player.endTimestamp.StrVal;
            if (time_len_txt_existed == "")
            {
                // this is here because it also works for "media loaded"
                PROCESS_TIME_T.Text = "TimeLen(-t)";
            }
            else
            {
                PROCESS_TIME_T.Text = time_len_txt_existed;
                time_len_txt_existed = "";
            }
            playerLoaded = true;
            // it starts playing once it's loaded, but someone can be back at the render tabs by then
            if (isProcessing && isOnConsole) Player.PauseIfPlaying();
        }

        private void MpvPlayer_GetJumpTime(object sender, string jumpType, string timeStr)
        {
            if (jumpType == "Start") GET_CLIPS_START.Text = timeStr;
            if (state.CurrentState == States.Clips)
            {
                if (jumpType == "End") GET_CLIPS_END.Text = timeStr;
            }
        }

        public static event MultiInputWindow.CheckTheseDelegate CheckTheseMV;
        private void MpvDisplay_GetDataFromMpvDisplay(object sender, string event_type, object extra_payload)
        {
            if (event_type == "MouseDownR") Player.PlayPause();
            if (event_type == "MouseWheelDown") Player.ChangeVolume(-5);
            if (event_type == "MouseWheelUp") Player.ChangeVolume(5);

            if (event_type == "DropFile")
            {
                if (extra_payload == null)
                {
                    MessageBox.Show(Application.Current.MainWindow, "Something went wrong at drag and drop. Maybe try loading the file with File > Open instead.", "Error!", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                var recv = extra_payload as string[];
                allFiles = recv;
                if (state.CurrentState == States.Volume)
                {
                    var toCheck = new List<MultiInputWindow.VolumeCheckerFromRTB>();
                    foreach (var r in recv)
                        toCheck.Add(new MultiInputWindow.VolumeCheckerFromRTB() { CatboxUrl = r });
                    toCheck = toCheck.GroupBy(o => new { o.CatboxUrl, o.SaveFileName }).Select(o => o.FirstOrDefault()).ToList();
                    CheckTheseMV?.Invoke(toCheck);
                    return;
                }
                Player.LoadFile(recv[0]);
                SetStatusBarText(recv[0], SB.left);
                SetStatusBarText($"1/{allFiles.Length}", SB.right);
                Player.PlayIfPaused();
            }
            if (event_type == "DropText")
            {
                if (extra_payload == null)
                {
                    MessageBox.Show(Application.Current.MainWindow, "Something went wrong at drag and drop. Maybe try loading the file with File > Open instead.", "Error!", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                var recv = extra_payload as string;
                recv = checkIfActuallyUrl(recv);
                if (recv != "")
                {
                    if (state.CurrentState == States.Volume)
                    {
                        var toCheck = new List<MultiInputWindow.VolumeCheckerFromRTB>();
                        toCheck.Add(new MultiInputWindow.VolumeCheckerFromRTB() { CatboxUrl = recv });
                        CheckTheseMV?.Invoke(toCheck);
                        return;
                    }
                    Player.LoadFile(recv);
                    SetStatusBarText(recv, SB.left);
                    SetStatusBarText($"1/1", SB.right);
                    Player.PlayIfPaused();
                }
                else
                {
                    MessageBox.Show(Application.Current.MainWindow, "The player will not be able to play this url. Are you sure that you are not missing http(s) at the start?", "Invalid url dropped?", MessageBoxButton.OK, MessageBoxImage.Warning);
                }

            }
            if (event_type == "DoubleClick") TogglePlayerFullscreen();
        }

        private bool enterProcessMode()
        {

            previousState.CurrentState = state.CurrentState;
            state.CurrentState = States.Process;
            ChangeView();
            return true;
        }
        #endregion

        #region Keybindings
        public void setupKeybinds()
        {
            var kbs = config.conf.Keybindings;

            SetKeybinds.Add(getKeybindPair(kbs.OrganizingModeDynamic));
            SetKeybinds.Add(getKeybindPair(kbs.OrganizingMode));
            SetKeybinds.Add(getKeybindPair(kbs.EditMode));
            SetKeybinds.Add(getKeybindPair(kbs.AdvancedMode));
            SetKeybinds.Add(getKeybindPair(kbs.HomeMode));
            SetKeybinds.Add(getKeybindPair(kbs.GlobalKeybinds));
        }

        private Dictionary<string, Tuple<Key, string>> getKeybindPair(HotkeyProps[] props)
        {
            var ret = new Dictionary<string, Tuple<Key, string>>();
            if (props == null) return ret;
            foreach (var prop in props)
            {
                Key key;
                if (!Enum.TryParse(prop.Key, out key))
                {
                    Console.WriteLine($"Could not parse: {prop.ActionName} | {prop.Key} | {prop.Mods}");
                }
                List<ModifierKeys> mods = new List<ModifierKeys>();
                ret.Add(prop.ActionName, new Tuple<Key, string>(key, prop.Mods));
            }
            return ret;
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            // in case you were to to anything before KeyDown
        }

        private void Window_KeyDown(object sender, KeyEventArgs e)
        {
            //// No keybind capturing in advanced mode because of typing
            //if (state.CurrentState == States.Process) return;

            // ST: Home-0, Organize-1, Edit-2, Advanced-3
            // KB: Dynamic-0, Organizing-1, Edit-2, Adv-3, Home-4, Global-5
            var priority = new List<int>() { 5, (int)state.CurrentState };
            if (priority.Contains(0)) priority = new List<int>() { 5, 4 };
            if (priority.Contains(1)) priority = new List<int>() { 5, 1, 0 };
            foreach (int p in priority)
            {
                foreach (var kb in SetKeybinds[p])
                {
                    bool re = Keyboard.IsKeyDown(Key.E);
                    var m = kb.Value.Item2; // 011 for control alt for example
                    bool modsBool = (!(Keyboard.IsKeyDown(Key.LeftShift) ^ m[0] == '1') &&
                        !(Keyboard.IsKeyDown(Key.LeftCtrl) ^ m[1] == '1') &&
                        !(Keyboard.IsKeyDown(Key.LeftAlt) ^ m[2] == '1'));
                    bool anyMod = ((Keyboard.IsKeyDown(Key.LeftShift) || (Keyboard.IsKeyDown(Key.LeftAlt) || (Keyboard.IsKeyDown(Key.LeftCtrl)))));
                    if (m == "000" && anyMod) continue;
                    if (Keyboard.IsKeyDown(kb.Value.Item1) && (m == "000" || modsBool))
                    {
                        // if(kb.Key == "Something") { e.Handled = true; SOMETHING; return; }
                        if (p == 0)
                        {
                            if (HandleDynamicKB(kb.Key))
                            {
                                e.Handled = true;
                                return;
                            }
                        }
                        if (kb.Key == "Keybind settings") { e.Handled = true; _Keybindings_MI.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); return; }
                        if (kb.Key == "Toggle text box focus clear") { e.Handled = true; _Dont_clear_textboxes.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); return; }
                        if (kb.Key == "Toggle fullscreen") { e.Handled = true; GoFullScreen(); return; }
                        //if (kb.Key == "Go Home") { e.Handled = true; _GoHome_Menu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); return; }
                        if (Player != null && state.CurrentState != States.Home)
                        {
                            if (kb.Key == "Set left timestamp marker") { e.Handled = true; GET_CLIPS_START.Text = Player.GetPosition(); return; }
                            if (kb.Key == "Set right timestamp marker") { e.Handled = true; GET_CLIPS_END.Text = Player.GetPosition(); ; return; }
                            if (kb.Key == "Pause or play") { e.Handled = true; Player.PlayPause(); return; }
                            if (kb.Key == "Play next file") { e.Handled = true; StartPlayingFromPlaylist(SB.right); return; }
                            if (kb.Key == "Play previous file") { e.Handled = true; StartPlayingFromPlaylist(SB.left); return; }

                            if (kb.Key == "Go back one frame") { e.Handled = true; Player.PauseIfPlaying(); Player._player.PreviousFrame(); return; }
                            if (kb.Key == "Go forward one frame") { e.Handled = true; Player.PauseIfPlaying(); Player._player.NextFrame(); return; }
                            if (kb.Key == "Go back one second") { e.Handled = true; Player.MoveBySeconds(-1); return; }
                            if (kb.Key == "Go forward one second") { e.Handled = true; Player.MoveBySeconds(1); return; }
                            if (kb.Key == "Go back five seconds") { e.Handled = true; Player.MoveBySeconds(-5); return; }
                            if (kb.Key == "Go forward five seconds") { e.Handled = true; Player.MoveBySeconds(5); return; }
                        }
                    }
                }
            }
        }

        private bool HandleDynamicKB(string action)
        {
            return false; // not supported right now

            //if (_Org_Grid_GRIDVIEW.Visibility == Visibility.Visible) return false;
            //var newLoc = action.Substring(8);
            //newLoc = $"{newLoc}\\{PicHandler.CurrentImage.imageSrc.Split('\\').Last()}";
            //if (PicHandler.CurrentImage.imageSrc == newLoc) return false;
            //PicHandler.cleanFstreams();
            //File.Move(PicHandler.CurrentImage.imageSrc, newLoc);
            //PicHandler.CurrentImage.imageSrc = newLoc;
            //SetStatusBarText(newLoc);
            //return true;
        }

        #endregion

        #region Task Debouncer
        private Task _debounceTask = Task.CompletedTask;
        private volatile Action _debounceAction;
        private async void DebounceAction(Action act, int delay = 500)
        {
            _debounceAction = act;
            await _debounceTask;

            await Task.Delay(50);
            if (_debounceAction == act)
            {
                _debounceTask = Task.Delay(delay);
                act();
            }
        }
        #endregion

        #region General Functions

        public static string GetRandomString(int len)
        {
            const string chars = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
            return new string(Enumerable.Repeat(chars, len)
              .Select(s => s[random.Next(s.Length)]).ToArray());
        }

        /// <summary>
        /// This will check all completed and uncompleted jobs.
        /// </summary>
        private void ReCheckJobs()
        {
            foreach (var j in JobsOBS)
                j.ReCheck();
            UpdateJobsJsonFile();
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="path"></param>
        /// <returns>isValid, thisDoesnExistPathString, theActualOneCuzItCanBeMultipleFormats</returns>
        public Tuple<bool, string, string> isValidAudioPath(string path)
        {
            bool isOk = true;
            var pathMaybe = $"{config.conf.Folders.FromVegasFlacPath}\\{path}";

            string[] possibleAudioPaths = new string[]
            {
                        $"{pathMaybe}.flac",
                        $"{pathMaybe}.mp3"
            };
            var audioPath = possibleAudioPaths.FirstOrDefault(File.Exists);
            if (audioPath == null)
            {
                isOk = false;
            }
            return new Tuple<bool, string, string>(isOk, pathMaybe, audioPath);
        }

        private void UpdateJobsJsonFile()
        {
            RefreshCategories(); // every change to a job ends up here
            var jsonString = JsonConvert.SerializeObject(JobsOBS);
            File.WriteAllText("jobs.json", jsonString);
        }

        private void BackupJobsJsonFile(string t)
        {
            if (!Directory.Exists(config.conf.Folders.DefaultOutPath))
            {
                MessageBox.Show(Application.Current.MainWindow, $"{config.conf.Folders.DefaultOutPath}\n\nDefault out directory doesn't eixst anymore? Please fix that.");
                return;
            }
            var bkupDir = $"{config.conf.Folders.DefaultOutPath}\\backupData";
            if (!Directory.Exists(bkupDir))
                new DirectoryInfo(config.conf.Folders.DefaultOutPath).CreateSubdirectory("backupData");
            var path = $"{bkupDir}\\{t}_jobsBackup.json";
            // TODO: Import button for these auto backups
            var jsonString = JsonConvert.SerializeObject(JobsOBS);
            File.WriteAllText(path, jsonString);
        }

        private void LogWhichTimestampWhatWasDone(string t, string toAdd)
        {
            if (!Directory.Exists(config.conf.Folders.DefaultOutPath))
            {
                MessageBox.Show(Application.Current.MainWindow, $"{config.conf.Folders.DefaultOutPath}\n\nDefault out directory doesn't eixst anymore? Please fix that.");
                return;
            }
            var bkupDir = $"{config.conf.Folders.DefaultOutPath}\\backupData";
            if (!Directory.Exists(bkupDir))
                new DirectoryInfo(config.conf.Folders.DefaultOutPath).CreateSubdirectory("backupData");
            var path = $"{bkupDir}\\_timestampJobsDetailsMap.txt";
            File.AppendAllText(path, $"\n\n------{t}------\n{toAdd}");
        }

        public static string checkIfActuallyUrl(string maybeUrl)
        {
            Uri uriResult;
            bool result = Uri.TryCreate(maybeUrl, UriKind.Absolute, out uriResult)
                && (uriResult.Scheme == Uri.UriSchemeHttp || uriResult.Scheme == Uri.UriSchemeHttps);
            if (uriResult == null) return "";
            return uriResult.AbsoluteUri;
        }

        public static string getTitleFromAnimePath(string path)
        {
            var lastPart = path.Split('\\').LastOrDefault().Split('/').LastOrDefault();
            string pattern = @"(?:^\[.*?\]\s?|^)(?<Title>.*?)\.([^.]*)$";
            var m = Regex.Match(lastPart, pattern).Groups["Title"].Value;
            return m;
        }
        private void StartPlayingFromPlaylist(SB previousOrNext)
        {
            if (allFiles == null) return; // nothing loaded yet
            var files = allFiles.ToList();
            var curIdx = files.IndexOf(Player.PlayingFilePath);
            if (curIdx == -1) return; // playing something that isn't from the dropped files (e.g. a url), so there's no next/previous
            int newIdx = curIdx + (previousOrNext == SB.right ? 1 : -1);
            if (newIdx < 0) return;
            if (newIdx > (files.Count - 1)) return;
            Player.LoadFile(files[newIdx]);
            SetStatusBarText(files[newIdx], SB.left);
            SetStatusBarText($"{newIdx + 1}/{allFiles.Length}", SB.right);
            Player.PlayIfPaused();
        }

        public enum SB { left, right }
        public void SetStatusBarText(string text, SB left_right = SB.left)
        {
            if (left_right == SB.left) _StatusBar_Left.Text = text;
            if (left_right == SB.right) _StatusBar_Right.Text = text;
        }

        public delegate void SetSB_Delegate(string text, SB l_r);
        public void SetStatus_Dispatch(string text, SB l_r, SetSB_Delegate f) => Dispatcher.Invoke(() => f(text, l_r));

        private void TogglePlayerFullscreen()// broken af rn...
        {
            if (ResizeMode != ResizeMode.NoResize)
            {
                // lets back these up while not in fullscreen
                DisplayWidthBackup = Display.Width;
                DisplayHeightBackup = Display.Height;
            }
            GoFullScreen(); // todo: this isn't fail proof if the user messes around with F11!!!
            if (ResizeMode == ResizeMode.NoResize)
            {
                // we have entered fullscreen
                Display.Width = Width;
                Display.Height = Height;
            }
            else
            {
                Display.Width = DisplayWidthBackup;
                Display.Height = DisplayHeightBackup;
            }
        }

        private void GoFullScreen()
        {
            if (WindowState == WindowState.Maximized && ResizeMode == ResizeMode.NoResize)
            {
                // from fullscreen
                ResizeMode = ResizeMode.CanResize;
                WindowStyle = WindowStyle.SingleBorderWindow;
                WindowState = WindowState.Normal;
            }
            else if (WindowState != WindowState.Maximized && ResizeMode != ResizeMode.NoResize)
            {
                // to fullscreen
                ResizeMode = ResizeMode.NoResize;
                WindowStyle = WindowStyle.None;
                WindowState = WindowState.Maximized;
            }
            else if (WindowState == WindowState.Maximized && ResizeMode != ResizeMode.NoResize)
            {
                // to fullscreen2
                WindowState = WindowState.Normal;
                ResizeMode = ResizeMode.NoResize;
                WindowStyle = WindowStyle.None;
                WindowState = WindowState.Maximized;
            }
        }
        #endregion   

        #region Process stuff

        /// <summary>
        /// Use Task.Run for async mode
        /// </summary>
        public static string RunCommandAndGetOutput(string exec_name, string args)
        {
            // Every call gets its own buffer: these run in parallel (several volume checks, auto volume on two jobs...)
            // and a shared one got reset/mixed between them, giving "??" or another clip's numbers.
            var processRetStr = new StringBuilder();
            //* Create your Process
            var process = new Process();
            process.EnableRaisingEvents = true;
            process.StartInfo.FileName = config.conf.Execs.First(x => x.Name == exec_name).Path; ;
            process.StartInfo.Arguments = args;
            process.StartInfo.UseShellExecute = false;
            process.StartInfo.CreateNoWindow = true;
            process.StartInfo.RedirectStandardOutput = true;
            process.StartInfo.RedirectStandardError = true;
            //* Set ONLY ONE handler here.
            process.ErrorDataReceived += (s, outLine) =>
            {
                if (outLine.Data == null) return;
                lock (processRetStr) processRetStr.Append(outLine.Data).Append('\n');
            };
            //* Start process
            process.Start();
            lock (processListLock) processList.Add(process);
            //* Read one element asynchronously
            process.BeginErrorReadLine();
            //* Read the other one synchronously
            string output = process.StandardOutput.ReadToEnd(); // this doesn't really get anything
            Console.WriteLine(output); //ig.. in case it would give anything
            process.WaitForExit(); // without a timeout this also waits until all of stderr went through the handler
            //processList.Find(x => x.Id == process.Id)?.Dispose();
            try
            {
                lock (processListLock) processList.RemoveAll(x => x.HasExited);
            }
            catch { }
            lock (processRetStr) return processRetStr.ToString();
        }

        #endregion

        #region Jobs Related
        public void ToggleToConsole()
        {
            Player?.PauseIfPlaying();
            MPV_Clips.Visibility = Visibility.Collapsed;
            _CONSOLE_GRID.Visibility = Visibility.Visible;
            isOnConsole = true;
        }

        public void ToggleToMpv()
        {
            outputBox.Document.Blocks.Clear();
            MPV_Clips.Visibility = Visibility.Visible;
            _CONSOLE_GRID.Visibility = Visibility.Collapsed;
            isOnConsole = false;
            RenderTabs.SelectedItem = null; // while rendering the tabs stay above the player, none of them is showing now
        }

        public void SwitchToConsole()
        {
            //Navigation
            foreach (var item in _Mode_Menu.Items.OfType<MenuItem>()) item.IsEnabled = false;

            //Player
            Player?.PauseIfPlaying();
            // Player.Stop(); No need to remove the video actually

            //Grids
            MPV_Clips.Visibility = Visibility.Collapsed;
            _CONSOLE_GRID.Visibility = Visibility.Visible;
            RenderTabs.Visibility = Visibility.Visible;
            RenderOutputs.Visibility = Visibility.Visible;
            outputBox.Visibility = Visibility.Collapsed;
            isOnConsole = true;

            //Bottom left options
            BL_JobsRelated_.Visibility = Visibility.Collapsed;

            //Buttons
            STOP_JOBS.Visibility = Visibility.Visible;
            CLIPS_START_JOBS.Visibility = Visibility.Collapsed;
            CLEAR_ALL_JOBS.Visibility = Visibility.Collapsed;
            UPLOAD_ALL_JOBS.Visibility = Visibility.Collapsed;

            PROG_BAR_JOBS_GRID.Visibility = Visibility.Visible;
        }

        public void SwitchToMpv()
        {
            outputBox.Document.Blocks.Clear();
            //Navigation
            foreach (var item in _Mode_Menu.Items.OfType<MenuItem>()) item.IsEnabled = true;

            //Player (nothing to do here in this case)

            //Grids
            MPV_Clips.Visibility = Visibility.Visible;
            _CONSOLE_GRID.Visibility = Visibility.Collapsed;
            RenderTabs.Visibility = Visibility.Collapsed;
            RenderOutputs.Visibility = Visibility.Collapsed;
            outputBox.Visibility = Visibility.Visible;
            renderLanes.Clear();
            RenderOutputs.Children.Clear();
            isOnConsole = false;

            //Hide this one
            BL_JobsRelated_.Visibility = Visibility.Visible;

            //Buttons
            STOP_JOBS.Visibility = Visibility.Collapsed;
            CLIPS_START_JOBS.Visibility = Visibility.Visible;
            CLEAR_ALL_JOBS.Visibility = Visibility.Visible;
            UPLOAD_ALL_JOBS.Visibility = state.CurrentState == States.Volume ? Visibility.Collapsed : Visibility.Visible;

            PROG_BAR_JOBS_GRID.Visibility = Visibility.Collapsed;
        }

        private async void MPV_ADD_JOB_GET_CLIPS_Click(object sender, RoutedEventArgs e)
        {
            var theTime = PROCESS_TIME_T.Text;
            var category = categories.Selected; // the one that's selected now, measuring the volume below takes a moment
            try
            {
                MPV_ADD_JOB_GET_CLIPS.IsEnabled = false;
                MPV_ADD_JOB_GET_CLIPS.Content = "Adding...";
                MPV_ADD_JOB_GET_CLIPS.Opacity = 0.5;

                if (GetClipsOutFileTbx == "outFileNameHere")
                {
                    MessageBox.Show(Application.Current.MainWindow, "You are not allowed to use 'outFileNameHere' as the out file", "Invalid outfile name", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                string audioReplacement = "";
                if (state.CurrentState == States.Process)
                {

                    if (theTime == "TimeLen(-t)")
                    {
                        var ret = MessageBox.Show(Application.Current.MainWindow, "Do you wish to just use the entire audio length, meaning that you are replacing audio on an already rendered webm?", "You forgot to set the TimeLen(-t)", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
                        if (ret == MessageBoxResult.Yes)
                        {
                            theTime = "59:59.5959";
                        }
                        else
                        {
                            return;
                        }
                        //MessageBox.Show(Application.Current.MainWindow, "You forgot to set the TimeLen(-t)", "Missing input", MessageBoxButton.OK, MessageBoxImage.Warning);
                        //return;
                    }

                    TimeSpan ts;
                    var tt = theTime.TrimStart('0').TrimStart(':');
                    if (tt.Count(c => c == ':') == 1) tt = $"0:{tt}";
                    else if (tt.Count(c => c == ':') == 0) tt = $"0:0:{tt}";

                    if (!TimeSpan.TryParse(tt, out ts))
                    {
                        MessageBox.Show(Application.Current.MainWindow, "Invalid time in the second textbox (-t)", "TimeSpan TryParse error", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                    Player.startTimestamp.UpdateTime(GET_CLIPS_START.Text);
                    Player.endTimestamp.Time = TimeSpan.FromMilliseconds(Player.startTimestamp.Time.TotalMilliseconds + ts.TotalMilliseconds);


                    if (Player.endTimestamp.Time.TotalMilliseconds > Player._player.Duration.TotalMilliseconds && Player._player.Duration != TimeSpan.FromSeconds(0) && I_Know_the_hint.Text != "Path is valid.")
                    {
                        Player.endTimestamp.Time = Player._player.Duration;
                        MessageBox.Show(Application.Current.MainWindow, "This duration plus the start time goes over the media duration.", "Invalid -t", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }

                    var pathMaybe = $"{config.conf.Folders.FromVegasFlacPath}\\{GetClipsOutFileTbx}";

                    string[] possibleAudioPaths = new string[]
                    {
                        $"{pathMaybe}.flac",
                        $"{pathMaybe}.mp3"
                    };
                    var audioPath = possibleAudioPaths.FirstOrDefault(File.Exists);
                    if (audioPath != null)
                    {
                        audioReplacement = audioPath;
                    }
                    else
                    {
                        MessageBox.Show(Application.Current.MainWindow, $"The file {pathMaybe}.[flac|mp3] does not exist. Did you setup your audio file locations? (See the Edit context menu)", "Invalid outfile audio path", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                }

                if (state.CurrentState == States.Clips && Player.endTimestamp.Time.TotalMilliseconds > Player._player.Duration.TotalMilliseconds)
                {
                    MessageBox.Show(Application.Current.MainWindow, $"End timestamp is greater than the player length!!\n\nPlayer len time: {Player._player.Duration.ToString()}\nEnd time: {Player.endTimestamp.StrVal}", "Can not add job.", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                if (Player.endTimestamp.Time.TotalMilliseconds <= Player.startTimestamp.Time.TotalMilliseconds)
                {
                    MessageBox.Show(Application.Current.MainWindow, $"End time is not greater than start time!\n\nStart time: {Player.startTimestamp.StrVal}\nEnd time: {Player.endTimestamp.StrVal}", "Can not add job.", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                if (Player.startTimestamp.Time.TotalSeconds < 0 || Player.endTimestamp.Time.TotalSeconds < 0)
                {
                    MessageBox.Show(Application.Current.MainWindow, $"The times can not be negative!\n\nStart time: {Player.startTimestamp.StrVal}\nEnd time: {Player.endTimestamp.StrVal}", "Can not add job.", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                long aid = 0;
                long sid = 0;
                try
                {
                    if (Player.aid.Count > 0)
                        aid = Player._player.API.GetPropertyLong("aid") - 1; // first track will be 1 for reason in this api, so we -1
                    //if (Player.sid.Count > 0)
                    //    sid = Player._player.API.GetPropertyLong("sid"); // subs index seems to working normally
                    // actually, we don't care about subs
                }
                catch (Exception ex)
                {
                    if (Player._player.Duration == TimeSpan.FromSeconds(0))
                    {
                        // Maybe the media isn't loaded

                    }
                    else
                    {
                        // Something else weird happened
                        throw ex;
                    }
                }


                string inPath = Player.PlayingFilePath;

                if (state.CurrentState == States.Process && I_Know_the_hint.Text == "Path is valid.")
                {
                    inPath = I_Know_the_process_input_file_name.Text;
                }

                if (inPath == "")
                {
                    MessageBox.Show(Application.Current.MainWindow, "Please load a video or input the path if you're in process mode", "No media source", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }


                var tmpOut = $"{tmpPath}\\__TMP_ONLY_FOR_QUICK_VOLUME_CHECK.mp4";
                string _ = await Task.Run(() => RunCommandAndGetOutput("ffmpeg", temp_mp4_ss_to(ss: Player.startTimestamp.StrVal, to: Player.endTimestamp.StrVal, _in: inPath, aid: aid.ToString(), _out: tmpOut)));

                var volData = await get_bitrate_and_volume_data_video(tmpOut);
                File.Delete(tmpOut);
                var titleShorter = getTitleFromAnimePath(inPath);
                if (titleShorter.Length > 35) { titleShorter = $"{titleShorter.Substring(0, 32)}..."; }

                var outFname = string.IsNullOrEmpty(GetClipsOutFileTbx) ? "outFileNameHere" : GetClipsOutFileTbx;
                // Test if this outFaleNameHere tbx text is valid
                var isInvalid = PathHelper.PossiblyInvalid($"{config.conf.Folders.DefaultOutPath}\\{outFname}.webm");
                if (isInvalid != "")
                {
                    MessageBox.Show(Application.Current.MainWindow, isInvalid + "\n\n" + outFname, "Invalid out file path", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                if (GetClipsOutFileTbx.Contains('_'))
                {
                    MessageBox.Show(Application.Current.MainWindow, GetClipsOutFileTbx + "\n\n" + "Can not use the character \"_\" (underscore) in the out file name.", "Illegal character", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                var job = new AmqJob(NewJobId())
                {
                    OutFileName = outFname,
                    ShowTitleFullPath = inPath,
                    FromState = state.CurrentState,
                    Bitrates = $"[{volData.Item1} | No 720p | No 480p ] kb/s",
                    UsedAudioId_Warning1Based = aid + 1, //do -1 if you will use these in ffmpeg commands (the +1 is for the api!!)
                    UsedSubsId_Warning0Based = sid,
                    ShowTitle = titleShorter
                };

                if (state.CurrentState == States.Clips)
                {
                    job.ShowTitle = $"[C] {job.ShowTitle}";
                    job.ShowTitleToolTip = inPath;
                    job.__GetVolumeBTN = true; // added this here too ig
                    job.maxVolume_meanVolume = $"({volData.Item2} | {volData.Item3}) dB";
                    job.Timestamps = new JobTimeStamps(Player.startTimestamp.StrVal, Player.endTimestamp.StrVal, "");
                }

                if (state.CurrentState == States.Process)
                {
                    var volDataAudio = await get_volume_data_audio(audioReplacement);
                    job.Timestamps = new JobTimeStamps(Player.startTimestamp.StrVal, Player.endTimestamp.StrVal, theTime);
                    job.ShowTitle = $"[P] {job.ShowTitle}";
                    job.AudioReplacementPath = audioReplacement;
                    job.ShowTitleToolTip = $"VIDEO: {inPath}  +   AUDIO: {audioReplacement}";
                    job.maxVolume_meanVolume = $"[{volDataAudio.Item1} | {volDataAudio.Item2}] dB";
                    job.__GetVolumeBTN = true;
                    job.__VolumeEditSlider = false; // useless in process mode, edit the volume in vegas!
                }
                var t_ = TimeSpan.FromMilliseconds(Player.endTimestamp.Time.TotalMilliseconds - Player.startTimestamp.Time.TotalMilliseconds).ToString();
                var t = t_.TrimEnd('0');
                if (!t_.Contains(".")) t = t_;
                job.ShowTitleToolTip += $"  SS: {Player.startTimestamp.StrVal}  TO: {Player.endTimestamp.StrVal}  T: {t}";

                if (category == null || !categories.All.Contains(category)) // there's none, or it got deleted meanwhile
                    category = categories.Selected ?? AddCategory(JobCategories.DefaultName);
                AddJobTo(category, job);
                ShowJob(job);

                //Backup jobs
                UpdateJobsJsonFile();
            }
            catch (Exception ex)
            {
                MessageBox.Show(Application.Current.MainWindow, $"Something went wrong when adding a job!\n\n{ex.Message}\n\n{ex.InnerException}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                Console.WriteLine(ex.Message);
                Console.WriteLine(ex.InnerException);
            }
            finally
            {
                MPV_ADD_JOB_GET_CLIPS.IsEnabled = true;
                MPV_ADD_JOB_GET_CLIPS.Content = "Add job";
                MPV_ADD_JOB_GET_CLIPS.Opacity = 1;
            }
        }

        #endregion

        #region Categories of the jobs list
        // JobsOBS is one flat list, always sorted the way it's shown: category after category. The ListBox shows jobRows: the header
        // of each category (a JobCategory), and below it its jobs if it's expanded. A grouped CollectionView could do that too, but
        // like this the list stays virtualized and ScrollIntoView, containers of jobs etc. work like in any other list.
        readonly ObservableCollection<object> jobRows = new ObservableCollection<object>();
        JobCategories categories;

        private void SetupCategories()
        {
            // Scripts add jobs to jobs.json too. With the same Id twice, a button would find the wrong job
            foreach (var j in JobsOBS.GroupBy(x => x.Id).SelectMany(x => x.Skip(1)).ToList()) j.Id = NewJobId();

            categories = new JobCategories(JobsOBS);
            JobsOBS = new ObservableCollection<AmqJob>(categories.InOrder(JobsOBS));
            JobsOBS.CollectionChanged += (s, e) => RefreshJobRows();
            RefreshJobRows();
            JobsLV.ItemsSource = jobRows;
            categories.Save();
        }

        private int NewJobId()
        {
            int id = JobsOBS.Count;
            while (JobsOBS.Any(x => x.Id == id)) ++id;
            return id;
        }

        private IEnumerable<AmqJob> JobsIn(JobCategory c) => JobsOBS.Where(x => x.Category == c.Name);

        private static string JobCount(int count) => $"{count} job{(count == 1 ? "" : "s")}";

        /// <summary>Makes jobRows fit the jobs and categories, only touching the rows that change. JobsOBS calls it by itself</summary>
        private void RefreshJobRows()
        {
            var rows = categories.All.SelectMany(c => new object[] { c }.Concat(c.Expanded ? JobsIn(c) : Enumerable.Empty<AmqJob>())).ToList();
            var staying = new HashSet<object>(rows);
            for (int i = jobRows.Count - 1; i >= 0; i--)
                if (!staying.Contains(jobRows[i])) jobRows.RemoveAt(i);
            for (int i = 0; i < rows.Count; i++)
            {
                if (i < jobRows.Count && jobRows[i] == rows[i]) continue;
                int old = jobRows.IndexOf(rows[i]);
                if (old >= 0) jobRows.Move(old, i);
                else jobRows.Insert(i, rows[i]);
            }
            RefreshCategories();
        }

        /// <summary>What the headers show ("4 jobs", "Start 2"), which of them can be deleted, how many jobs Start jobs has to do and where Add job puts new ones</summary>
        private void RefreshCategories()
        {
            var rendering = new HashSet<AmqJob>(renderLanes.Where(x => x.Busy).Select(x => x.Job));
            foreach (var c in categories.All)
            {
                var jobs = JobsIn(c).ToList();
                int now = jobs.Count(rendering.Contains), waiting = jobs.Count(x => !x.JobFinished && !rendering.Contains(x) && renderRun.Contains(x));
                c.Count = jobs.Count == 0 ? "empty" : JobCount(jobs.Count) + (now > 0 ? $", {now} rendering" : "") + (waiting > 0 ? $", {waiting} waiting" : "");
                c.ToStart = jobs.Count(x => !x.JobFinished && !renderRun.Contains(x));
                c.CanStart = renderProgress == null;
                c.CanDelete = renderProgress == null || (now == 0 && waiting == 0 && c.ToStart == 0); // (its jobs are locked too while others render)
            }
            ADD_JOB_TARGET.Text = categories.Selected == null ? "" : $"\u2192 {categories.Selected.Name}";
            UpdateStartButton();
        }

        private void SetExpanded(JobCategory c, bool expanded)
        {
            if (c.Expanded == expanded) return;
            c.Expanded = expanded;
            RefreshJobRows();
            categories.Save();
        }

        /// <summary>Scrolls to the job, or to the header of its category if that's collapsed</summary>
        private void ScrollToJob(AmqJob job)
        {
            var row = jobRows.Contains(job) ? job : (object)categories.Of(job);
            if (row != null) JobsLV.ScrollIntoView(row);
        }

        /// <summary>Expands its category if it's collapsed and scrolls to the job</summary>
        private void ShowJob(AmqJob job)
        {
            var c = categories.Of(job);
            if (c != null) SetExpanded(c, true);
            JobsLV.UpdateLayout();
            ScrollToJob(job);
        }

        /// <summary>At the end of the category</summary>
        private void AddJobTo(JobCategory c, AmqJob job)
        {
            job.Category = c.Name;
            int place = categories.IndexOf(job);
            JobsOBS.Insert(JobsOBS.Count(x => categories.IndexOf(x) <= place), job);
        }

        /// <summary>Makes a new one, or takes the one that has this name already. With select new jobs go into it from now on</summary>
        private JobCategory AddCategory(string name, bool select = true)
        {
            var c = categories.Add(name);
            if (select) categories.Select(c);
            RefreshJobRows();
            categories.Save();
            JobsLV.UpdateLayout();
            JobsLV.ScrollIntoView(c);
            return c;
        }

        private void MoveJob(AmqJob job, JobCategory to)
        {
            // (an open menu doesn't stop anything, both could be gone by now)
            if (!JobsOBS.Contains(job) || !categories.All.Contains(to) || categories.Of(job) == to) return;
            JobsOBS.Remove(job);
            AddJobTo(to, job);
            UpdateJobsJsonFile();
        }

        private void RenameCategory(JobCategory c)
        {
            var name = CategoryName.Ask(this, categories, c);
            if (name == null || name == c.Name) return;
            foreach (var j in JobsIn(c).ToList()) j.Category = name;
            c.Name = name;
            UpdateJobsJsonFile();
            categories.Save();
        }

        private void DeleteCategory(JobCategory c)
        {
            if (!c.CanDelete || !categories.All.Contains(c)) return;
            var jobs = JobsIn(c).ToList();
            int waiting = jobs.Count(x => !x.JobFinished);
            var question = jobs.Count == 0
                ? $"Delete the category \"{c.Name}\"? There are no jobs in it."
                : $"Delete the category \"{c.Name}\"?\n\n{JobCount(jobs.Count)} will be removed from the list{(waiting > 0 ? $", {waiting} of them not rendered yet" : "")}. Rendered files stay on your disk.";
            if (MessageBox.Show(this, question, "Delete category", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            foreach (var j in jobs) JobsOBS.Remove(j);
            categories.Remove(c);
            RefreshJobRows();
            UpdateJobsJsonFile();
            categories.Save();
        }

        private static JobCategory CategoryOf(object headerPart) => (headerPart as FrameworkElement)?.DataContext as JobCategory;

        private void NewCategory_Click(object sender, RoutedEventArgs e)
        {
            var name = CategoryName.Ask(this, categories);
            if (name != null) AddCategory(name);
        }

        private void CategoryHeader_Click(object sender, RoutedEventArgs e)
        {
            var c = CategoryOf(sender);
            if (c != null) SetExpanded(c, !c.Expanded);
        }

        private void CategoryTarget_Click(object sender, RoutedEventArgs e)
        {
            var c = CategoryOf(sender);
            if (c != null) SelectCategory(c);
        }

        /// <summary>From now on new jobs go into this one</summary>
        private void SelectCategory(JobCategory c)
        {
            if (!categories.All.Contains(c)) return;
            categories.Select(c);
            RefreshCategories();
            categories.Save();
        }

        private async void CategoryStart_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true; // the button is inside of the header, which would open or close the category now
            var c = CategoryOf(sender);
            if (c != null) await StartCategory(c);
        }

        private async Task StartCategory(JobCategory c)
        {
            if (renderProgress == null && categories.All.Contains(c)) await StartJobs(c);
        }

        private void CategoryDelete_Click(object sender, RoutedEventArgs e)
        {
            var c = CategoryOf(sender);
            if (c != null) DeleteCategory(c);
        }

        private void JobsLV_ContextMenuOpening(object sender, ContextMenuEventArgs e)
        {
            var row = ItemsControl.ContainerFromElement(JobsLV, e.OriginalSource as DependencyObject) as ListBoxItem;
            if (row == null) return;
            e.Handled = true;
            // The buttons of a job have right clicks of their own (red X, simulate)
            if (row.DataContext is AmqJob && IsInButton(e.OriginalSource as DependencyObject)) return;
            var menu = RowMenu(row.DataContext);
            menu.PlacementTarget = row;
            menu.IsOpen = true;
        }

        private static bool IsInButton(DependencyObject o)
        {
            for (; o is Visual && !(o is ListBoxItem); o = VisualTreeHelper.GetParent(o))
                if (o is ButtonBase) return true;
            return false;
        }

        /// <summary>What a right click on a job or on the header of a category opens</summary>
        private ContextMenu RowMenu(object row)
        {
            var menu = new ContextMenu();
            MenuItem Add(string text, Action click)
            {
                var item = new MenuItem { Header = text.Replace("_", "__") }; // (a single _ would be the access key)
                if (click == null) item.IsEnabled = false;
                else item.Click += (s, e) => click();
                menu.Items.Add(item);
                return item;
            }

            Image Tick() => new Image { Source = (ImageSource)Application.Current.Resources["CheckIcon"] };

            if (row is JobCategory category)
            {
                var target = Add("New jobs go here", () => SelectCategory(category));
                if (category.IsSelected) target.Icon = Tick();
                if (category.ToStart > 0) Add($"Start {JobCount(category.ToStart)}", category.CanStart ? async () => await StartCategory(category) : (Action)null);
                menu.Items.Add(new Separator());
                Add("Rename", () => RenameCategory(category));
                Add("Delete", category.CanDelete ? () => DeleteCategory(category) : (Action)null);
            }
            if (row is AmqJob job)
            {
                Add("Move to", null).FontWeight = FontWeights.Bold;
                foreach (var c in categories.All)
                {
                    bool here = c == categories.Of(job);
                    var item = Add(c.Name, here ? (Action)null : () => MoveJob(job, c));
                    if (here) item.Icon = Tick();
                }
                menu.Items.Add(new Separator());
                Add("New category...", () =>
                {
                    var name = CategoryName.Ask(this, categories);
                    if (name != null) MoveJob(job, AddCategory(name, select: false));
                });
            }
            return menu;
        }
        #endregion

        #region New jobs from scripts
        readonly DispatcherTimer newJobsTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(3) };
        bool lookingForNewJobs;

        [DllImport("user32.dll")]
        static extern bool IsWindowEnabled(IntPtr hWnd);

        // Not while jobs are rendering, and not behind an open message box or dialog: the code that opened it goes on with the list as it was
        private bool CanAddNewJobs => !window_closing && !isProcessing && renderProgress == null && IsWindowEnabled(new WindowInteropHelper(this).Handle);

        /// <summary>Imports what's in the newJobs folder, see NewJobs</summary>
        private async void LookForNewJobs()
        {
            if (lookingForNewJobs || !CanAddNewJobs) return;
            lookingForNewJobs = true;
            var messages = new List<string>();
            try
            {
                var outPath = config.conf.Folders.DefaultOutPath;
                foreach (var file in await Task.Run(() => NewJobs.Find(outPath)))
                    if (CanAddNewJobs) messages.Add(ImportNewJobs(file)); // otherwise next time
            }
            catch (Exception ex)
            {
                // the folder isn't there right now, jobs.json is in use... It's tried again in a few seconds, so no popup
                Console.WriteLine($"Looking for new jobs failed: {ex.Message}");
            }
            finally
            {
                lookingForNewJobs = false;
            }
            if (messages.Count > 0) SetStatusBarText(string.Join("   |   ", messages), SB.left);
        }

        /// <returns>what to tell in the status bar</returns>
        private string ImportNewJobs(NewJobs.InboxFile file)
        {
            NewJobs import;
            try
            {
                import = NewJobs.Parse(file);
            }
            catch (Exception ex)
            {
                bool moved = NewJobs.MoveTo(file, "failed");
                return $"Couldn't read {file.Name}{(moved ? ", it's in newJobs\\failed now" : "")}: {ex.Message.Split('\r', '\n')[0]}";
            }

            var c = string.IsNullOrWhiteSpace(import.Category) ? categories.Selected ?? categories.Add(JobCategories.DefaultName) : categories.Add(import.Category);
            if (import.Select || categories.Selected == null) categories.Select(c);
            RefreshJobRows();

            var added = new List<AmqJob>();
            foreach (var job in import.Jobs)
            {
                double start = RenderEstimate.ToSeconds(job.Timestamps.startTime_SS);
                var same = JobsOBS.Where(x => x.OutFileName == job.OutFileName && RenderEstimate.ToSeconds(x.Timestamps.startTime_SS) == start).ToList();
                if (same.Any(x => !x.__IsDead)) continue; // it's in the list already
                job.Id = NewJobId();
                job.EnableBasics();
                job.ReCheck();
                AddJobTo(c, job);
                foreach (var dead in same)
                {
                    if (categories.Of(dead) == c) JobsOBS.Move(JobsOBS.IndexOf(job), JobsOBS.IndexOf(dead)); // takes its place
                    JobsOBS.Remove(dead);
                }
                added.Add(job);
            }
            if (import.Select)
            {
                SetExpanded(c, true);
                JobsLV.UpdateLayout();
                JobsLV.ScrollIntoView(added.Count > 0 ? added[0] : (object)c);
            }
            UpdateJobsJsonFile();
            categories.Save();
            NewJobs.MoveTo(file, "done");

            int skipped = import.Jobs.Count - added.Count;
            return $"{(added.Count == 1 ? "1 new job" : $"{added.Count} new jobs")} in \"{c.Name}\"{(skipped > 0 ? $" ({skipped} {(skipped == 1 ? "was" : "were")} in the list already)" : "")}";
        }
        #endregion

        #region ffmpeg arg builder
        public static string volume_check(string _in) => config.conf.Extensions[0].Usage[0].Call.Replace("[:in]", _in);
        public static string volume_and_silence_check(string _in) => config.conf.Extensions[0].Usage[1].Call.Replace("[:in]", _in);
        public static string opus_bitrate_check(string _in, string _out) => config.conf.Extensions[0].Usage[2].Call.Replace("[:in]", _in).Replace("[:out]", _out);
        public static string temp_mp4_ss_to(string ss, string to, string _in, string aid, string _out) => config.conf.Extensions[1].Usage[0].Call.Replace("[:ss]", ss).Replace("[:to]", to).Replace("[:in]", _in).Replace("[:aid]", aid).Replace("[:out]", _out);
        public static string temp_mp4_ss_t(string ss, string t, string _in, string aid, string _out) => config.conf.Extensions[1].Usage[1].Call.Replace("[:ss]", ss).Replace("[:t]", t).Replace("[:in]", _in).Replace("[:aid]", aid).Replace("[:out]", _out);
        public static string temp_mp4_ss(string ss, string _in, string aid, string _out) => config.conf.Extensions[1].Usage[1].Call.Replace("[:ss]", ss).Replace("[:in]", _in).Replace("[:aid]", aid).Replace("[:out]", _out);
        public static string render_gcJust1(string ss, string to, string _in, string aid, string crf, string width, string _out) => config.conf.Extensions[2].Usage[0].Call.Replace("[:ss]", ss).Replace("[:to]", to).Replace("[:in]", _in).Replace("[:aid]", aid).Replace("[:crf]", crf).Replace("[:width]", width).Replace("[:out]", _out);
        public static string render_gcP1(string ss, string to, string _in, string aid, string crf, string width, string _out, string passLog) => WithPassLog(config.conf.Extensions[2].Usage[1].Call, passLog).Replace("[:ss]", ss).Replace("[:to]", to).Replace("[:in]", _in).Replace("[:aid]", aid).Replace("[:crf]", crf).Replace("[:width]", width).Replace("[:out]", _out);
        public static string render_gcP2(string ss, string to, string _in, string aid, string crf, string width, string _out, string passLog) => WithPassLog(config.conf.Extensions[2].Usage[2].Call, passLog).Replace("[:ss]", ss).Replace("[:to]", to).Replace("[:in]", _in).Replace("[:aid]", aid).Replace("[:crf]", crf).Replace("[:width]", width).Replace("[:out]", _out);
        // ffmpeg keeps the results of pass 1 in "ffmpeg2pass-0.log" unless it's told otherwise, so two renders at once would mix theirs up.
        // Added here and not in the commands themselves, because those are in everyone's own config.json
        static string WithPassLog(string call, string passLog)
        {
            call = Regex.Replace(call, @"-passlogfile(:\S+)?\s+(""[^""]*""|\S+)\s*", "");
            return Regex.Replace(call, @"-pass(:\S+)?\s+[123](?=\s)", m => $"{m.Value} -passlogfile{m.Groups[1].Value} \"{passLog}\"");
        }
        //public static string render_time_length(string ss, string t, string _in, string crf, string width, string _out) => config.conf.Extensions[2].Usage[3].Call.Replace("[:ss]", ss).Replace("[:t]", t).Replace("[:in]", _in).Replace("[:crf]", crf).Replace("[:width]", width).Replace("[:out]", _out);
        public static string put_flac_on_vid(string vid_path, string flac_path, string _out) => config.conf.Extensions[2].Usage[3].Call.Replace("[:i_Vid]", vid_path).Replace("[:i_Flac]", flac_path).Replace("[:out]", _out);
        public static string make_audio_from_input(string _in, string _out) => config.conf.Extensions[3].Usage[0].Call.Replace("[:in]", _in).Replace("[:out]", _out);
        public static string make_audio_from_input_ss_to(string ss, string to, string _in, string aid, string _out) => config.conf.Extensions[3].Usage[1].Call.Replace("[:in]", _in).Replace("[:out]", _out).Replace("[:ss]", ss).Replace("[:to]", to).Replace("[:aid]", aid);
        public static string mkv_to_mp4_for_vegas(string _in, string _out) => config.conf.Extensions[4].Usage[0].Call.Replace("[:in]", _in).Replace("[:out]", _out);
        public static string mkv_to_mp4_for_vegas_ss(string _in, string _out, string ss) => config.conf.Extensions[4].Usage[1].Call.Replace("[:in]", _in).Replace("[:out]", _out).Replace("[:ss]", ss);
        public static string mkv_to_mp4_for_vegas_ss_to(string _in, string _out, string ss, string to) => config.conf.Extensions[4].Usage[2].Call.Replace("[:in]", _in).Replace("[:out]", _out).Replace("[:ss]", ss).Replace("[:to]", to);
        public static string volume_edit(string _in, string _out, string volume_change_plus_minus) => config.conf.Extensions[5].Usage[0].Call.Replace("[:in]", _in).Replace("[:out]", _out).Replace("[:volChg]", volume_change_plus_minus);
        public static string volume_edit_audio(string _in, string _out, string volume_change_plus_minus) => config.conf.Extensions[5].Usage[1].Call.Replace("[:in]", _in).Replace("[:out]", _out).Replace("[:volChg]", volume_change_plus_minus);
        #endregion

        #region ffmpeg command executions helpers etc.

        public static async Task<string> get_volume_data_db_only_video(string inPath)
        {
            var volData = await get_bitrate_and_volume_data_video(inPath);
            return $"[{volData.Item2} | {volData.Item3}] dB";
        }

        public static async Task<string> get_volume_data_db_only_audio(string inPath)
        {
            var volData = await get_volume_data_audio(inPath);
            return $"[{volData.Item1} | {volData.Item2}] dB";
        }

        public struct VideoInfo
        {
            public string bitrate;
            public string venc;
            public string fps;
            public string aenc;
            public string mean;
            public string max;
            public string encoderOpusBitrate;
            public string detailed;

            public VideoInfo(string bitrate, string venc, string fps, string aenc, string mean, string max, string encoderOpusBitrate, string detailed = "")
            {
                this.bitrate = bitrate;
                this.venc = venc;
                this.fps = fps;
                this.aenc = aenc;
                this.mean = mean;
                this.max = max;
                this.encoderOpusBitrate = encoderOpusBitrate;
                this.detailed = detailed;
            }
        }

        public delegate void UpdateProgBarDelegate(DownloadProgressChangedEventArgs e, int jobId);
        public static event UpdateProgBarDelegate UpdateProgBar;

        public async static Task<VideoInfo> get_all_video_info(string inPath, int jobId = -1)
        {
            bool delete_after = false;
            var ext = inPath.Split('.').Last();
            if (!File.Exists(inPath))
            {
                delete_after = true;
                // link I guess
                // need to save cuz two ffmpeg commands will be executed
                using (var client = new WebClient())
                {
                    client.Headers.Add("user-agent", "Mozilla/5.0 (Windows NT 6.1; WOW64; Trident/7.0; rv:11.0) like Gecko");
                    var path = $"{config.conf.Folders.TmpPath}\\{GetRandomString(20)}.{ext}";
                    try
                    {
                        bool isDownloaded = false;
                        client.DownloadFileCompleted += (s, e) => isDownloaded = true;
                        client.DownloadProgressChanged += (s, e) => UpdateProgBar?.Invoke(e, jobId);
                        await Task.Run(() => { try { client.DownloadFileAsync(new Uri(inPath), path); } catch { isDownloaded = true; } }); // could not even start: don't wait forever, the missing file is handled below
                        await Task.Run(async () => { while (!isDownloaded) { await Task.Delay(250); } });
                    }
                    catch (Exception ex)
                    {
                        throw ex;
                    }
                    inPath = path;
                    if (!File.Exists(inPath))
                    {
                        MessageBox.Show(Application.Current.MainWindow, "Something went wrong with checking this", "File missing - download failed");
                        return new VideoInfo("x", "x", "x", "??", "??", "??", "??", "download failed");
                    }
                }
            }

            string volumeData = await Task.Run(() => RunCommandAndGetOutput("ffmpeg", volume_and_silence_check(inPath)));

            //string pattern = @"bitrate:\s(\d+\skb\/s).*?Video:\s(.*?)\s.*?DAR\s\d+:\d+.*?\s(.*?)\sfps,.*?Audio:\s(.*?),\s.*?mean_volume:\s(.*?)\sdB.*?max_volume:\s(.*?)\sdB";
            string pattern = @"bitrate:\s(\d+\skb\/s).*?Video:\s(.*?)[,|\s].*?,\s(\d+\.?\d+?)\sfps,.*?Audio:\s(.*?)[,|\s].*?mean_volume:\s(.*?)\sdB.*?max_volume:\s(.*?)\sdB";

            string bitrate = "NaN!!";
            string vEec = "??";
            string fps = "??";
            string aEnc = "??";
            string mean = "??";
            string max = "??";

            var ms = Regex.Matches(volumeData, pattern, RegexOptions.Singleline);
            if (ms.Count != 0)
            {
                var m = ms[0];
                bitrate = m.Groups[1].Value.Split(' ')[0];
                vEec = m.Groups[2].Value;
                fps = m.Groups[3].Value;
                aEnc = m.Groups[4].Value;
                mean = m.Groups[5].Value;
                max = m.Groups[6].Value;
            }

            pattern = @"bitrate= (.*?)kbits\/s";
            var tmpOut = $"{config.conf.Folders.TmpPath}\\tmp_for_opuscheck_{GetRandomString(20)}.{ext}";
            string bitrateInfoig = await Task.Run(() => RunCommandAndGetOutput("ffmpeg", opus_bitrate_check(inPath, tmpOut)));
            string opusbitrate = "??";
            ms = Regex.Matches(bitrateInfoig, pattern, RegexOptions.Singleline);
            if (ms.Count != 0)
            {
                var m = ms[0];
                opusbitrate = m.Groups[1].Value;
            }

            if (File.Exists(tmpOut)) File.Delete(tmpOut);
            if (delete_after)
                if (File.Exists(inPath)) File.Delete(inPath);

            return new VideoInfo(bitrate, vEec, fps, aEnc, mean, max, opusbitrate, volumeData);
        }

        public async static Task<VideoInfo> get_all_audo_info(string inPath, int jobId = -1)
        {
            bool delete_after = false;
            var ext = inPath.Split('.').Last();
            if (!File.Exists(inPath))
            {
                delete_after = true;
                // link I guess
                // need to save cuz two ffmpeg commands will be executed
                using (var client = new WebClient())
                {
                    client.Headers.Add("user-agent", "Mozilla/5.0 (Windows NT 6.1; WOW64; Trident/7.0; rv:11.0) like Gecko");
                    var path = $"{config.conf.Folders.TmpPath}\\{GetRandomString(20)}.{ext}";
                    try
                    {
                        bool isDownloaded = false;
                        client.DownloadFileCompleted += (s, e) => isDownloaded = true;
                        client.DownloadProgressChanged += (s, e) => UpdateProgBar?.Invoke(e, jobId);
                        await Task.Run(() => { try { client.DownloadFileAsync(new Uri(inPath), path); } catch { isDownloaded = true; } }); // could not even start: don't wait forever, the missing file is handled below
                        await Task.Run(async () => { while (!isDownloaded) { await Task.Delay(250); } });
                    }
                    catch (Exception ex)
                    {
                        throw ex;
                    }
                    inPath = path;
                    if (!File.Exists(inPath))
                    {
                        MessageBox.Show(Application.Current.MainWindow, "Something went wrong with checking this", "File missing - download failed");
                        return new VideoInfo("x", "x", "x", "??", "??", "??", "??", "download failed");
                    }
                }
            }

            string volumeData = await Task.Run(() => RunCommandAndGetOutput("ffmpeg", volume_and_silence_check(inPath)));

            string pattern = @"Audio:\s(.*?),\s.*?mean_volume:\s(.*?)\sdB.*?max_volume:\s(.*?)\sdB";

            string bitrate = "x";
            string vEec = "x";
            string fps = "x";
            string aEnc = "??";//
            string mean = "??";//
            string max = "??";//

            var ms = Regex.Matches(volumeData, pattern, RegexOptions.Singleline);
            if (ms.Count != 0)
            {
                var m = ms[0];
                aEnc = m.Groups[1].Value;
                aEnc = aEnc.Replace(",", "");
                mean = m.Groups[2].Value;
                max = m.Groups[3].Value;
            }

            // wheeee duplicate code
            pattern = @"bitrate= (.*?)kbits\/s";
            var tmpOut = $"{config.conf.Folders.TmpPath}\\tmp_for_opuscheck_{GetRandomString(20)}.{ext}";
            string bitrateInfoig = await Task.Run(() => RunCommandAndGetOutput("ffmpeg", opus_bitrate_check(inPath, tmpOut)));
            string opusbitrate = "??";
            ms = Regex.Matches(bitrateInfoig, pattern, RegexOptions.Singleline);
            if (ms.Count != 0)
            {
                var m = ms[0];
                opusbitrate = m.Groups[1].Value;
            }

            if (File.Exists(tmpOut)) File.Delete(tmpOut);
            if (delete_after)
                if (File.Exists(inPath)) File.Delete(inPath);

            return new VideoInfo(bitrate, vEec, fps, aEnc, mean, max, opusbitrate, volumeData);
        }


        /// <summary>
        /// 
        /// </summary>
        /// <param name="inPath"></param>
        /// <returns>bitrate, max, mean</returns>
        public static async Task<Tuple<string, string, string>> get_bitrate_and_volume_data_video(string inPath)
        {
            string volumeData = await Task.Run(() => RunCommandAndGetOutput("ffmpeg", volume_check(inPath)));

            //string pattern = @"bitrate:\s(\d+\skb\/s).*?Video:\s(.*?)\s.*?DAR\s\d+:\d+.*?\s(.*?)\sfps,.*?Audio:\s(.*?),\s.*?mean_volume:\s(.*?)\sdB.*?max_volume:\s(.*?)\sdB";
            string pattern = @"bitrate:\s(\d+\skb\/s).*?Video:\s(.*?)[,|\s].*?,\s(\d+\.?\d+?)\sfps,.*?Audio:\s(.*?)[,|\s].*?mean_volume:\s(.*?)\sdB.*?max_volume:\s(.*?)\sdB";

            string bitrate = "NaN!!";
            string max = "??";
            string mean = "??";

            var ms = Regex.Matches(volumeData, pattern, RegexOptions.Singleline);
            if (ms.Count != 0)
            {
                var m = ms[0];
                max = m.Groups[6].Value;
                mean = m.Groups[5].Value;
                bitrate = m.Groups[1].Value.Split(' ')[0];
            }

            return new Tuple<string, string, string>(bitrate, max, mean);
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="inPath"></param>
        /// <returns>max, mean, encoding</returns>
        public static async Task<Tuple<string, string, string>> get_volume_data_audio(string inPath)
        {
            string volumeData = await Task.Run(() => RunCommandAndGetOutput("ffmpeg", volume_check(inPath)));

            string pattern = @"Audio:\s(.*?),\s.*?mean_volume:\s(.*?)\sdB.*?max_volume:\s(.*?)\sdB";

            string max = "??";
            string mean = "??";
            string encoding = "??";

            var ms = Regex.Matches(volumeData, pattern, RegexOptions.Singleline);
            if (ms.Count != 0)
            {
                var m = ms[0];
                max = m.Groups[3].Value;
                mean = m.Groups[2].Value;
                encoding = m.Groups[1].Value;
            }

            return new Tuple<string, string, string>(max, mean, encoding);
        }

        public async Task<string> get_video_bitrate(string inPath)
        {
            string ffmpegi = await Task.Run(() => RunCommandAndGetOutput("ffmpeg", $"-i \"{inPath}\""));
            string pattern = @"bitrate:\s(\d+\skb\/s)";
            var ms = Regex.Matches(ffmpegi, pattern, RegexOptions.Singleline);
            string bitrate = "NaN!!";
            if (ms.Count != 0)
            {
                var m = ms[0];
                bitrate = m.Groups[1].Value.Split(' ')[0];
            }

            return bitrate;
        }

        /// <summary>
        /// make sure to call this only of volume change != 0
        /// This will make a new version and delete the old one
        /// </summary>
        /// <param name="vol">The volume value to change the video for</param>
        /// <param name="inPathOld">The old path that will then be deleted IF ITS NOT THE VOL 0 FILE!</param>
        /// <returns>New path</returns>
        public async Task<string> make_new_changedvolume_media(double vol, string inPathOld)
        {
            // only look at the file name: an '_' in the folder path (D:\AMQ_renders\...) used to shift everything
            var dir = System.IO.Path.GetDirectoryName(inPathOld);
            var fileName = System.IO.Path.GetFileName(inPathOld);
            var spl = fileName.Split('_');
            if (spl.Length < 4)
            {
                MessageBox.Show(Application.Current.MainWindow, $"{inPathOld}\n\nCan not edit volume for this file, was the file name changed?");
                return inPathOld;
            }
            var oldVol = spl[3];
            double oldVolTest;
            if (!double.TryParse(oldVol, NumberStyles.Float, CultureInfo.InvariantCulture, out oldVolTest)) // can be a half step like 7.5
            {
                MessageBox.Show(Application.Current.MainWindow, $"{oldVol}\n\n{inPathOld}\n\nCould not parse volume from this file name.");
                return inPathOld;
            }
            if (vol != oldVolTest)
            {
                string ret = inPathOld;
                string pattern = @"(.*?_.*?_.*?_)(.*?)(_.*?$)";
                var ms = Regex.Matches(fileName, pattern, RegexOptions.Singleline);
                if (ms.Count != 0)
                {
                    var m = ms[0];
                    ret = System.IO.Path.Combine(dir, $"{m.Groups[1].Value}{vol}{m.Groups[3].Value}");
                    string volChg = vol > 0 ? $"+{vol}" : $"{vol}";
                    if (inPathOld.EndsWith(".mp3"))
                        await Task.Run(() => RunCommandAndGetOutput("ffmpeg", volume_edit_audio(inPathOld, ret, volChg)));
                    else
                        await Task.Run(() => RunCommandAndGetOutput("ffmpeg", volume_edit(inPathOld, ret, volChg)));
                    if (File.Exists(ret))
                    {
                        // if it was actually created
                        if (oldVolTest != 0) // lets not delete the original lol
                            File.Delete(inPathOld);
                        return ret;
                    }
                }
                {
                    return ret;
                }

            }
            else
            {
                return inPathOld;
            }

        }
        #endregion

        #region Jobs events
        private void OutFileName_TextEdited(object sender, TextChangedEventArgs e)
        {
            var tbx = sender as TextBox;
            Tuple<bool, string, string> file;
            DebounceAction(() =>
            {
                Task.Run(() =>
                {
                    Dispatcher.Invoke(() =>
                    {
                        var id = MyID(tbx);
                        var job = JobsOBS.FirstOrDefault(x => x.Id == id); // could have been removed in the meantime
                        // only process jobs take their audio from "<vegas flac path>\<out name>.flac|mp3"; for get clips
                        // jobs this disabled the volume? button (and the auto volume bulb) on every rename
                        if (job == null || job.FromState != States.Process) return;
                        job.__GetVolumeBTN = false;
                        file = isValidAudioPath(tbx.Text);
                        if (file.Item1)
                        {
                            job.__GetVolumeBTN = true;
                            job.AudioReplacementPath = file.Item3;
                        }
                    });
                });
            });
        }

        private void JobsBTN_Duplicate_Click(object sender, RoutedEventArgs e)
        {
            var idx = MyIdxById(MyID(sender as Button));
            var j = JobsOBS[idx];

            // this could techically be a copy contructor, but eh
            var job = new AmqJob(NewJobId())
            {
                Category = j.Category,
                OutFileName = j.OutFileName,
                OutFileSubDirectory = j.OutFileSubDirectory,
                ShowTitleFullPath = j.ShowTitleFullPath,
                FromState = j.FromState,
                Bitrates = j.Bitrates,
                UsedAudioId_Warning1Based = j.UsedAudioId_Warning1Based,
                UsedSubsId_Warning0Based = j.UsedSubsId_Warning0Based,
                VolumeChangeValue = j.VolumeChangeValue,
                ShowTitle = j.ShowTitle.Replace(j.DisabledPrefix, ""),
                maxVolume_meanVolume = j.maxVolume_meanVolume,
                Timestamps = j.Timestamps,
                ShowTitleToolTip = j.ShowTitleToolTip.Split(new string[] { "      DISABLED BECASUE:" }, StringSplitOptions.None).FirstOrDefault(),
                AudioReplacementPath = j.AudioReplacementPath,
                __CatboxLink720 = false,
                __CatboxLink480 = false,
                __CatboxLinkMP3 = false,
                Crf720 = j.Crf720,
                Crf480 = j.Crf480,
            };
            JobsOBS.Insert(idx + 1, job);
            //JobsOBS.Add(job);
            UpdateJobsJsonFile();
        }

        private async void JobsBTN_Simulate_Click(object sender, MouseButtonEventArgs e)
        {
            (sender as Button).IsEnabled = false;

            try
            {
                var job = JobsOBS[MyIdxById(MyID(sender as Button))];

                if (e.MiddleButton == MouseButtonState.Pressed)
                {
                    var pp = config.conf.Folders.DefaultOutPath;
                    if (Directory.Exists(pp))
                        Process.Start(pp);
                    return;
                }


                if (e.RightButton == MouseButtonState.Pressed)
                {
                    var _path2 = job.BuildFinalOutName("NO_RERENDER_AUDIO_OVER", 0, true);
                    var path2 = $"{GetOrFixUpOutDirForThisJob(job)}\\{_path2}";

                    var __ = await Task.Run(() => RunCommandAndGetOutput("ffmpeg", put_flac_on_vid(job.ShowTitleFullPath, job.AudioReplacementPath, path2)));
                    return;
                }

                var _path = job.BuildFinalOutName("PREVIEW_CUT", 0, true);
                var path = $"{GetOrFixUpOutDirForThisJob(job)}\\{_path}";

                path = path.Replace(".webm", ".mp4");
                string _ = await Task.Run(() => RunCommandAndGetOutput("ffmpeg", temp_mp4_ss_to(ss: job.Timestamps.startTime_SS, to: job.Timestamps.endTime_TO, _in: job.ShowTitleFullPath, aid: (job.UsedAudioId_Warning1Based - 1).ToString(), _out: path)));

                if (job.FromState == States.Process)
                {
                    // TODO, TEST IF THIS WORKS
                    var _path2 = job.BuildFinalOutName("PREVIEW_WITH_AUDIO_OVER", 0, true);
                    var path2 = $"{GetOrFixUpOutDirForThisJob(job)}\\{_path2}";
                    path2 = path2.Replace(".webm", ".mp4");
                    _ = await Task.Run(() => RunCommandAndGetOutput("ffmpeg", put_flac_on_vid(path, job.AudioReplacementPath, path2)));
                }
            }

            catch (Exception ex)
            {
                MessageBox.Show(Application.Current.MainWindow, ex.Message, "Something went wrong");
            }
            finally
            {
                (sender as Button).IsEnabled = true;
            }
        }

        private async void JobsBTN_Edit_Click(object sender, RoutedEventArgs e)
        {
            var job = JobsOBS[MyIdxById(MyID(sender as Button))];
            if (!File.Exists(job.ShowTitleFullPath))
            {
                MessageBox.Show(Application.Current.MainWindow, $"The file {job.ShowTitleFullPath} doesn't exist anymore.", "Failed to load job", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            if (state.CurrentState != job.FromState)
            {
                state.CurrentState = job.FromState;
                ChangeView();
            }
            playerLoaded = false;
            LoadVideoIntoPlayer(job.ShowTitleFullPath);
            // wait for mpv (this used to spin a CPU core at 100%, forever if the file never loaded)
            for (int i = 0; i < 150 && !playerLoaded; i++) await Task.Delay(200);
            await Task.Delay(200);
            I_Know_the_process_input_file_name.Text = job.ShowTitleFullPath;
            GET_CLIPS_START.Text = job.Timestamps.startTime_SS;
            GET_CLIPS_END.Text = job.Timestamps.endTime_TO;
            //PROCESS_TIME_T.Text = job.Timestamps.duration_T;
            TimeLen = job.Timestamps.duration_T;
            //GET_CLIPS_OUT_TBX.Text = job.OutFileName;
            GetClipsOutFileTbx = job.OutFileName;
        }
        private void JobsBTN_Cancel_Click(object sender, RoutedEventArgs e)
        {
            //USING MOUSE DOWN INSTEAD
            var idx = MyIdxById(MyID(sender as Button));
            JobsOBS.RemoveAt(idx);
            UpdateJobsJsonFile();
        }


        private void JobsBTN_Cancel_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.MiddleButton == MouseButtonState.Pressed || e.RightButton == MouseButtonState.Pressed)
            {
                var job = JobsOBS[MyIdxById(MyID(sender as Button))];
                var res = MessageBox.Show(Application.Current.MainWindow, "Also delete all rendered files?", "Remving job", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
                if (res == MessageBoxResult.Cancel) return;
                if (res == MessageBoxResult.Yes)
                {
                    // process mode's intermediate video: same folder, "TMP--" in front of the file name (not the whole path)
                    string Tmp(string p) => string.IsNullOrEmpty(p) ? null : System.IO.Path.Combine(System.IO.Path.GetDirectoryName(p), "TMP--" + System.IO.Path.GetFileName(p));
                    foreach (var f in new string[] { job.Rendered720File, job.Rendered480File, job.RenderedMP3File, job.Rendered720File_VOL0, job.Rendered480File_VOL0, job.RenderedMP3File_VOL0, Tmp(job.Rendered720File_VOL0), Tmp(job.Rendered480File_VOL0) })
                    {
                        try
                        {
                            if (File.Exists(f)) File.Delete(f);
                        }
                        catch { }
                    }
                }

            }
            var idx = MyIdxById(MyID(sender as Button));
            JobsOBS.RemoveAt(idx);
            UpdateJobsJsonFile();
        }


        private void JobsBTN_CheckVideo_Click(object sender, RoutedEventArgs e)
        {
            var job = JobsOBS[MyIdxById(MyID(sender as Button))];
            var load = job.Rendered720File;
            if (load == null)
                load = job.Rendered480File;
            if (load == null)
                load = job.RenderedMP3File;
            if (!File.Exists(load))
            {
                MessageBox.Show(Application.Current.MainWindow, $"{load}\n\nThis file does not exist.", "Failed to load", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            LoadVideoIntoPlayer(load);
        }
        private async void JobsBTN_CopyUploaded7_Click(object sender, RoutedEventArgs e)
        {
            var job = JobsOBS[MyIdxById(MyID(sender as Button))];
            if (await DropExpiredLinks(job, sender as Button, "720")) return;
            CopyFeedback.Copy(job.CatboxLink720, sender as Button, "720 link");
        }
        private async void JobsBTN_CopyUploaded4_Click(object sender, RoutedEventArgs e)
        {
            var job = JobsOBS[MyIdxById(MyID(sender as Button))];
            if (await DropExpiredLinks(job, sender as Button, "480")) return;
            CopyFeedback.Copy(job.CatboxLink480, sender as Button, "480 link");
        }
        private async void JobsBTN_CopyUploaded3_Click(object sender, RoutedEventArgs e)
        {
            var job = JobsOBS[MyIdxById(MyID(sender as Button))];
            if (await DropExpiredLinks(job, sender as Button, "mp3")) return;
            CopyFeedback.Copy(job.CatboxLinkMP3, sender as Button, "mp3 link");
        }

        /// <summary>
        /// Litterbox deletes uploads after 72h. Checks the job's links (all, or just one quality) and clears the ones
        /// that are gone, so the job looks like it was never uploaded and the upload button can be used again.
        /// </summary>
        /// <returns>true if a link had expired (the user gets told)</returns>
        private async Task<bool> DropExpiredLinks(AmqJob job, Button anyButtonOfJob, string onlyQuality = null)
        {
            var expired = new List<string>();
            Mouse.OverrideCursor = Cursors.Wait;
            try
            {
                if ((onlyQuality ?? "720") == "720" && !string.IsNullOrEmpty(job.CatboxLink720) && await Litterbox.IsExpiredAsync(job.CatboxLink720))
                {
                    job.CatboxLink720 = null; job.__CatboxLink720 = false; expired.Add("720");
                }
                if ((onlyQuality ?? "480") == "480" && !string.IsNullOrEmpty(job.CatboxLink480) && await Litterbox.IsExpiredAsync(job.CatboxLink480))
                {
                    job.CatboxLink480 = null; job.__CatboxLink480 = false; expired.Add("480");
                }
                if ((onlyQuality ?? "mp3") == "mp3" && !string.IsNullOrEmpty(job.CatboxLinkMP3) && await Litterbox.IsExpiredAsync(job.CatboxLinkMP3))
                {
                    job.CatboxLinkMP3 = null; job.__CatboxLinkMP3 = false; expired.Add("mp3");
                }
            }
            finally
            {
                Mouse.OverrideCursor = null;
            }
            if (expired.Count == 0) return false;

            // back to the "rendered but not uploaded" look
            job.__UploadToCatboxAllBTN = true;
            var uploadBtn = FindInPanels<Button>(GetTopSPParent(anyButtonOfJob.Parent as FrameworkElement), b => (b.Tag as string) == "upload");
            if (uploadBtn != null) uploadBtn.Style = Application.Current.Resources["JobsBTN_Upload"] as Style;
            UpdateJobsJsonFile();
            MessageBox.Show(this, $"The litterbox link for {string.Join(" + ", expired)} has expired (litterbox deletes uploads after 72 hours), so it was removed from this job.\n\nUse the upload button to upload it again.", "Link expired", MessageBoxButton.OK, MessageBoxImage.Information);
            return true;
        }

        public static T FindInPanels<T>(Panel panel, Func<T, bool> match) where T : class
        {
            foreach (var child in panel.Children)
            {
                if (child is T found && match(found)) return found;
                if (child is Panel sub && FindInPanels(sub, match) is T deeper) return deeper;
            }
            return null;
        }
        private async void JobsBTN_VolumeCheck_Click(object sender, MouseButtonEventArgs e)
        {
            AmqJob job = null;
            try
            {
                job = JobsOBS[MyIdxById(MyID(sender as Button))];
                if (job.FromState == States.Process && !job.JobFinished)
                {
                    job.__GetVolumeBTN = false;
                    var volDataAudio = await get_volume_data_audio(job.AudioReplacementPath);
                    job.maxVolume_meanVolume = $"[{volDataAudio.Item1} | {volDataAudio.Item2}] dB";
                    job.__GetVolumeBTN = true;
                    return;
                }

                if (job.FromState == States.Clips && !job.JobFinished)
                {
                    job.__GetVolumeBTN = false;

                    await UpdateVolumeValuesTextbox(job);

                    job.__GetVolumeBTN = true;
                    return;
                }

                // if we're checking already rendered files
                var opts = new string[] { job.Rendered720File_VOL0, job.Rendered480File_VOL0, job.RenderedMP3File_VOL0 };
                var file = opts.FirstOrDefault(File.Exists);
                if (string.IsNullOrEmpty(file))
                {
                    var opt = string.Join("\n", opts);
                    MessageBox.Show(Application.Current.MainWindow, $"{opt}\n\nAll renderd files have gone missing (been deleted)??", "Can't check volume", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                if (e.MiddleButton == MouseButtonState.Pressed && job.JobFinished && job.FromState == States.Process)
                {
                    //var _path2 = job.BuildFinalOutName("NO_RERENDER_AUDIO_OVER", 0, true);
                    //var path2 = $"{GetOrFixUpOutDirForThisJob(job)}\\{_path2}";
                    //var optsT = new string[] { job.Rendered720File, job.Rendered480File, job.RenderedMP3File };
                    //var fileTMP  = optsT.FirstOrDefault(File.Exists);
                    // the TMP-- video (rendered without the vegas audio) of the same quality as `file`. Not FinalOutFileName:
                    // that changes with every name built for the job (simulate, the duplicate check...)
                    var quality = file == job.Rendered720File_VOL0 ? "720" : file == job.Rendered480File_VOL0 ? "480" : null;
                    if (quality == null)
                    {
                        MessageBox.Show(Application.Current.MainWindow, "This only works for jobs with a rendered 720 or 480 video.", "Can't put the audio on again", MessageBoxButton.OK, MessageBoxImage.Information);
                        return;
                    }
                    try
                    {
                        job.__GetVolumeBTN = false;
                        var tmpF = $"{GetOrFixUpOutDirForThisJob(job)}\\{job.BuildFinalOutName(quality, 0, true)}";
                        var __ = await Task.Run(() => RunCommandAndGetOutput("ffmpeg", put_flac_on_vid(tmpF, job.AudioReplacementPath, file)));
                        job.maxVolume_meanVolume = await get_volume_data_db_only_video(file);
                    }
                    finally
                    {
                        job.__GetVolumeBTN = true;
                    }

                    return;
                }

                // await UpdateVolumeValuesTextbox(job, file, false);
                job.__GetVolumeBTN = false; // (back on below)
                job.maxVolume_meanVolume = await get_volume_data_db_only_video(file);
            }
            catch (Exception ex)
            {
                // this used to be swallowed silently, leaving the button (and the bulb) disabled until a restart
                MessageBox.Show(Application.Current.MainWindow, $"Couldn't check the volume:\n\n{ex.Message}", "Volume check failed", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                if (job != null && !isProcessing) job.__GetVolumeBTN = true; // (while rendering it stays off like everything else)
                UpdateJobsJsonFile();
            }
        }

        public async Task UpdateVolumeValuesTextbox(AmqJob job, string testFile = "", bool deleteTestFiles = true)
        {
            var aa = GetRandomString(20);
            var tmpFile = $"{tmpPath}\\_{aa}_VOLUME_DATA_EDIT_TMP_FILE.mp4";
            var newtmpFileToCheck = $"{tmpPath}\\_{aa}_VOLCHG_VOLUME_DATA_EDIT_TMP_FILE.mp4";

            if (testFile == "")
            {
                testFile = job.ShowTitleFullPath;
                string _ = await Task.Run(() => RunCommandAndGetOutput("ffmpeg", temp_mp4_ss_to(ss: job.Timestamps.startTime_SS, to: job.Timestamps.endTime_TO, _in: testFile, aid: (job.UsedAudioId_Warning1Based - 1).ToString(), _out: tmpFile)));
            }
            else
            {
                // we're actually checking the edited value of the test file instead of the cut in get clips mode
                tmpFile = testFile;
            }

            var v = job.VolumeChangeValue;
            string volChg = v > 0 ? $"+{v}" : $"{v}";
            string __ = await Task.Run(() => RunCommandAndGetOutput("ffmpeg", volume_edit(tmpFile, newtmpFileToCheck, volChg)));

            job.maxVolume_meanVolume = await get_volume_data_db_only_video(newtmpFileToCheck);

            if (deleteTestFiles) // this should be false if you're checking the volume of a rendered file 
                File.Delete(tmpFile);

            File.Delete(newtmpFileToCheck);
        }

        /// <summary>The yellow bulb: measure the clip, set the slider to the AMQ volume (see AutoVolume) and show the result</summary>
        private async void JobsBTN_AutoVolume_Click(object sender, RoutedEventArgs e)
        {
            var job = JobsOBS[MyIdxById(MyID(sender as Button))];
            job.__GetVolumeBTN = false; // this also disables the bulb while it works
            SetStatusBarText($"Auto volume: measuring '{job.OutFileName}'...", SB.left);
            var cut = $"{tmpPath}\\_{GetRandomString(20)}_AUTO_VOLUME_TMP_FILE.mp4";
            try
            {
                // the same cut the volume? button measures: start to end with the job's audio track, no re-encode
                await Task.Run(() => RunCommandAndGetOutput("ffmpeg", temp_mp4_ss_to(ss: job.Timestamps.startTime_SS, to: job.Timestamps.endTime_TO, _in: job.ShowTitleFullPath, aid: (job.UsedAudioId_Warning1Based - 1).ToString(), _out: cut)));
                var vol = await get_bitrate_and_volume_data_video(cut); // bitrate, max, mean
                if (!double.TryParse(vol.Item2, NumberStyles.Float, CultureInfo.InvariantCulture, out var max) ||
                    !double.TryParse(vol.Item3, NumberStyles.Float, CultureInfo.InvariantCulture, out var mean))
                {
                    SetStatusBarText("", SB.left);
                    MessageBox.Show(this, $"Couldn't measure the volume of this clip.\n\n{job.ShowTitleFullPath}", "Auto volume", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                var gain = AutoVolume.SuggestGain(max, mean);
                job.VolumeChangeValue = gain; // moves the slider
                if (gain == 0)
                    job.maxVolume_meanVolume = $"({vol.Item2} | {vol.Item3}) dB";
                else
                    await UpdateVolumeValuesTextbox(job, cut, deleteTestFiles: false); // measured with the new volume, like the volume? button does
                UpdateJobsJsonFile();

                var why = AutoVolume.IsPeakLimited(max, mean) ? $" (stopped short of {AutoVolume.TargetMean} dB mean so the max stays at {AutoVolume.MaxPeak} dB or lower)" : "";
                SetStatusBarText($"Auto volume '{job.OutFileName}': slider {gain:+0.#;-0.#;0} dB, the clip was {max} | {mean} dB (max | mean){why}", SB.left);
            }
            catch (Exception ex)
            {
                SetStatusBarText("", SB.left);
                MessageBox.Show(this, $"Auto volume failed:\n\n{ex.Message}", "Auto volume", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                try { if (File.Exists(cut)) File.Delete(cut); } catch { } // still locked by a stuck ffmpeg: cleanTmp gets it later
                if (!isProcessing) job.__GetVolumeBTN = true;
            }
        }

        /// <returns>true if upload links had to be dropped (they were for the files before this volume edit)</returns>
        public async Task<bool> ExecuteVolumeEdit(AmqJob job)
        {
            var v = job.VolumeChangeValue;
            job.TryDeleteAllButVol0And(v);
            string volChg = v > 0 ? $"+{v}" : $"{v}";

            string wasDone = "";
            bool wasMp3 = false;
            bool linksDropped = false;

            if (!string.IsNullOrEmpty(job.RenderedMP3File_VOL0))
            {
                var _outPath = job.BuildFinalOutName("mp3", v);
                var outPath = $"{GetOrFixUpOutDirForThisJob(job)}\\{_outPath}";
                string _ = await Task.Run(() => RunCommandAndGetOutput("ffmpeg", volume_edit_audio(job.RenderedMP3File_VOL0, outPath, volChg)));
                if (outPath != job.RenderedMP3File && !string.IsNullOrEmpty(job.CatboxLinkMP3)) { job.CatboxLinkMP3 = null; job.__CatboxLinkMP3 = false; linksDropped = true; }
                job.RenderedMP3File = outPath;
                wasDone = outPath;
                wasMp3 = true;
            }
            if (!string.IsNullOrEmpty(job.Rendered720File_VOL0))
            {
                var _outPath = job.BuildFinalOutName("720", v);
                var outPath = $"{GetOrFixUpOutDirForThisJob(job)}\\{_outPath}";
                string _ = await Task.Run(() => RunCommandAndGetOutput("ffmpeg", volume_edit(job.Rendered720File_VOL0, outPath, volChg)));
                if (outPath != job.Rendered720File && !string.IsNullOrEmpty(job.CatboxLink720)) { job.CatboxLink720 = null; job.__CatboxLink720 = false; linksDropped = true; }
                job.Rendered720File = outPath;
                wasDone = outPath;
                wasMp3 = false;
            }
            if (!string.IsNullOrEmpty(job.Rendered480File_VOL0))
            {
                var _outPath = job.BuildFinalOutName("480", v);
                var outPath = $"{GetOrFixUpOutDirForThisJob(job)}\\{_outPath}";
                string _ = await Task.Run(() => RunCommandAndGetOutput("ffmpeg", volume_edit(job.Rendered480File_VOL0, outPath, volChg)));
                if (outPath != job.Rendered480File && !string.IsNullOrEmpty(job.CatboxLink480)) { job.CatboxLink480 = null; job.__CatboxLink480 = false; linksDropped = true; }
                job.Rendered480File = outPath;
                wasDone = outPath;
                wasMp3 = false;
            }

            if (!string.IsNullOrEmpty(wasDone))
            {
                if (!wasMp3)
                    job.maxVolume_meanVolume = await get_volume_data_db_only_video(wasDone);
                else
                    job.maxVolume_meanVolume = await get_volume_data_db_only_audio(wasDone);
            }
            return linksDropped;
        }

        // One litterbox upload at a time (single clicks and "Upload all" queue up here)
        private readonly SemaphoreSlim uploadLock = new SemaphoreSlim(1, 1);
        private bool uploadAllRunning;
        private AmqJob uploadAllJob; // the one it's at
        private string uploadAllText;

        private async void JobsBTN_Upload_Click(object sender, RoutedEventArgs e)
        {
            var btn = sender as Button;
            var job = JobsOBS[MyIdxById(MyID(btn))];

            if (job.__Uploading || btn.Style == Application.Current.Resources["JobsBTN_Uploading"])
            {
                MessageBox.Show(this, "Don't click me while in this state (yellow/uploading)");
                return;
            }
            if (btn.Style == Application.Current.Resources["JobsBTN_Uploaded"])
            {
                if (await DropExpiredLinks(job, btn)) return;
                CopyFeedback.Copy($"**{job.OutFileName}**\n{job.ShowTitle}\n<{job.CatboxLink720}>\n<{job.CatboxLink480}>\n<{job.CatboxLinkMP3}>", btn, "all links");
                return;
            }

            var error = await UploadJobFilesAsync(job);
            if (error != null)
                ShowUploadFailed(error, "Litterbox upload failed");
            else
                SetStatusBarText($"Uploaded {job.OutFileName} to litterbox. Click its upload button to copy the links.", SB.left);
        }

        static bool NeedsUploading(string renderedFile, string link) => !string.IsNullOrEmpty(renderedFile) && string.IsNullOrEmpty(link);

        /// <summary>A finished job with at least one rendered file (that still exists) without a link, and not being uploaded already</summary>
        private static bool JobNeedsUpload(AmqJob job) =>
            !job.__Uploading && job.__UploadToCatboxAllBTN
            && ((NeedsUploading(job.Rendered720File, job.CatboxLink720) && File.Exists(job.Rendered720File))
             || (NeedsUploading(job.Rendered480File, job.CatboxLink480) && File.Exists(job.Rendered480File))
             || (NeedsUploading(job.RenderedMP3File, job.CatboxLinkMP3) && File.Exists(job.RenderedMP3File)));

        /// <summary>Yellow (queued/uploading) or back to whatever the job's links say</summary>
        private void SetJobUploading(AmqJob job, bool uploading)
        {
            job.__Uploading = uploading;
            job.__UploadToCatboxAllBTN = !uploading;
            RefreshUploadButton(job);
        }

        /// <summary>The list is virtualized, so a job scrolled out of view has no button right now (UPLButton_Loaded styles it once it shows up again)</summary>
        private void RefreshUploadButton(AmqJob job)
        {
            var container = JobsLV.ItemContainerGenerator.ContainerFromItem(job) as DependencyObject;
            var btn = container == null ? null : FindVisualDescendant<Button>(container, b => (b.Tag as string) == "upload");
            if (btn == null) return;

            string style;
            if (job.__Uploading) style = "JobsBTN_Uploading";
            else
            {
                bool allUploaded = (string.IsNullOrEmpty(job.Rendered720File) || !string.IsNullOrEmpty(job.CatboxLink720))
                    && (string.IsNullOrEmpty(job.Rendered480File) || !string.IsNullOrEmpty(job.CatboxLink480))
                    && (string.IsNullOrEmpty(job.RenderedMP3File) || !string.IsNullOrEmpty(job.CatboxLinkMP3));
                bool anyRendered = !string.IsNullOrEmpty(job.Rendered720File) || !string.IsNullOrEmpty(job.Rendered480File) || !string.IsNullOrEmpty(job.RenderedMP3File);
                style = allUploaded && anyRendered ? "JobsBTN_Uploaded" : "JobsBTN_Upload";
            }
            btn.Style = Application.Current.Resources[style] as Style;
        }

        public static T FindVisualDescendant<T>(DependencyObject root, Func<T, bool> match) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is T found && match(found)) return found;
                if (FindVisualDescendant(child, match) is T deeper) return deeper;
            }
            return null;
        }

        /// <summary>
        /// Uploads every rendered file of the job that has no link yet, one file after the other. Stops at the first
        /// file that fails. Doesn't show anything itself.
        /// </summary>
        /// <returns>null if everything got uploaded, otherwise why it failed (and which file)</returns>
        private async Task<string> UploadJobFilesAsync(AmqJob job)
        {
            SetJobUploading(job, true);
            try
            {
                await uploadLock.WaitAsync();
                try
                {
                    var files = new[] { job.Rendered720File, job.Rendered480File, job.RenderedMP3File };
                    var links = new[] { job.CatboxLink720, job.CatboxLink480, job.CatboxLinkMP3 };
                    long before = 0; // of the files that are done already
                    job.UploadProgress.Start(files.Where((f, i) => NeedsUploading(f, links[i]) && File.Exists(f)).Sum(f => new FileInfo(f).Length));
                    ShowUploadProgress(job, 0);
                    for (int i = 0; i < files.Length; i++)
                    {
                        if (!NeedsUploading(files[i], links[i])) continue;
                        if (!File.Exists(files[i])) return $"This file does not exist anymore:\n{files[i]}";

                        long done = before;
                        before += new FileInfo(files[i]).Length;
                        var (ok, text) = await Litterbox.UploadAsync(files[i], new Progress<long>(sent => ShowUploadProgress(job, done + sent)));
                        if (!ok) return $"{text}\n\nFailed to upload: {files[i]}";

                        if (i == 0) { job.CatboxLink720 = text; job.__CatboxLink720 = true; }
                        if (i == 1) { job.CatboxLink480 = text; job.__CatboxLink480 = true; }
                        if (i == 2) { job.CatboxLinkMP3 = text; job.__CatboxLinkMP3 = true; }
                        UpdateJobsJsonFile();
                    }
                    return null;
                }
                finally
                {
                    uploadLock.Release();
                }
            }
            catch (Exception ex)
            {
                return $"Something went wrong when uploading to litterbox: {ex.Message}";
            }
            finally
            {
                job.UploadProgress.Stop();
                SetJobUploading(job, false);
                UpdateJobsJsonFile();
            }
        }

        /// <summary>On the job's button, in the status bar and on the upload all button if that started it</summary>
        private void ShowUploadProgress(AmqJob job, long sent)
        {
            if (!job.UploadProgress.Active) return;
            job.UploadProgress.Report(sent);
            SetStatusBarText($"Uploading {job.OutFileName} to litterbox: {job.UploadProgress.Details}", SB.left);
            if (job == uploadAllJob) UPLOAD_ALL_JOBS.Content = $"{uploadAllText} ({job.UploadProgress.Text})";
        }

        private void ShowUploadFailed(string reason, string title)
        {
            SetStatusBarText($"{title}: {reason.Split('\n')[0]}", SB.left);
            // make sure the box can't end up hidden behind another window
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
            MessageBox.Show(this, reason, title, MessageBoxButton.OK, MessageBoxImage.Error);
        }

        /// <summary>
        /// "Upload all (not uploaded) to litterbox": every finished job that isn't (fully) uploaded yet, one after the other.
        /// Jobs that are uploaded already or being uploaded are skipped. The first failure stops the rest (litterbox is
        /// most likely down then, no point in trying every job) and pops up why.
        /// </summary>
        private async Task UploadAllNotUploaded()
        {
            if (uploadAllRunning)
            {
                MessageBox.Show(this, "Already uploading everything, wait until it's done.", "Upload all", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var todo = JobsOBS.Where(JobNeedsUpload).ToList();
            if (todo.Count == 0)
            {
                MessageBox.Show(this, "Nothing to upload: every rendered job is uploaded already (or being uploaded right now).", "Upload all", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            uploadAllRunning = true;
            var originalContent = UPLOAD_ALL_JOBS.Content;
            UPLOAD_ALL_JOBS.IsEnabled = false;
            foreach (var j in todo) SetJobUploading(j, true); // all of them go yellow right away, like clicking each upload button
            int uploaded = 0;
            try
            {
                for (int k = 0; k < todo.Count; k++)
                {
                    var job = todo[k];
                    uploadAllJob = job;
                    uploadAllText = $"Uploading {k + 1}/{todo.Count}";
                    UPLOAD_ALL_JOBS.Content = uploadAllText;
                    if (!JobsOBS.Contains(job)) { job.__Uploading = false; continue; } // removed from the list meanwhile

                    var error = await UploadJobFilesAsync(job);
                    if (error != null)
                    {
                        // don't try the rest, their buttons go back to normal
                        for (int r = k + 1; r < todo.Count; r++) SetJobUploading(todo[r], false);
                        string done = uploaded == 0 ? "Nothing was uploaded" : $"{uploaded} of {todo.Count} jobs were uploaded";
                        ShowUploadFailed($"Upload all stopped at \"{job.OutFileName}\". {done}, the other {todo.Count - k - 1} job(s) were not tried.\n\n{error}", "Litterbox upload failed");
                        return;
                    }
                    uploaded++;
                }
                SetStatusBarText($"Uploaded {uploaded} job(s) to litterbox. Click a job's upload button to copy its links.", SB.left);
            }
            finally
            {
                uploadAllJob = null;
                UPLOAD_ALL_JOBS.Content = originalContent;
                UPLOAD_ALL_JOBS.IsEnabled = true;
                uploadAllRunning = false;
            }
        }

        private async void JobsBTN_VolumeEdit_Click(object sender, MouseButtonEventArgs e)
        {
            var job = JobsOBS[MyIdxById(MyID(sender as Button))];
            job.__EditVolumeValueOrangeBTN = false;
            bool linksDropped = false;

            if (e.MiddleButton == MouseButtonState.Pressed)
            {
                // todo: replace audio
                linksDropped |= await ExecuteVolumeEdit(job);
            }

            if (e.LeftButton == MouseButtonState.Pressed)
            {
                linksDropped |= await ExecuteVolumeEdit(job);
            }

            if (linksDropped)
            {
                // the uploads were the old volume, so back to "not uploaded" (the copy buttons would hand out the old files)
                job.__UploadToCatboxAllBTN = true;
                var uploadBtn = FindInPanels<Button>(GetTopSPParent((sender as Button).Parent as FrameworkElement), b => (b.Tag as string) == "upload");
                if (uploadBtn != null) uploadBtn.Style = Application.Current.Resources["JobsBTN_Upload"] as Style;
                SetStatusBarText($"'{job.OutFileName}' has a new volume, its old upload links were removed. Upload it again.", SB.left);
            }

            UpdateJobsJsonFile();


            job.__EditVolumeValueOrangeBTN = true;
        }

        private void TextBlock_MouseDown_Preview7(object sender, MouseButtonEventArgs e)
        {
            var f = JobsOBS[MyIdxById(MyID(sender as TextBlock))].Rendered720File;
            if (!File.Exists(f))
            {
                MessageBox.Show(Application.Current.MainWindow, $"{f}\n\nThis file does not exist.", "Failed to load", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            if (e.MiddleButton == MouseButtonState.Pressed)
            {
                Process.Start(f);
                return;
            }

            LoadVideoIntoPlayer(f);
        }
        private void TextBlock_MouseDown_Preview4(object sender, MouseButtonEventArgs e)
        {
            var f = JobsOBS[MyIdxById(MyID(sender as TextBlock))].Rendered480File;
            if (!File.Exists(f))
            {
                MessageBox.Show(Application.Current.MainWindow, $"{f}\n\nThis file does not exist.", "Failed to load", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            if (e.MiddleButton == MouseButtonState.Pressed)
            {
                Process.Start(f);
                return;
            }

            LoadVideoIntoPlayer(f);
        }
        private void TextBlock_MouseDown_Preview3(object sender, MouseButtonEventArgs e)
        {
            var f = JobsOBS[MyIdxById(MyID(sender as TextBlock))].RenderedMP3File;
            if (!File.Exists(f))
            {
                MessageBox.Show(Application.Current.MainWindow, $"{f}\n\nThis file does not exist.", "Failed to load", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            if (e.MiddleButton == MouseButtonState.Pressed)
            {
                Process.Start(f);
                return;
            }
            LoadVideoIntoPlayer(f);
        }

        private void UPLButton_Loaded(object sender, RoutedEventArgs e)
        {
            var btn = sender as Button;
            var job = JobsOBS[MyIdxById(MyID(sender as Button))];
            if (job.__Uploading)
            {
                // scrolled back into view while queued/uploading
                btn.Style = Application.Current.Resources["JobsBTN_Uploading"] as Style;
                return;
            }
            if (!job.JobFinished) return;

            var a = new List<bool>() { !string.IsNullOrEmpty(job.Rendered720File), !string.IsNullOrEmpty(job.CatboxLink720), job.__CatboxLink720 };
            var b = new List<bool>() { !string.IsNullOrEmpty(job.Rendered480File), !string.IsNullOrEmpty(job.CatboxLink480), job.__CatboxLink480 };
            var c = new List<bool>() { !string.IsNullOrEmpty(job.RenderedMP3File), !string.IsNullOrEmpty(job.CatboxLinkMP3), job.__CatboxLinkMP3 };
            bool a1 = a.All(x => x == a.First());
            bool b1 = b.All(x => x == b.First());
            bool c1 = c.All(x => x == c.First());
            bool ddd = !string.IsNullOrEmpty(job.CatboxLink720) || !string.IsNullOrEmpty(job.CatboxLink480) || !string.IsNullOrEmpty(job.CatboxLinkMP3);
            if ((a1 == true && b1 == true && c1 == true) || ddd)
            {
                btn.Style = Application.Current.Resources["JobsBTN_Uploaded"] as Style;
                job.__UploadToCatboxAllBTN = true;
            }
        }

        #endregion

        private void TextBlockSLID_Loaded(object sender, RoutedEventArgs e)
        {
            var job = JobsOBS[MyIdxById(MyID(sender as TextBlock))];
            double val = job.VolumeChangeValue;
            var txt = $"{val}dB";
            if (val >= 0) txt = "+" + txt;
            (sender as TextBlock).Text = txt;
        }

        private void CheckBox_Tick(object sender, RoutedEventArgs e)
        {
            UpdateJobsJsonFile();
        }
    }

}


