using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using HolyDeveloper.Core;
using HolyDeveloper.UI;

namespace HolyDeveloper
{
    public partial class MainWindow
    {
        readonly ObservableCollection<JobItem> jobs = new ObservableCollection<JobItem>();
        JobItem current;
        bool running, stopAll, restartNeeded, wingetReady;

        void InitQueue()
        {
            JobList.ItemsSource = jobs;
            jobs.CollectionChanged += (s, e) => UpdateQueueUi();
            UpdateQueueUi();
            UpdateSummary();
        }

        // Building jobs

        async void Start_Click(object sender, RoutedEventArgs e)
        {
            var list = BuildJobs(out var warnings);
            if (warnings.Count > 0)
            {
                if (!await Confirm("Before you start", string.Join("\n\n", warnings), "Start anyway")) return;
            }
            if (list.Count == 0) { ShowToast("Pick something first.", ToastKind.Warn); return; }
            foreach (var a in apps) a.IsSelected = false;   // they are queued now, so clear the ticks
            Enqueue(list);
        }

        List<JobItem> BuildJobs(out List<string> warnings)
        {
            warnings = new List<string>();
            var list = new List<JobItem>();
            var selected = apps.Where(a => a.IsSelected).ToList();
            var onTweaks = tweaks.Where(t => t.IsOn).ToList();

            if (selected.Count > 0 && !jobs.Any(j => j.Key == "winget" && !j.IsFinished))
                list.Add(new JobItem
                {
                    Key = "winget", Title = "Windows Package Manager", Kind = "Preparing",
                    Work = async ctx =>
                    {
                        ctx.Report("Checking winget", null, "Makes sure the package manager is ready");
                        wingetReady = await Winget.Bootstrap(ctx);
                        return wingetReady ? JobResult.Done("Ready") : JobResult.Fail("winget is missing. Update 'App Installer' from the Microsoft Store.");
                    }
                });

            if (onTweaks.Count > 0 && RestoreSwitch.IsChecked == true)
                list.Add(new JobItem
                {
                    Key = "restore", Title = "Restore point", Kind = "Safety",
                    Work = async ctx =>
                    {
                        ctx.Report("Creating a restore point", null, "Lets you undo the tweaks from System Restore");
                        await Tweaks.CreateRestorePoint(ctx.Log);
                        return JobResult.Done("Created");
                    }
                });

            foreach (var a in selected)
            {
                var app = a; var ver = a.SelectedVersion?.IsPlaceholder == true ? a.Latest : a.SelectedVersion ?? a.Latest;
                list.Add(new JobItem
                {
                    Key = "app:" + app.Def.Name, Title = app.Name + (ver.Version != null ? " " + ver.Version : ""), Kind = "Install", App = app,
                    Work = ctx =>
                    {
                        if (!wingetReady) return Task.FromResult(JobResult.Fail("Skipped: winget isn't available."));
                        return Winget.Install(app.Def, ver, ctx);
                    }
                });
            }

            foreach (var t in onTweaks)
            {
                var tw = t.Tweak;
                list.Add(new JobItem
                {
                    Key = "tweak:" + tw.Key, Title = tw.Name, Kind = "Tweak",
                    Work = async ctx =>
                    {
                        ctx.Report("Applying", null, tw.Description);
                        await tw.Apply(ctx.Log);
                        return tw.NeedsReboot ? new JobResult(Outcome.Restart, "Applied · restart to finish") : JobResult.Done("Applied");
                    }
                });
            }
            if (onTweaks.Any(t => t.Tweak.RestartExplorer))
                list.Add(new JobItem
                {
                    Key = "explorer", Title = "Refresh Explorer", Kind = "Tweak",
                    Work = async ctx => { ctx.Report("Restarting Explorer", null, "The taskbar blinks for a moment"); await Tweaks.RestartExplorer(ctx.Log); return JobResult.Done("Refreshed"); }
                });

            if (GitSwitch.IsChecked == true)
            {
                string name = GitName.Text.Trim(), email = GitEmail.Text.Trim(); bool defaults = GitDefaults.IsChecked == true;
                if (name.Length == 0 || email.Length == 0) warnings.Add("Git: your name or email is empty, so only the defaults will be set.");
                list.Add(new JobItem { Key = "git", Title = "Configure Git", Kind = "Dev setup", Work = ctx => DevSetup.ConfigureGit(name, email, defaults, ctx) });
            }
            if (SshSwitch.IsChecked == true)
            {
                var email = GitEmail.Text.Trim();
                list.Add(new JobItem { Key = "ssh", Title = "SSH key", Kind = "Dev setup", Work = ctx => DevSetup.CreateSshKey(email, ctx), AfterDone = SshDone });
            }
            if (VsSwitch.IsChecked == true)
            {
                var ids = exts.Where(x => x.IsOn).Select(x => x.Id).ToList();
                if (ids.Count == 0) warnings.Add("VS Code: no extensions are picked, so that step is skipped.");
                else list.Add(new JobItem { Key = "vscode", Title = "VS Code extensions", Kind = "Dev setup", Work = ctx => DevSetup.InstallVsCodeExtensions(ids, ctx) });
            }
            if (NpmSwitch.IsChecked == true)
            {
                var pk = NpmBox.Text;
                list.Add(new JobItem { Key = "npm", Title = "npm packages", Kind = "Dev setup", Work = ctx => DevSetup.NpmGlobal(pk, ctx) });
            }
            if (PipSwitch.IsChecked == true)
            {
                var pk = PipBox.Text;
                list.Add(new JobItem { Key = "pip", Title = "pip packages", Kind = "Dev setup", Work = ctx => DevSetup.PipInstall(pk, ctx) });
            }

            if (!Env.IsAdmin && (onTweaks.Count > 0 || selected.Count > 0))
                warnings.Add("Holy Developer isn't running as administrator. Installers may ask for permission and some tweaks can fail. Right-click the exe and choose 'Run as administrator' for a hands-free run.");
            return list;
        }

