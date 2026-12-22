using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using HolyDeveloper.Core;
using HolyDeveloper.UI;

namespace HolyDeveloper
{
    public partial class MainWindow
    {
        readonly ObservableCollection<ProgramItem> programs = new ObservableCollection<ProgramItem>();
        readonly ObservableCollection<StoreAppItem> storeApps = new ObservableCollection<StoreAppItem>();
        ICollectionView programView, storeView;
        bool programsLoaded, storeLoaded, programsLoading, storeLoading, uninstallStale;
        string uninstallSearch = "";
        Button uninstallButton;

        void InitUninstall()
        {
            programView = CollectionViewSource.GetDefaultView(programs);
            programView.Filter = o => uninstallSearch.Length == 0 || ((ProgramItem)o).SearchText.Contains(uninstallSearch);
            ProgramList.ItemsSource = programView;
            storeView = CollectionViewSource.GetDefaultView(storeApps);
            storeView.Filter = o => uninstallSearch.Length == 0 || ((StoreAppItem)o).SearchText.Contains(uninstallSearch);
            StoreList.ItemsSource = storeView;
            ProgramItem.Changed += UpdateUninstallSummary;
            StoreAppItem.Changed += UpdateUninstallSummary;

            // The uninstall button lives in the same row as the reload button.
            uninstallButton = new Button { Style = (Style)FindResource("DangerPill"), Margin = new Thickness(10, 0, 0, 0), Name = "UninstallSelectedButton", IsEnabled = false, Padding = new Thickness(16, 7, 16, 7) };
            uninstallButton.Content = new TextBlock { Text = "Uninstall selected" };
            uninstallButton.Click += UninstallSelected_Click;
            DockPanel.SetDock(uninstallButton, Dock.Right);
            var row = (DockPanel)UninstallStatus.Parent;
            row.Children.Insert(0, uninstallButton);
        }

        bool StoreMode => SegStore.IsChecked == true;

        void EnsureUninstallLoaded()
        {
            if (StoreMode) { if (!storeLoaded || uninstallStale) _ = LoadStoreApps(); }
            else if (!programsLoaded || uninstallStale) _ = LoadPrograms();
            uninstallStale = false;
        }

        void UninstallSeg_Checked(object sender, RoutedEventArgs e)
        {
            if (!IsInitialized) return;
            ProgramList.Visibility = StoreMode ? Visibility.Collapsed : Visibility.Visible;
            StoreList.Visibility = StoreMode ? Visibility.Visible : Visibility.Collapsed;
            LeftoversCheck.Visibility = StoreMode ? Visibility.Collapsed : Visibility.Visible;
            BloatButton.Visibility = StoreMode ? Visibility.Visible : Visibility.Collapsed;
            if (StoreMode && !storeLoaded) _ = LoadStoreApps();
            if (!StoreMode && !programsLoaded) _ = LoadPrograms();
            UpdateUninstallSummary();
        }

        void ReloadUninstall_Click(object sender, RoutedEventArgs e)
        {
            if (StoreMode) _ = LoadStoreApps(); else _ = LoadPrograms();
        }

        void UninstallSearch_Changed(object sender, TextChangedEventArgs e)
        {
            uninstallSearch = UninstallSearch.Text.Trim().ToLowerInvariant();
            programView.Refresh();
            storeView.Refresh();
            UpdateUninstallSummary();
        }

        async Task LoadPrograms()
        {
            if (programsLoading) return;
            programsLoading = true;
            ShowUninstallLoading("Reading installed programs…");
            try
            {
                var list = await Task.Run(() => Uninstaller.ListPrograms());
                var keepSelected = programs.Where(p => p.IsSelected).Select(p => p.P.SubKey).ToList();
                programs.Clear();
                foreach (var p in list)
                {
                    var item = new ProgramItem(p);
                    if (keepSelected.Contains(p.SubKey)) item.IsSelected = true;
                    programs.Add(item);
                }
                programsLoaded = true;
                SegProgramsText.Text = $"Programs  {programs.Count}";
                // Icons load in the background so the list is usable right away.
                var snapshot = programs.ToList();
                _ = Task.Run(() =>
                {
                    foreach (var it in snapshot)
                    {
                        var img = IconCache.Get(it.P.IconPath);
                        if (img == null)
                        {
                            // The uninstall entry has no icon: fall back to the bundled logo of the matching catalog app.
                            var match = Catalog.Apps.Where(c => it.Name.StartsWith(c.Name, StringComparison.OrdinalIgnoreCase))
                                                    .OrderByDescending(c => c.Name.Length).FirstOrDefault();
                            if (match != null) img = IconCache.Logo(match.Name);
                        }
                        if (img != null) Dispatcher.BeginInvoke(new Action(() => it.Icon = img));
                    }
                });
            }
            catch (Exception ex) { Logger.Write("Couldn't read installed programs: " + ex.Message); }
            finally { programsLoading = false; UpdateUninstallSummary(); }
        }

