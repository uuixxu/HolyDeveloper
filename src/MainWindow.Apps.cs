using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using HolyDeveloper.Core;
using HolyDeveloper.UI;

namespace HolyDeveloper
{
    public partial class MainWindow
    {
        readonly ObservableCollection<AppItem> apps = new ObservableCollection<AppItem>();
        readonly ObservableCollection<CategoryItem> categories = new ObservableCollection<CategoryItem>();
        readonly ObservableCollection<TweakItem> tweaks = new ObservableCollection<TweakItem>();
        readonly ObservableCollection<ExtItem> exts = new ObservableCollection<ExtItem>();
        string category = "All";
        string search = "";
        bool installedRefreshing;

        void InitApps()
        {
            foreach (var d in Catalog.Apps) apps.Add(new AppItem(d));
            Tiles.ItemsSource = apps;

            categories.Add(new CategoryItem { Key = "All", Label = "All apps" });
            categories.Add(new CategoryItem { Key = "Selected", Label = "Selected" });
            categories.Add(new CategoryItem { Key = "Installed", Label = "Installed" });
            foreach (var c in Catalog.Categories) categories.Add(new CategoryItem { Key = c, Label = c });
            CategoryList.ItemsSource = categories;
            CategoryList.SelectedIndex = 0;

            foreach (var preset in Catalog.Presets)
            {
                var b = new Button { Style = (Style)FindResource("Pill"), Padding = new Thickness(13, 6, 13, 6), Margin = new Thickness(0, 0, 8, 0), FontSize = 12.5, Tag = preset.Key };
                b.Content = preset.Key;
                b.ToolTip = "Adds: " + string.Join(", ", preset.Value);
                b.Click += Preset_Click;
                PresetPanel.Children.Add(b);
            }

            AppItem.SelectionChanged += a =>
            {
                UpdateSummary();
                UpdateCategoryCounts();
                if (category == "Selected") ApplyFilter();
            };
            UpdateCategoryCounts();
        }

        void InitTweaksAndDev()
        {
            foreach (var t in Tweaks.All) tweaks.Add(new TweakItem(t));
            TweakList.ItemsSource = tweaks;
            TweakItem.Changed += UpdateSummary;

            foreach (var x in DevSetup.VsCodeExtensions)
                exts.Add(new ExtItem { Id = x[0], Name = x[1], IsOn = DevSetup.DefaultExtensions.Contains(x[0]) });
            ExtList.ItemsSource = exts;

            // Pre-fill Git identity from an existing config if there is one.
            _ = Task.Run(async () =>
            {
                try
                {
                    Env.RefreshPath();
                    if (Env.Which("git.exe") == null) return;
                    var name = (await ProcessRunner.Capture("git", "config --global user.name", TimeSpan.FromSeconds(10))).Trim();
                    var email = (await ProcessRunner.Capture("git", "config --global user.email", TimeSpan.FromSeconds(10))).Trim();
                    await Dispatcher.InvokeAsync(() =>
                    {
                        if (GitName.Text.Length == 0 && name.Length > 0 && !name.Contains("\n")) GitName.Text = name;
                        if (GitEmail.Text.Length == 0 && email.Length > 0 && !email.Contains("\n")) GitEmail.Text = email;
                    });
                }
                catch { }
            });
        }

        // Filtering

        void Category_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (CategoryList.SelectedItem is CategoryItem c)
            {
                category = c.Key;
                AppsTitle.Text = c.Label;
                ApplyFilter();
                TilesScroll?.ScrollToTop();
            }
        }

        void AppSearch_Changed(object sender, TextChangedEventArgs e)
        {
            search = AppSearch.Text.Trim().ToLowerInvariant();
            if (search.Length > 0 && category != "All" && CategoryList.SelectedIndex != 0)
            {
                CategoryList.SelectedIndex = 0; // search everything
                return;
            }
            ApplyFilter();
        }

        void ApplyFilter()
        {
            var terms = search.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            int shown = 0;
            foreach (var a in apps)
            {
                bool ok = category == "All" || (category == "Selected" ? a.IsSelected : category == "Installed" ? a.IsInstalled : a.Category == category);
                if (ok && terms.Length > 0) ok = terms.All(t => a.SearchText.Contains(t));
                a.IsVisible = ok;
                if (ok) shown++;
            }
            AppsEmpty.Visibility = shown == 0 ? Visibility.Visible : Visibility.Collapsed;
            AppsEmptyText.Text = category == "Selected" ? "Tick some apps and they show up here." :
                                 category == "Installed" ? (installedRefreshing ? "Checking which apps are installed…" : "None of the apps in the list are installed yet.") :
                                 "Try another search or category.";
        }