        void SshDone(JobResult r)
        {
            if (r.Outcome != Outcome.Done || string.IsNullOrEmpty(r.Message)) return;
            try { Clipboard.SetText(r.Message); ShowToast("SSH public key copied. Paste it at github.com/settings/ssh/new", ToastKind.Ok); } catch { }
        }

        void Enqueue(IEnumerable<JobItem> newJobs)
        {
            int added = 0;
            // A fresh run starts with a clean list; finished items of earlier runs stay in the log.
            if (!running) foreach (var old in jobs.Where(x => x.IsFinished).ToList()) jobs.Remove(old);
            foreach (var j in newJobs)
            {
                if (jobs.Any(x => x.Key == j.Key && !x.IsFinished)) continue;   // already waiting or running
                j.Status = JobStatus.Queued;
                jobs.Add(j);
                added++;
            }
            if (added == 0) { ShowToast("Those are already in the queue.", ToastKind.Info); return; }
            ShowPage("progress");
            if (running) ShowToast($"Added {added} to the queue.", ToastKind.Ok);
            else _ = RunQueue();
        }

        // Runner

        async Task RunQueue()
        {
            if (running) return;
            running = true; stopAll = false; restartNeeded = false;
            bool touchedApps = false, touchedPrograms = false;
            UpdateQueueUi(); UpdateSummary();
            var sw = Stopwatch.StartNew();
            Logger.Write("──── Starting ────");
            try
            {
                await Task.Run(() => { try { Cleanup.KillOrphanInstallers(s => Logger.Write(s)); } catch { } });
                while (!stopAll)
                {
                    var job = jobs.FirstOrDefault(j => j.Status == JobStatus.Queued);
                    if (job == null) break;
                    await RunJob(job);
                    if (job.Kind == "Install" || job.Kind == "Uninstall") touchedApps = true;
                    if (job.Kind == "Remove") { touchedPrograms = true; touchedApps = true; }
                }
            }
            catch (Exception ex) { Logger.Write("Queue error: " + ex); }
            finally
            {
                foreach (var j in jobs.Where(j => j.Status == JobStatus.Queued || j.Status == JobStatus.Running)) j.Status = JobStatus.Cancelled;
                current = null;
                CurrentCard.DataContext = null;
                UpdateQueueUi();
                IdleTitle.Text = stopAll ? "Stopped" : "All done";
                IdleText.Text = "Cleaning up downloaded files…";

                // Clean up after everything: stuck installers, downloaded setup files, temp files.
                long freed = await Task.Run(() =>
                {
                    try
                    {
                        Cleanup.KillOrphanInstallers(s => Logger.Write(s));
                        return Cleanup.WingetIsRunning() ? 0 : Cleanup.All();
                    }
                    catch { return 0L; }
                });
                if (freed > 0) Logger.Write("Cleaned up " + Env.Bytes(freed) + " of temp files.");

                running = false;
                UpdateQueueUi(); UpdateSummary();
                Summarize(sw.Elapsed);
                if (touchedApps && !closingConfirmed) await RefreshInstalled();
                if (touchedPrograms || touchedApps) uninstallStale = true;
                if (currentPage == "uninstall" && uninstallStale) EnsureUninstallLoaded();
            }

            if (restartNeeded && !stopAll && !closingConfirmed)
            {
                if (await Confirm("Restart to finish?", "Some changes only take effect after a restart. Save your work in other apps first.", "Restart now", "Later"))
                {
                    Logger.Write("Restarting Windows…");
                    try { Process.Start(new ProcessStartInfo("shutdown.exe", "/r /t 5 /c \"Holy Developer: restarting to finish setup\"") { CreateNoWindow = true, UseShellExecute = false }); }
                    catch (Exception ex) { ShowToast("Couldn't restart: " + ex.Message, ToastKind.Error); }
                }
            }
        }

