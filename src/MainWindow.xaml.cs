using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using HolyDeveloper.Core;
using HolyDeveloper.UI;
using Microsoft.Win32;

namespace HolyDeveloper
{
    public partial class MainWindow : Window
    {
        public const string AppVersion = "2.1";
        readonly ObservableCollection<Toast> toasts = new ObservableCollection<Toast>();
        readonly ConcurrentQueue<string> pendingLog = new ConcurrentQueue<string>();
        readonly DispatcherTimer logTimer;
        readonly string profileArg;
        string currentPage = "apps";
        bool closingConfirmed;

        public MainWindow(string profileArg)
        {
            this.profileArg = profileArg;
            InitializeComponent();
            VersionText.Text = "v" + AppVersion;
            ToastList.ItemsSource = toasts;
            ApplyBackdrop(false);

            InitApps();
            InitTweaksAndDev();
            InitQueue();
            InitUninstall();

            logTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(200) };
            logTimer.Tick += (s, e) => FlushLog();
            logTimer.Start();
            Logger.Line += l => pendingLog.Enqueue(l);

            SourceInitialized += (s, e) => ApplyBackdrop(Glass.Apply(this));
            StateChanged += (s, e) => FitMaximized();
            Loaded += OnLoaded;
            Drop += OnDrop;
            PreviewKeyDown += OnKey;
        }

        // Look

        void ApplyBackdrop(bool acrylic)
        {
            // Over acrylic the tint is see-through; without it (Windows 10) the same colors are solid.
            byte a = acrylic ? (byte)0xC8 : (byte)0xFF;
            var g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
            g.GradientStops.Add(new GradientStop(Color.FromArgb(a, 0x22, 0x18, 0x1F), 0));
            g.GradientStops.Add(new GradientStop(Color.FromArgb(a, 0x15, 0x11, 0x17), 0.55));
            g.GradientStops.Add(new GradientStop(Color.FromArgb(a, 0x10, 0x0E, 0x14), 1));
            g.Freeze();
            Backdrop.Background = g;
        }

        void FitMaximized()
        {
            if (WindowState == WindowState.Maximized)
            {
                var t = SystemParameters.WindowResizeBorderThickness;
                Root.Margin = new Thickness(t.Left + 4, t.Top + 4, t.Right + 4, t.Bottom + 4);
            }
            else Root.Margin = new Thickness(0);
        }

        // Startup

        async void OnLoaded(object sender, RoutedEventArgs e)
        {
            Logger.Write($"Holy Developer {AppVersion} started · Windows build {Env.WindowsBuild} · {(Env.IsAdmin ? "running as administrator" : "NOT running as administrator")}");
            if (Env.IsAdmin)
            {
                AdminText.Text = "Administrator";
                AdminChip.ToolTip = "Running with admin rights: installs won't stop to ask for permission.";
            }
            else
            {
                AdminText.Text = "Limited mode";
                AdminGlyph.Foreground = (Brush)FindResource("Warn");
                AdminGlyph.Text = "\uE7BA";
                AdminChip.ToolTip = "Not running as administrator. Some installers will ask for permission, and tweaks that change system settings may fail.";
            }

            // Clear leftovers from earlier runs: stuck installers and downloaded setup files.
            _ = Task.Run(() =>
            {
                try
                {
                    Cleanup.KillOrphanInstallers(s => Logger.Write(s));
                    if (!Cleanup.WingetIsRunning())
                    {
                        var freed = Cleanup.All();
                        if (freed > 0) Logger.Write("Cleaned up " + Env.Bytes(freed) + " of leftover installer files from earlier runs.");
                    }
                }
                catch (Exception ex) { Logger.Write("Startup cleanup skipped: " + ex.Message); }
            });

            // Load a profile from the command line, or from HolyDeveloper.profile.json next to the exe.
            // HolyBone.profile.json is the file name used by builds released before the rename.
            try
            {
                var path = profileArg;
                if (path == null)
                {
                    var exeDir = Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName);
                    foreach (var file in new[] { "HolyDeveloper.profile.json", "HolyBone.profile.json" })
                    {
                        var candidate = Path.Combine(exeDir, file);
                        if (File.Exists(candidate)) { path = candidate; break; }
                    }
                }
                if (path != null && File.Exists(path)) LoadProfile(path);
            }
            catch (Exception ex) { Logger.Write("Couldn't auto-load the profile: " + ex.Message); }