        void UpdateCategoryCounts()
        {
            foreach (var c in categories)
                c.Count = c.Key == "All" ? apps.Count : c.Key == "Selected" ? apps.Count(a => a.IsSelected) :
                          c.Key == "Installed" ? apps.Count(a => a.IsInstalled) : apps.Count(a => a.Category == c.Key);
        }

        void Preset_Click(object sender, RoutedEventArgs e)
        {
            var key = (string)((Button)sender).Tag;
            int added = 0;
            foreach (var name in Catalog.Presets[key])
            {
                var a = apps.FirstOrDefault(x => x.Name == name);
                if (a != null && !a.IsSelected) { a.IsSelected = true; added++; }
            }
            ShowToast(added > 0 ? $"{key}: added {added} apps." : $"{key}: those apps are already selected.", ToastKind.Ok);
        }

        void ClearApps_Click(object sender, RoutedEventArgs e)
        {
            foreach (var a in apps) a.IsSelected = false;
        }

        // Tiles

        // Cards stretch so each row fills the width exactly (no ragged gap on the right).
        void TilesScroll_SizeChanged(object sender, SizeChangedEventArgs e) => FitColumns(TilesScroll.ActualWidth - 16, 250, "TileWidth");
        void TweakScroll_SizeChanged(object sender, SizeChangedEventArgs e) => FitColumns(((FrameworkElement)sender).ActualWidth - 16, 380, "TweakWidth");

        void FitColumns(double available, double min, string key)
        {
            if (available <= min) return;
            const double gap = 12;
            int cols = Math.Max(1, (int)(available / (min + gap)));
            double w = Math.Floor(available / cols - gap);   // every card carries a right margin of `gap`
            if (!(Resources[key] is double old) || Math.Abs(old - w) > 0.5) Resources[key] = w;
        }

        static bool IsInside<T>(DependencyObject d) where T : DependencyObject
        {
            while (d != null)
            {
                if (d is T) return true;
                d = d is Visual || d is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            }
            return false;
        }

        void Tile_Click(object sender, MouseButtonEventArgs e)
        {
            var src = e.OriginalSource as DependencyObject;
            if (IsInside<ComboBox>(src) || IsInside<ButtonBase>(src) || IsInside<Popup>(src)) return;
            if (((FrameworkElement)sender).DataContext is AppItem a) a.IsSelected = !a.IsSelected;
        }

        async void Version_DropDownOpened(object sender, EventArgs e)
        {
            if (((FrameworkElement)sender).DataContext is AppItem a) await LoadVersions(a);
        }

        async Task LoadVersions(AppItem a)
        {
            if (a.VersionsLoaded || a.VersionsLoading || !a.Def.CanListVersions) return;
            a.VersionsLoading = true;
            var placeholder = new VersionItem { Display = "Loading versions…", IsPlaceholder = true };
            a.Versions.Add(placeholder);
            try
            {
                var list = await Winget.GetVersionItems(a.Def);
                a.Versions.Remove(placeholder);
                if (list.Count == 0)
                {
                    a.Versions.Add(new VersionItem { Display = "Couldn't load versions (check internet)", IsPlaceholder = true });
                    return;
                }
                foreach (var v in list)
                    if (!a.Versions.Any(x => x.Version == v.Version && x.Id == v.Id)) a.Versions.Add(v);
                a.VersionsLoaded = true;
            }
            catch (Exception ex)
            {
                a.Versions.Remove(placeholder);
                Logger.Write($"Couldn't list versions of {a.Name}: {ex.Message}");
            }
            finally
            {
                a.VersionsLoading = false;
                if (!a.VersionsLoaded)
                {
                    // Clear the placeholder so the next open tries again.
                    foreach (var p in a.Versions.Where(x => x.IsPlaceholder).ToList())
                        if (p.Display.StartsWith("Loading")) a.Versions.Remove(p);
                    _ = Task.Delay(4000).ContinueWith(_ => Dispatcher.Invoke(() =>
                    {
                        foreach (var p in a.Versions.Where(x => x.IsPlaceholder).ToList()) a.Versions.Remove(p);
                    }));
                }
            }
        }