        async Task RunJob(JobItem job)
        {
            current = job;
            job.SkipRequested = false;
            job.Attention = null; job.Phase = "Starting"; job.Detail = ""; job.Progress = 0; job.Indeterminate = true; job.Message = null;
            job.Status = JobStatus.Running;
            CurrentCard.DataContext = job;
            UpdateQueueUi();
            Logger.Write($"▶ {job.Kind}: {job.Title}");

            var cts = new CancellationTokenSource();
            job.Cts = cts;
            var ctx = new JobContext
            {
                Token = cts.Token,
                Log = s => Logger.Write("   " + s),
                Report = (phase, frac, detail) => Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (job.Status != JobStatus.Running) return;
                    job.Phase = phase;
                    job.Indeterminate = frac == null;
                    if (frac != null) job.Progress = frac.Value;
                    job.Detail = detail;
                    UpdateMini();
                }), DispatcherPriority.Background),
                Attention = msg => Dispatcher.BeginInvoke(new Action(() =>
                {
                    job.Attention = msg;
                    Logger.Write("   ! " + msg);
                    ShowToast(msg, ToastKind.Warn);
                })),
            };

            JobResult r;
            try { r = await Task.Run(() => job.Work(ctx)) ?? JobResult.Fail("No result"); }
            catch (OperationCanceledException) { r = new JobResult(Outcome.Cancelled, "Stopped"); }
            catch (Exception ex) { Logger.Write("   Error: " + ex); r = JobResult.Fail(ex.Message); }
            finally { job.Cts = null; cts.Dispose(); }

            switch (r.Outcome)
            {
                case Outcome.Done: job.Status = JobStatus.Done; break;
                case Outcome.Already: job.Status = JobStatus.Already; break;
                case Outcome.Restart: job.Status = JobStatus.Restart; restartNeeded = true; break;
                case Outcome.Cancelled: job.Status = job.SkipRequested ? JobStatus.Skipped : JobStatus.Cancelled; r.Message = job.SkipRequested ? "Skipped" : "Stopped"; break;
                case Outcome.Skipped: job.Status = JobStatus.Skipped; break;
                default: job.Status = JobStatus.Failed; break;
            }
            job.Message = job.Key == "ssh" && job.Status == JobStatus.Done ? "Key ready (copied)" : r.Message;
            job.Attention = null;
            Logger.Write($"{(job.Status == JobStatus.Failed ? "✗" : job.Status == JobStatus.Cancelled || job.Status == JobStatus.Skipped ? "■" : "✓")} {job.Title}: {job.StatusText}");
            try { job.AfterDone?.Invoke(r); } catch { }
            UpdateQueueUi();
        }

        void Summarize(TimeSpan took)
        {
            var finished = jobs.Where(j => j.IsFinished).ToList();
            int ok = finished.Count(j => j.Status == JobStatus.Done || j.Status == JobStatus.Already || j.Status == JobStatus.Restart);
            int failed = finished.Count(j => j.Status == JobStatus.Failed);
            int stopped = finished.Count(j => j.Status == JobStatus.Cancelled);
            int skipped = finished.Count(j => j.Status == JobStatus.Skipped);
            var text = $"{ok} done" + (failed > 0 ? $", {failed} failed" : "") + (skipped > 0 ? $", {skipped} skipped" : "") + (stopped > 0 ? $", {stopped} stopped" : "") + $" · {(took.TotalMinutes >= 1 ? $"{(int)took.TotalMinutes} min {took.Seconds} s" : $"{took.Seconds} s")}";
            Logger.Write("──── Finished: " + text + " ────");
            IdleTitle.Text = stopAll ? "Stopped" : failed > 0 ? "Finished with problems" : "All done";
            IdleGlyph.Text = stopAll ? "\uE71A" : failed > 0 ? "\uE7BA" : "\uE73E";
            IdleText.Text = text + (failed > 0 ? ". Press Retry, or check the log for details." : ". Downloads were cleaned up.");
            ShowToast(stopAll ? "Stopped and cleaned up. " + text : failed > 0 ? "Finished: " + text : "All done! " + text,
                      stopAll ? ToastKind.Info : failed > 0 ? ToastKind.Warn : ToastKind.Ok);
        }

        void StopAll()
        {
            if (!running) return;
            stopAll = true;
            foreach (var j in jobs.Where(j => j.Status == JobStatus.Queued)) j.Status = JobStatus.Cancelled;
            try { current?.Cts?.Cancel(); } catch { }
            if (current != null) { current.Phase = "Stopping"; current.Detail = "Closing the installer and cleaning up…"; current.Indeterminate = true; }
            Logger.Write("Stop requested: stopping the current task and cleaning up.");
            UpdateQueueUi();
        }

        void StopAll_Click(object sender, RoutedEventArgs e) => StopAll();

        void Skip_Click(object sender, RoutedEventArgs e)
        {
            var j = current;
            if (j == null || j.Cts == null) return;
            j.SkipRequested = true;
            j.Phase = "Skipping"; j.Detail = "Closing the installer…";
            try { j.Cts.Cancel(); } catch { }
        }

        void RemoveJob_Click(object sender, RoutedEventArgs e)
        {
            if (((FrameworkElement)sender).DataContext is JobItem j && j.Status == JobStatus.Queued) jobs.Remove(j);
        }

        void RetryFailed_Click(object sender, RoutedEventArgs e)
        {
            var again = jobs.Where(j => j.Status == JobStatus.Failed || j.Status == JobStatus.Cancelled || j.Status == JobStatus.Skipped).ToList();
            if (again.Count == 0) return;
            // If winget itself failed, check it again before retrying the installs.
            if (again.Any(j => j.Kind == "Install") && !wingetReady && !again.Any(j => j.Key == "winget"))
            {
                var w = jobs.FirstOrDefault(j => j.Key == "winget");
                if (w != null) again.Insert(0, w);
            }
            foreach (var j in again) { jobs.Remove(j); j.Message = null; j.Status = JobStatus.Queued; jobs.Add(j); }
            if (!running) _ = RunQueue();
        }

        void ClearFinished_Click(object sender, RoutedEventArgs e)
        {
            foreach (var j in jobs.Where(j => j.IsFinished).ToList()) jobs.Remove(j);
            if (!running) { IdleGlyph.Text = "\uE768"; IdleTitle.Text = "Ready when you are"; IdleText.Text = "Pick apps, tweaks or dev tasks, then press Start."; }
        }

        void MiniRun_Click(object sender, System.Windows.Input.MouseButtonEventArgs e) => ShowPage("progress");

        // UI state

        void UpdateQueueUi()
        {
            if (JobList == null) return;
            int total = jobs.Count, done = jobs.Count(j => j.IsFinished), left = jobs.Count(j => !j.IsFinished);
            JobsEmpty.Visibility = total == 0 ? Visibility.Visible : Visibility.Collapsed;
            CurrentCard.Visibility = running && current != null ? Visibility.Visible : Visibility.Collapsed;
            IdleCard.Visibility = CurrentCard.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            StopAllButton.IsEnabled = running && !stopAll;
            RetryButton.IsEnabled = !running && jobs.Any(j => j.Status == JobStatus.Failed || j.Status == JobStatus.Cancelled || j.Status == JobStatus.Skipped);
            ClearDoneButton.IsEnabled = jobs.Any(j => j.IsFinished);
            OverallBar.Value = total == 0 ? 0 : done / (double)total;
            OverallCount.Text = total == 0 ? "" : $"{done} of {total}";
            OverallText.Text = running ? "Overall" : "Last run";
            ProgressSub.Text = running ? (stopAll ? "Stopping and cleaning up…" : $"Working on {Math.Min(done + 1, total)} of {total}. You can skip or stop at any time.")
                                       : total == 0 ? "Nothing running." : "Finished. Retry anything that failed, or clear the list.";
            NavBadge.Visibility = running && left > 0 ? Visibility.Visible : Visibility.Collapsed;
            NavBadgeText.Text = left.ToString();
            StartText.Text = running ? "Add to queue" : "Start";
            MiniRun.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
            UpdateMini();
        }

        void UpdateMini()
        {
            if (!running) return;
            var j = current;
            int total = jobs.Count, done = jobs.Count(x => x.IsFinished);
            MiniCount.Text = $"{done}/{total}";
            if (j == null) { MiniText.Text = stopAll ? "Cleaning up…" : "Preparing…"; MiniBar.IsIndeterminate = true; return; }
            MiniText.Text = j.Title + "  ·  " + (j.Phase ?? "Working");
            MiniBar.IsIndeterminate = j.Indeterminate;
            if (!j.Indeterminate) MiniBar.Value = j.Progress;
        }
    }
}