            if (!await Winget.IsAvailable())
            {
                Logger.Write("winget was not found. It will be installed automatically when you press Start.");
                ShowToast("winget (Windows Package Manager) is missing. Holy Developer will install it when you press Start.", ToastKind.Warn);
            }
            await RefreshInstalled();
        }

        void OnKey(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape && DialogLayer.Visibility == Visibility.Visible) { CloseDialog(false); e.Handled = true; return; }
            if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
            {
                if (currentPage == "apps") { AppSearch.Focus(); AppSearch.SelectAll(); }
                else if (currentPage == "uninstall") { UninstallSearch.Focus(); UninstallSearch.SelectAll(); }
                e.Handled = true;
            }
        }

        // Navigation

        void Nav_Checked(object sender, RoutedEventArgs e)
        {
            if (!IsInitialized || !(sender is RadioButton rb)) return;
            ShowPage((string)rb.Tag);
        }

        public void ShowPage(string page)
        {
            currentPage = page;
            PageApps.Visibility = page == "apps" ? Visibility.Visible : Visibility.Collapsed;
            PageTweaks.Visibility = page == "tweaks" ? Visibility.Visible : Visibility.Collapsed;
            PageDev.Visibility = page == "dev" ? Visibility.Visible : Visibility.Collapsed;
            PageUninstall.Visibility = page == "uninstall" ? Visibility.Visible : Visibility.Collapsed;
            PageProgress.Visibility = page == "progress" ? Visibility.Visible : Visibility.Collapsed;
            var nav = page == "apps" ? NavApps : page == "tweaks" ? NavTweaks : page == "dev" ? NavDev : page == "uninstall" ? NavUninstall : NavProgress;
            if (nav.IsChecked != true) nav.IsChecked = true;
            if (page == "uninstall") EnsureUninstallLoaded();
            if (page == "progress") LogBox.ScrollToEnd();
        }

        // Log

        void FlushLog()
        {
            if (pendingLog.IsEmpty) return;
            var sb = new System.Text.StringBuilder();
            while (pendingLog.TryDequeue(out var l)) sb.Append(l).Append('\n');
            bool atEnd = LogBox.VerticalOffset + LogBox.ViewportHeight >= LogBox.ExtentHeight - 30;
            LogBox.AppendText(sb.ToString());
            if (LogBox.Text.Length > 300000) LogBox.Text = LogBox.Text.Substring(LogBox.Text.Length - 200000);
            if (atEnd) LogBox.ScrollToEnd();
        }

        void CopyLog_Click(object sender, RoutedEventArgs e)
        {
            try { Clipboard.SetText(LogBox.Text); ShowToast("Log copied.", ToastKind.Ok); } catch { }
        }

        void OpenLog_Click(object sender, RoutedEventArgs e)
        {
            try { if (Logger.FilePath != null) Process.Start(new ProcessStartInfo("notepad.exe", Env.Q(Logger.FilePath)) { UseShellExecute = true }); } catch { }
        }

        async void CleanTemp_Click(object sender, RoutedEventArgs e)
        {
            if (running) { ShowToast("Wait until the queue finishes, then clean up.", ToastKind.Warn); return; }
            var freed = await Task.Run(() => { Cleanup.KillOrphanInstallers(s => Logger.Write(s)); return Cleanup.WingetIsRunning() ? -1 : Cleanup.All(); });
            if (freed < 0) ShowToast("winget is busy in another window; try again later.", ToastKind.Warn);
            else { Logger.Write("Manual cleanup freed " + Env.Bytes(freed) + "."); ShowToast(freed > 0 ? "Freed " + Env.Bytes(freed) + " of temp files." : "Already clean. Nothing to delete.", ToastKind.Ok); }
        }

        // Toasts & dialogs

        public enum ToastKind { Info, Ok, Warn, Error }

        public void ShowToast(string text, ToastKind kind = ToastKind.Info)
        {
            var t = new Toast
            {
                Text = text,
                Glyph = kind == ToastKind.Ok ? "\uE73E" : kind == ToastKind.Warn ? "\uE7BA" : kind == ToastKind.Error ? "\uE783" : "\uE946",
                Brush = (Brush)FindResource(kind == ToastKind.Ok ? "Success" : kind == ToastKind.Warn ? "Warn" : kind == ToastKind.Error ? "Danger" : "Accent"),
            };
            toasts.Add(t);
            while (toasts.Count > 4) toasts.RemoveAt(0);
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(kind == ToastKind.Error || kind == ToastKind.Warn ? 7 : 4.5) };
            timer.Tick += (s, e) => { timer.Stop(); toasts.Remove(t); };
            timer.Start();
        }

        public void ShowError(string message) => ShowToast("Something went wrong: " + message + " (details in the log)", ToastKind.Error);

        TaskCompletionSource<bool> dialogTcs;

        Task<bool> Confirm(string title, string text, string ok, string cancel = "Cancel", bool danger = false, IEnumerable<string> items = null)
        {
            dialogTcs?.TrySetResult(false);
            DialogTitle.Text = title;
            DialogText.Text = text ?? "";
            DialogText.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
            DialogOk.Content = ok;
            DialogOk.Style = (Style)FindResource(danger ? "DangerPill" : "AccentPill");
            DialogCancel.Content = cancel;
            DialogCancel.Visibility = cancel == null ? Visibility.Collapsed : Visibility.Visible;
            var list = items?.ToList();
            DialogList.ItemsSource = list;
            DialogList.Visibility = list != null && list.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            DialogLayer.Visibility = Visibility.Visible;
            DialogOk.Focus();
            dialogTcs = new TaskCompletionSource<bool>();
            return dialogTcs.Task;
        }

        void CloseDialog(bool result)
        {
            DialogLayer.Visibility = Visibility.Collapsed;
            var t = dialogTcs; dialogTcs = null;
            t?.TrySetResult(result);
        }

        void DialogOk_Click(object sender, RoutedEventArgs e) => CloseDialog(true);
        void DialogCancel_Click(object sender, RoutedEventArgs e) { if (DialogLayer.Visibility == Visibility.Visible) CloseDialog(false); }

        // Profiles

        void OpenProfile_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog { Filter = "Holy Developer profile (*.json)|*.json|All files|*.*", Title = "Open a Holy Developer profile" };
            if (dlg.ShowDialog(this) == true) LoadProfile(dlg.FileName);
        }

        void SaveProfile_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new SaveFileDialog { Filter = "Holy Developer profile (*.json)|*.json", FileName = "HolyDeveloper.profile.json", Title = "Save your picks" };
            if (dlg.ShowDialog(this) != true) return;
            try
            {
                CollectProfile().Save(dlg.FileName);
                ShowToast("Profile saved. Put it next to HolyDeveloper.exe and it loads automatically.", ToastKind.Ok);
                Logger.Write("Profile saved: " + dlg.FileName);
            }
            catch (Exception ex) { ShowToast("Couldn't save: " + ex.Message, ToastKind.Error); }
        }

        void OnDrop(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            var file = ((string[])e.Data.GetData(DataFormats.FileDrop)).FirstOrDefault(f => f.EndsWith(".json", StringComparison.OrdinalIgnoreCase));
            if (file != null) LoadProfile(file);
        }

        ProfileData CollectProfile()
        {
            var p = new ProfileData
            {
                Apps = apps.Where(a => a.IsSelected).Select(a => new ProfileApp
                {
                    Name = a.Name,
                    Id = a.SelectedVersion?.Id ?? a.Def.DefaultId,
                    Version = a.SelectedVersion?.Version,
                }).ToList(),
                Tweaks = tweaks.Where(t => t.IsOn).Select(t => t.Tweak.Key).ToList(),
                RestorePoint = RestoreSwitch.IsChecked == true,
                GitEnabled = GitSwitch.IsChecked == true, GitName = GitName.Text, GitEmail = GitEmail.Text, GitDefaults = GitDefaults.IsChecked == true,
                SshEnabled = SshSwitch.IsChecked == true,
                VsCodeEnabled = VsSwitch.IsChecked == true, VsCodeExtensions = exts.Where(x => x.IsOn).Select(x => x.Id).ToList(),
                NpmEnabled = NpmSwitch.IsChecked == true, NpmPackages = NpmBox.Text,
                PipEnabled = PipSwitch.IsChecked == true, PipPackages = PipBox.Text,
            };
            return p;
        }

        void LoadProfile(string path)
        {
            ProfileData p;
            try { p = ProfileData.Load(path); }
            catch (Exception ex) { ShowToast("That file isn't a valid Holy Developer profile: " + ex.Message, ToastKind.Error); return; }
            if (p == null) return;

            foreach (var a in apps) a.IsSelected = false;
            int found = 0; var missing = new List<string>();
            foreach (var pa in p.Apps ?? new List<ProfileApp>())
            {
                var a = apps.FirstOrDefault(x => pa.Id != null && x.Def.Ids.Contains(pa.Id, StringComparer.OrdinalIgnoreCase))
                        ?? apps.FirstOrDefault(x => string.Equals(x.Name, pa.Name, StringComparison.OrdinalIgnoreCase));
                if (a == null) { missing.Add(pa.Name ?? pa.Id); continue; }
                a.IsSelected = true; found++;
                if (!string.IsNullOrWhiteSpace(pa.Version))
                {
                    var id = pa.Id != null && a.Def.Ids.Contains(pa.Id, StringComparer.OrdinalIgnoreCase) ? pa.Id : a.Def.DefaultId;
                    var v = a.Versions.FirstOrDefault(x => x.Version == pa.Version && x.Id == id);
                    if (v == null) { v = new VersionItem { Id = id, Version = pa.Version, Display = pa.Version }; a.Versions.Insert(1, v); }
                    a.SelectedVersion = v;
                }
                else a.SelectedVersion = a.Latest;
            }
            var keys = new HashSet<string>(p.Tweaks ?? new List<string>());
            foreach (var t in tweaks) t.IsOn = keys.Contains(t.Tweak.Key);
            RestoreSwitch.IsChecked = p.RestorePoint;
            GitSwitch.IsChecked = p.GitEnabled; GitName.Text = p.GitName ?? ""; GitEmail.Text = p.GitEmail ?? ""; GitDefaults.IsChecked = p.GitDefaults;
            SshSwitch.IsChecked = p.SshEnabled;
            VsSwitch.IsChecked = p.VsCodeEnabled;
            if (p.VsCodeExtensions != null && p.VsCodeExtensions.Count > 0)
            {
                var ext = new HashSet<string>(p.VsCodeExtensions, StringComparer.OrdinalIgnoreCase);
                foreach (var x in exts) x.IsOn = ext.Contains(x.Id);
            }
            NpmSwitch.IsChecked = p.NpmEnabled; if (!string.IsNullOrWhiteSpace(p.NpmPackages)) NpmBox.Text = p.NpmPackages;
            PipSwitch.IsChecked = p.PipEnabled; if (!string.IsNullOrWhiteSpace(p.PipPackages)) PipBox.Text = p.PipPackages;

            UpdateSummary();
            UpdateCategoryCounts();
            Logger.Write($"Profile loaded: {path} ({found} apps, {keys.Count} tweaks)" + (missing.Count > 0 ? " · not in the catalog: " + string.Join(", ", missing) : ""));
            ShowToast($"Profile loaded: {found} apps, {keys.Count} tweaks." + (missing.Count > 0 ? $" {missing.Count} unknown entries skipped." : ""), ToastKind.Ok);
        }

        // Closing

        protected override async void OnClosing(CancelEventArgs e)
        {
            if (running && !closingConfirmed)
            {
                e.Cancel = true;
                if (!await Confirm("Stop and exit?", "Something is still installing. Holy Developer will stop it, clean up the downloads, then close.", "Stop and exit", "Keep going", danger: true)) return;
                closingConfirmed = true;
                StopAll();
                var waited = Stopwatch.StartNew();
                while (running && waited.Elapsed < TimeSpan.FromSeconds(20)) await Task.Delay(200);
                Close();
                return;
            }
            Logger.Write("Closed.");
            base.OnClosing(e);
        }

        protected override void OnClosed(EventArgs e)
        {
            // Nothing we started may outlive the window: quick queries (version lists, installed check) included.
            try { ProcessRunner.KillAll(); } catch { }
            try { if (!Cleanup.WingetIsRunning()) Cleanup.All(); } catch { }
            base.OnClosed(e);
        }
    }
}