        async Task LoadStoreApps()
        {
            if (storeLoading) return;
            storeLoading = true;
            ShowUninstallLoading("Reading Windows apps… (takes a few seconds)");
            try
            {
                var list = await Uninstaller.ListStoreApps();
                storeApps.Clear();
                foreach (var a in list) storeApps.Add(new StoreAppItem(a));
                storeLoaded = true;
                SegStoreText.Text = $"Windows apps  {storeApps.Count}";
                // Each package's icon is read from its manifest, off the UI thread.
                var snapshot = storeApps.ToList();
                _ = Task.Run(() =>
                {
                    foreach (var it in snapshot)
                    {
                        var img = IconCache.StoreLogo(it.A.InstallLocation);
                        if (img != null) Dispatcher.BeginInvoke(new Action(() => it.Icon = img));
                    }
                });
            }
            catch (Exception ex) { Logger.Write("Couldn't read Windows apps: " + ex.Message); }
            finally { storeLoading = false; UpdateUninstallSummary(); }
        }

        void ShowUninstallLoading(string text)
        {
            UninstallEmpty.Visibility = Visibility.Visible;
            UninstallSpinner.Visibility = Visibility.Visible;
            UninstallEmptyText.Text = text;
            UninstallStatus.Text = "";
        }

        void UpdateUninstallSummary()
        {
            if (uninstallButton == null) return;
            bool loading = StoreMode ? storeLoading : programsLoading;
            int count = StoreMode ? storeView.Cast<object>().Count() : programView.Cast<object>().Count();
            int sel = StoreMode ? storeApps.Count(a => a.IsSelected) : programs.Count(p => p.IsSelected);
            if (!loading)
            {
                UninstallEmpty.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
                UninstallSpinner.Visibility = Visibility.Collapsed;
                UninstallEmptyText.Text = uninstallSearch.Length > 0 ? "Nothing matches your search." : "Nothing to show.";
            }
            UninstallStatus.Text = loading ? "" : sel > 0 ? $"{sel} selected" : $"{count} shown";
            uninstallButton.IsEnabled = sel > 0 && !loading;
            ((TextBlock)uninstallButton.Content).Text = sel > 0 ? $"Uninstall {sel}" : "Uninstall selected";
        }

        void Row_Click(object sender, MouseButtonEventArgs e)
        {
            if (IsInside<ToggleButton>(e.OriginalSource as DependencyObject)) return;
            var dc = ((FrameworkElement)sender).DataContext;
            if (dc is ProgramItem p) p.IsSelected = !p.IsSelected;
            else if (dc is StoreAppItem s) s.IsSelected = !s.IsSelected;
        }

        void SelectBloat_Click(object sender, RoutedEventArgs e)
        {
            int n = 0;
            foreach (var a in storeApps) if (a.Recommended && !a.IsSelected) { a.IsSelected = true; n++; }
            ShowToast(n > 0 ? $"Selected {n} preinstalled apps most people never use. Review the list, then press Uninstall." : "No bloatware found. Nice and clean.", ToastKind.Ok);
        }

        async void UninstallSelected_Click(object sender, RoutedEventArgs e)
        {
            if (StoreMode)
            {
                var sel = storeApps.Where(a => a.IsSelected).ToList();
                if (sel.Count == 0) return;
                if (!await Confirm($"Remove {sel.Count} Windows app{(sel.Count == 1 ? "" : "s")}?",
                    "They're removed for your account. You can reinstall any of them from the Microsoft Store later.", "Remove", danger: true, items: sel.Select(a => a.Name))) return;
                Enqueue(sel.Select(a =>
                {
                    var item = a;
                    return new JobItem
                    {
                        Key = "store:" + item.A.FullName, Title = "Remove " + item.Name, Kind = "Remove", Icon = item.Icon,
                        Work = ctx => Uninstaller.RemoveStoreApp(item.A, ctx),
                        AfterDone = r => { if (r.Outcome == Outcome.Done) storeApps.Remove(item); else item.IsSelected = false; },
                    };
                }).ToList());
            }
            else
            {
                var sel = programs.Where(p => p.IsSelected).ToList();
                if (sel.Count == 0) return;
                bool leftovers = LeftoversCheck.IsChecked == true;
                if (!await Confirm($"Uninstall {sel.Count} program{(sel.Count == 1 ? "" : "s")}?",
                    "Each one is removed silently when possible. If a program insists on its own uninstall window, Holy Developer opens it for you." +
                    (leftovers ? " Leftover app folders are deleted afterwards." : ""), "Uninstall", danger: true, items: sel.Select(p => p.Name))) return;
                Enqueue(sel.Select(p =>
                {
                    var item = p;
                    return new JobItem
                    {
                        Key = "prog:" + item.P.SubKey, Title = "Uninstall " + item.Name, Kind = "Remove", Icon = item.Icon,
                        Work = ctx => Uninstaller.Uninstall(item.P, leftovers, ctx),
                        AfterDone = r => { if (r.Outcome == Outcome.Done || r.Outcome == Outcome.Restart) programs.Remove(item); else item.IsSelected = false; },
                    };
                }).ToList());
            }
            UpdateUninstallSummary();
        }
    }
}