        async void RefreshInstalled_Click(object sender, RoutedEventArgs e) => await RefreshInstalled();

        async Task RefreshInstalled()
        {
            if (installedRefreshing) return;
            installedRefreshing = true;
            InstalledStatus.Text = "Checking installed apps…";
            try
            {
                var map = await Winget.GetInstalled();
                foreach (var a in apps)
                {
                    string id = null, ver = null;
                    foreach (var candidate in a.Def.Ids)
                        if (map.TryGetValue(candidate, out var v)) { id = candidate; ver = v; break; }
                    a.InstalledId = id;
                    a.InstalledVersion = ver;
                }
                int n = apps.Count(a => a.IsInstalled);
                InstalledStatus.Text = map.Count == 0 ? "Couldn't check installed apps" : $"{n} installed";
            }
            catch (Exception ex)
            {
                InstalledStatus.Text = "Couldn't check installed apps";
                Logger.Write("Installed check failed: " + ex.Message);
            }
            finally
            {
                installedRefreshing = false;
                UpdateCategoryCounts();
                if (category == "Installed") ApplyFilter();
            }
        }

        async void TileUninstall_Click(object sender, RoutedEventArgs e)
        {
            if (!(((FrameworkElement)sender).DataContext is AppItem a) || a.InstalledId == null) return;
            if (!await Confirm($"Uninstall {a.Name}?", $"Holy Developer will remove {a.Name} ({a.InstalledText.Replace("Installed · ", "version ")}) silently.", "Uninstall", danger: true)) return;
            var id = a.InstalledId; var name = a.Name;
            Enqueue(new[]
            {
                new JobItem
                {
                    Key = "uninstall:" + id, Title = "Uninstall " + name, Kind = "Uninstall", App = a,
                    Work = ctx => Winget.Uninstall(id, name, ctx),
                }
            });
        }

        // Tweaks & dev

        void TweakCard_Click(object sender, MouseButtonEventArgs e)
        {
            if (IsInside<ToggleButton>(e.OriginalSource as DependencyObject)) return;
            if (((FrameworkElement)sender).DataContext is TweakItem t) t.IsOn = !t.IsOn;
        }

        void TweaksRecommended_Click(object sender, RoutedEventArgs e) { foreach (var t in tweaks) t.IsOn = t.Recommended; }
        void TweaksClear_Click(object sender, RoutedEventArgs e) { foreach (var t in tweaks) t.IsOn = false; }
        void Dev_Changed(object sender, RoutedEventArgs e) { if (IsInitialized) UpdateSummary(); }

        int DevTaskCount() =>
            (GitSwitch.IsChecked == true ? 1 : 0) + (SshSwitch.IsChecked == true ? 1 : 0) + (VsSwitch.IsChecked == true ? 1 : 0) +
            (NpmSwitch.IsChecked == true ? 1 : 0) + (PipSwitch.IsChecked == true ? 1 : 0);

        void UpdateSummary()
        {
            if (SummaryTitle == null) return;
            int nApps = apps.Count(a => a.IsSelected), nTweaks = tweaks.Count(t => t.IsOn), nDev = DevTaskCount();
            var parts = new List<string>();
            if (nApps > 0) parts.Add(nApps + (nApps == 1 ? " app" : " apps"));
            if (nTweaks > 0) parts.Add(nTweaks + (nTweaks == 1 ? " tweak" : " tweaks"));
            if (nDev > 0) parts.Add(nDev + (nDev == 1 ? " dev task" : " dev tasks"));
            SummaryTitle.Text = parts.Count == 0 ? "Nothing selected yet" : string.Join("  ·  ", parts);
            SummarySub.Text = parts.Count == 0 ? "Pick apps, tweaks or dev tasks, then press Start."
                            : running ? "Press Add to queue to run these after the current tasks."
                            : "Everything runs silently, one after another. You can stop at any time.";
            StartButton.IsEnabled = parts.Count > 0;
            ClearAllButton.Visibility = parts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        void ClearAll_Click(object sender, RoutedEventArgs e)
        {
            foreach (var a in apps) a.IsSelected = false;
            foreach (var t in tweaks) t.IsOn = false;
            GitSwitch.IsChecked = SshSwitch.IsChecked = VsSwitch.IsChecked = NpmSwitch.IsChecked = PipSwitch.IsChecked = false;
            UpdateSummary();
        }
    }
}
