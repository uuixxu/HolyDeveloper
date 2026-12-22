using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Microsoft.Win32.SafeHandles;

namespace HolyDeveloper.Core
{
    public class VersionItem
    {
        public string Id { get; set; }
        public string Version { get; set; }   // null means "latest"
        public string Display { get; set; }
        public bool IsPlaceholder { get; set; }
        public override string ToString() => Display;
    }

    public static class Winget
    {
        const string Exe = "winget";
        const string Common = "--accept-source-agreements --disable-interactivity";

        // winget result codes this class reacts to (see ReturnCodes.md in the winget-cli repo)
        public const uint NoApplicableInstaller = 0x8A150010;
        public const uint NoPackageFound = 0x8A150014;
        public const uint UpdateNotApplicable = 0x8A15002B;
        public const uint AlreadyInstalled = 0x8A150061;

        static readonly Regex VersionLine = new Regex(@"^\d+(\.[0-9A-Za-z\-+]+)*$");
        static readonly ConcurrentDictionary<string, List<string>> versionCache = new ConcurrentDictionary<string, List<string>>();
        static readonly SemaphoreSlim queryGate = new SemaphoreSlim(4); // don't flood winget with lookups

        public static async Task<bool> IsAvailable()
        {
            try { return (await ProcessRunner.Run(Exe, "--version", timeout: TimeSpan.FromSeconds(30))).ExitCode == 0; }
            catch { return false; }
        }

        /// <summary>Fresh Windows installs sometimes lack winget (App Installer). Install it.</summary>
        public static async Task<bool> Bootstrap(JobContext ctx)
        {
            if (await IsAvailable()) return true;
            // On a fresh Windows 10/11 App Installer is often present but not registered for this user yet.
            ctx.Report("Setting up winget", null, "Registering App Installer");
            await ProcessRunner.Run("powershell.exe", Env.PsArgs("Add-AppxPackage -RegisterByFamilyName -MainPackage Microsoft.DesktopAppInstaller_8wekyb3d8bbwe"),
                ctx.Log, null, ctx.Token, TimeSpan.FromMinutes(3));
            Env.RefreshPath();
            if (await IsAvailable()) return true;
            if (ctx.Token.IsCancellationRequested) return false;
            ctx.Log("winget is missing. Downloading App Installer from Microsoft...");
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                Directory.CreateDirectory(Env.TempDir);
                var file = Path.Combine(Env.TempDir, "AppInstaller.msixbundle");
                using (var wc = new WebClient())
                {
                    wc.DownloadProgressChanged += (s, e) => ctx.Report("Downloading App Installer", e.ProgressPercentage / 100.0,
                        Env.Bytes(e.BytesReceived) + " of " + Env.Bytes(e.TotalBytesToReceive));
                    using (ctx.Token.Register(wc.CancelAsync))
                        await wc.DownloadFileTaskAsync("https://aka.ms/getwinget", file);
                }
                ctx.Report("Installing App Installer", null, "");
                await ProcessRunner.Run("powershell.exe", Env.PsArgs("Add-AppxPackage -Path '" + file.Replace("'", "''") + "'"), ctx.Log, null, ctx.Token, TimeSpan.FromMinutes(10));
                try { File.Delete(file); } catch { }
                Env.RefreshPath();
            }
            catch (Exception ex) { ctx.Log("Could not install winget: " + ex.Message); }
            var ok = await IsAvailable();
            if (!ok) ctx.Log("winget is still missing. Update 'App Installer' from the Microsoft Store, then try again.");
            return ok;
        }

        public static Task UpdateSources(JobContext ctx)
            => ProcessRunner.Run(Exe, "source update --disable-interactivity", ctx.Log, null, ctx.Token, TimeSpan.FromMinutes(5));

        // Versions

        public static async Task<List<string>> GetVersions(string id)
        {
            if (versionCache.TryGetValue(id, out var cached)) return cached;
            await queryGate.WaitAsync();
            try
            {
                // Parallel winget calls occasionally fail while the source index is busy: retry before giving up.
                var list = new List<string>();
                for (int attempt = 0; attempt < 3 && list.Count == 0; attempt++)
                {
                    if (attempt > 0) await Task.Delay(700 * attempt);
                    var r = await ProcessRunner.Run(Exe, $"show --id {id} -e --versions --source winget {Common}", timeout: TimeSpan.FromSeconds(60), capture: true);
                    list = ParseVersionTable(r.Output);
                    if (list.Count == 0 && unchecked((uint)r.ExitCode) == NoPackageFound) break; // the ID really doesn't exist
                    if (list.Count == 0) Logger.Write($"Version list for {id} came back empty (exit 0x{r.ExitCode:X8}), attempt {attempt + 1}");
                }
                if (list.Count > 0) versionCache[id] = list;
                return list;
            }
            finally { queryGate.Release(); }
        }

        /// <summary>The lines under the "Version / -------" header of `winget show --versions`.</summary>
        static List<string> ParseVersionTable(string output)
        {
            var lines = (output ?? "").Split('\n').Select(l => l.Trim()).ToList();
            int sep = lines.FindIndex(l => l.Length >= 3 && l.All(c => c == '-'));
            var body = sep >= 0 ? lines.Skip(sep + 1) : lines.Where(l => VersionLine.IsMatch(l));
            return body.Where(l => l.Length > 0 && l.Length <= 64 && !l.Contains(" ") && char.IsLetterOrDigit(l[0]))
                       .Distinct().ToList();
        }

        /// <summary>All versions of an app (all IDs of a family merged), newest first.</summary>
        public static async Task<List<VersionItem>> GetVersionItems(AppDef app)
        {
            var results = await Task.WhenAll(app.Ids.Select(async id => new { id, versions = await GetVersions(id) }));
            var seen = new HashSet<string>();
            var items = new List<VersionItem>();
            foreach (var r in results)
                foreach (var v in r.versions)
                    if (seen.Add(v)) items.Add(new VersionItem { Id = r.id, Version = v, Display = v });
            items.Sort((a, b) => CompareVersions(b.Version, a.Version));
            return items;
        }

        public static int CompareVersions(string a, string b)
        {
            var pa = (a ?? "").Split('.', '-', '+'); var pb = (b ?? "").Split('.', '-', '+');
            for (int i = 0; i < Math.Max(pa.Length, pb.Length); i++)
            {
                var sa = i < pa.Length ? pa[i] : "0"; var sb = i < pb.Length ? pb[i] : "0";
                bool na = long.TryParse(sa, out var ia), nb = long.TryParse(sb, out var ib);
                int c = na && nb ? ia.CompareTo(ib) : string.CompareOrdinal(sa, sb);
                if (c != 0) return c;
            }
            return 0;
        }

        /// <summary>Maps package ID to installed version. Uses `winget export`, whose JSON is far easier to trust than the `list` table.</summary>
        public static async Task<Dictionary<string, string>> GetInstalled()
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Directory.CreateDirectory(Env.TempDir);
            var file = Path.Combine(Env.TempDir, "installed-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                await ProcessRunner.Run(Exe, $"export -o \"{file}\" --include-versions --source winget {Common}", timeout: TimeSpan.FromMinutes(2));
                if (!File.Exists(file)) return result;
                var root = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Dictionary<string, object>>(File.ReadAllText(file));
                if (root.TryGetValue("Sources", out var sources) && sources is System.Collections.ArrayList srcList)
                    foreach (Dictionary<string, object> src in srcList)
                        if (src.TryGetValue("Packages", out var pk) && pk is System.Collections.ArrayList pkgs)
                            foreach (Dictionary<string, object> pkg in pkgs)
                            {
                                var id = pkg.TryGetValue("PackageIdentifier", out var i) ? i as string : null;
                                var ver = pkg.TryGetValue("Version", out var v) ? v as string : "";
                                if (id != null) result[id] = ver ?? "";
                            }
            }
            catch { }
            finally { try { File.Delete(file); } catch { } }
            return result;
        }

        // Install / uninstall

        public static async Task<JobResult> Install(AppDef app, VersionItem ver, JobContext ctx)
        {
            var id = ver?.Id ?? app.DefaultId;
            await WaitForOtherInstalls(ctx);
            if (ctx.Token.IsCancellationRequested) return new JobResult(Outcome.Cancelled);

            // Elevated + user-only installers can hang (e.g. VS Code's user setup), so ask for the all-users installer first.
            bool machineScope = Env.IsAdmin && app.Source == "winget";
            RunResult res = null;
            try
            {
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    var args = $"install --id {id} -e --source {app.Source} --silent --accept-package-agreements {Common}";
                    if (machineScope) args += " --scope machine";
                    if (ver?.Version != null) args += " --version " + ver.Version;
                    if (!string.IsNullOrEmpty(app.CustomArgs)) args += " --custom \"" + app.CustomArgs + "\"";
                    ctx.Log("> winget " + args);

                    res = await RunWithMonitor(args, id, ctx);
                    if (res.Cancelled) return new JobResult(Outcome.Cancelled, "Stopped");
                    if (res.TimedOut) return JobResult.Fail("Took longer than 60 minutes, stopped");
                    uint code = unchecked((uint)res.ExitCode);

                    if (machineScope && (code == NoApplicableInstaller || res.Output.IndexOf("No applicable installer", StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        ctx.Log("No all-users installer for this app; using the per-user installer.");
                        machineScope = false; attempt--; continue;
                    }
                    if (IsTransient(code) && attempt < 2)
                    {
                        ctx.Log($"{Describe(code)} Retrying in 10 seconds...");
                        ctx.Report("Retrying", null, Describe(code));
                        try { await Task.Delay(10000, ctx.Token); } catch { return new JobResult(Outcome.Cancelled, "Stopped"); }
                        continue;
                    }
                    break;
                }

                // An exact (older) version was asked for, but winget only tried to upgrade the newer copy: downgrade.
                uint last = unchecked((uint)res.ExitCode);
                if (ver?.Version != null && (Map(last).Outcome == Outcome.Already || last == 0x8A15010E) && !await HasVersion(id, ver.Version, ctx.Token))
                {
                    ctx.Log($"A different version is installed. Removing it to install {ver.Version}...");
                    ctx.Report("Replacing version", null, "Removing the installed version");
                    var un = await Uninstall(id, app.Name, ctx);
                    if (un.Outcome == Outcome.Cancelled) return un;
                    if (un.Outcome == Outcome.Failed) return JobResult.Fail("Couldn't remove the installed version: " + un.Message);
                    var args = $"install --id {id} -e --source {app.Source} --silent --accept-package-agreements {Common} --version {ver.Version}";
                    if (machineScope) args += " --scope machine";
                    if (!string.IsNullOrEmpty(app.CustomArgs)) args += " --custom \"" + app.CustomArgs + "\"";
                    ctx.Log("> winget " + args);
                    res = await RunWithMonitor(args, id, ctx);
                    if (res.Cancelled) return new JobResult(Outcome.Cancelled, "Stopped");
                    if (res.TimedOut) return JobResult.Fail("Took longer than 60 minutes, stopped");
                }
            }
            finally
            {
                var freed = Cleanup.PackageTemp(id);
                if (freed > 0) ctx.Log("Cleaned up " + Env.Bytes(freed) + " of downloaded installer files.");
            }
            return Map(unchecked((uint)res.ExitCode));
        }

        /// <summary>True when winget lists this exact version of the package as installed.</summary>
        static async Task<bool> HasVersion(string id, string version, CancellationToken ct)
        {
            var r = await ProcessRunner.Run(Exe, $"list --id {id} -e {Common}", null, null, ct, TimeSpan.FromMinutes(2), capture: true);
            if (r.ExitCode != 0) return true; // can't tell: don't remove anything
            foreach (var line in r.Output.Split('\n'))
                if (line.IndexOf(id, StringComparison.OrdinalIgnoreCase) >= 0 &&
                    Regex.IsMatch(line, @"(^|\s)" + Regex.Escape(version) + @"(\s|$)")) return true;
            return false;
        }

        public static async Task<JobResult> Uninstall(string id, string name, JobContext ctx)
        {
            await WaitForOtherInstalls(ctx);
            var args = $"uninstall --id {id} -e --silent --all-versions --accept-source-agreements --disable-interactivity";
            ctx.Log("> winget " + args);
            ctx.Report("Uninstalling " + name, null, "");
            var res = await ProcessRunner.Run(Exe, args, ctx.Log, null, ctx.Token, TimeSpan.FromMinutes(30), capture: true);
            if (res.Cancelled) return new JobResult(Outcome.Cancelled, "Stopped");
            uint code = unchecked((uint)res.ExitCode);
            if (code == 0) return JobResult.Done("Uninstalled");
            if (code == NoPackageFound) return new JobResult(Outcome.Already, "Not installed");
            if (code == 0x8A150109 || code == 3010 || code == 1641) return new JobResult(Outcome.Restart, "Restart to finish");
            return JobResult.Fail(Describe(code));
        }

        static JobResult Map(uint code)
        {
            switch (code)
            {
                case 0: return JobResult.Done("Installed");
                case 3010: case 1641: case 0x8A150109: case 0x8A15010A: return new JobResult(Outcome.Restart, "Restart to finish");
                case AlreadyInstalled: case UpdateNotApplicable: case 0x8A15010D: return new JobResult(Outcome.Already, "Already up to date");
                default: return JobResult.Fail(Describe(code));
            }
        }

        static bool IsTransient(uint code) =>
            code == 0x8A150008 || code == 0x8A150102 || code == 1618 || code == 0x8A150107 || code == 0x8A150103;

        public static string Describe(uint code)
        {
            switch (code)
            {
                case 0x8A150008: return "Download failed (check your internet).";
                case NoApplicableInstaller: return "No installer for this PC (architecture or Windows version).";
                case 0x8A150011: return "The downloaded file didn't match its checksum; the publisher probably just updated it. Try again later.";
                case NoPackageFound: return "Package not found.";
                case 0x8A150101: return "The app is running. Close it and try again.";
                case 0x8A150102: case 1618: return "Another installation is in progress.";
                case 0x8A150103: return "A file is in use. Close the app and try again.";
                case 0x8A150104: return "A required dependency is missing.";
                case 0x8A150105: return "Not enough disk space.";
                case 0x8A150106: return "Not enough memory.";
                case 0x8A150107: return "No internet connection.";
                case 0x8A150108: return "The installer failed. See the publisher's site.";
                case 0x8A15010C: return "Cancelled.";
                case 0x8A15010E: return "A newer version is installed. Uninstall it first to go back to an older one.";
                case 0x8A15010F: return "Blocked by a policy on this PC.";
                case 0x8A150110: return "Dependencies failed to install.";
                case 0x8A150111: return "The app is in use. Close it and try again.";
                case 0x8A150113: return "This Windows version isn't supported by the app.";
                case 1603: return "The installer hit a fatal error (1603).";
                case 1602: return "Cancelled by the installer.";
                default: return $"Installer error 0x{code:X8}.";
            }
        }

        /// <summary>Windows only runs one MSI install at a time; wait for others instead of failing.</summary>
        static async Task WaitForOtherInstalls(JobContext ctx)
        {
            for (int i = 0; i < 120 && !ctx.Token.IsCancellationRequested; i++)
            {
                if (!MsiBusy()) return;
                if (i == 0) ctx.Log("Another installation is running; waiting for it to finish...");
                ctx.Report("Waiting for another installation to finish", null, "");
                try { await Task.Delay(1000, ctx.Token); } catch { return; }
            }
        }

        static bool MsiBusy()
        {
            try { using (var m = Mutex.OpenExisting(@"Global\_MSIExecute")) return true; }
            catch (WaitHandleCannotBeOpenedException) { return false; }
            catch { return false; }
        }

        // Progress monitoring

        static async Task<RunResult> RunWithMonitor(string args, string id, JobContext ctx)
        {
            var mon = new DownloadMonitor(id, ctx);
            int pid = 0;
            ctx.Report("Preparing", null, "Looking up the package");
            using (var timer = new Timer(_ => { mon.Tick(); WatchWindows(pid, mon, ctx); }, null, 600, 600))
            {
                var res = await ProcessRunner.Run(Exe, args, line =>
                {
                    ctx.Log(line);
                    mon.OnLine(line);
                }, null, ctx.Token, TimeSpan.FromMinutes(60), capture: true, onStarted: p => pid = p);
                mon.Stop();
                return res;
            }
        }

        static void WatchWindows(int pid, DownloadMonitor mon, JobContext ctx)
        {
            if (pid == 0 || !mon.Installing) return;
            try
            {
                var kids = ProcessTree.Descendants(pid);
                var wins = WindowWatch.VisibleWindowsOf(kids);
                if (wins.Count > 0 && !mon.AttentionShown)
                {
                    mon.AttentionShown = true;
                    WindowWatch.BringToFront(wins[0].Key);
                    ctx.Attention("The installer opened a window (\"" + wins[0].Value + "\"). Answer it, or press Skip.");
                }
            }
            catch { }
        }

        sealed class DownloadMonitor
        {
            readonly string id;
            readonly JobContext ctx;
            readonly object gate = new object();
            string url;
            long total = -1, lastBytes, startBytes = -1;
            DateTime startTime, lastTime;
            double speed;
            bool downloading, stopped;
            public bool Installing, AttentionShown;
            DateTime installStart;

            public DownloadMonitor(string id, JobContext ctx) { this.id = id; this.ctx = ctx; }

            public void OnLine(string line)
            {
                var l = line.Trim();
                if (l.StartsWith("Downloading ", StringComparison.OrdinalIgnoreCase))
                {
                    lock (gate)
                    {
                        url = l.Substring(12).Trim();
                        downloading = true; total = -1; startBytes = -1; lastBytes = 0; speed = 0;
                        startTime = lastTime = DateTime.Now;
                    }
                    ctx.Report("Downloading", null, "Starting download");
                    var u = url;
                    Task.Run(() => { var t = ContentLength(u); lock (gate) if (u == url) total = t; });
                }
                else if (l.StartsWith("Successfully verified", StringComparison.OrdinalIgnoreCase))
                {
                    lock (gate) downloading = false;
                    ctx.Report("Verifying", 1, "Download checked");
                }
                else if (l.StartsWith("Starting package install", StringComparison.OrdinalIgnoreCase) || l.StartsWith("Starting package uninstall", StringComparison.OrdinalIgnoreCase))
                {
                    lock (gate) { downloading = false; Installing = true; installStart = DateTime.Now; }
                    ctx.Report("Installing", null, "Running the installer");
                }
                else if (l.StartsWith("Found ", StringComparison.OrdinalIgnoreCase))
                    ctx.Report("Preparing", null, l.Length > 90 ? l.Substring(0, 90) : l);
                else if (l.StartsWith("Extracting", StringComparison.OrdinalIgnoreCase))
                    ctx.Report("Extracting", null, "Unpacking files");
            }

            public void Tick()
            {
                string phaseDetail = null; double? frac = null;
                lock (gate)
                {
                    if (stopped) return;
                    if (Installing)
                    {
                        var el = DateTime.Now - installStart;
                        ctx.Report("Installing", null, "Running the installer · " + Fmt(el));
                        return;
                    }
                    if (!downloading) return;
                    long bytes = CurrentBytes();
                    var now = DateTime.Now;
                    if (bytes > 0)
                    {
                        if (startBytes < 0) startBytes = bytes;
                        var dt = (now - lastTime).TotalSeconds;
                        if (dt > 0.2)
                        {
                            var inst = Math.Max(0, bytes - lastBytes) / dt;
                            speed = speed <= 0 ? inst : speed * 0.7 + inst * 0.3;
                            lastBytes = bytes; lastTime = now;
                        }
                        if (total > 0)
                        {
                            frac = Math.Min(1, bytes / (double)total);
                            var left = speed > 1 ? TimeSpan.FromSeconds((total - bytes) / speed) : (TimeSpan?)null;
                            phaseDetail = $"{Env.Bytes(bytes)} of {Env.Bytes(total)} · {Env.Bytes(speed)}/s" + (left.HasValue ? " · " + Fmt(left.Value) + " left" : "");
                        }
                        else phaseDetail = $"{Env.Bytes(bytes)} · {Env.Bytes(speed)}/s";
                    }
                    else phaseDetail = "Connecting · " + Fmt(now - startTime);
                }
                ctx.Report("Downloading", frac, phaseDetail);
            }

            public void Stop() { lock (gate) stopped = true; }

            static string Fmt(TimeSpan t) => t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");

            long CurrentBytes()
            {
                try
                {
                    if (!Directory.Exists(Env.WingetTemp)) return -1;
                    var dirs = Directory.GetDirectories(Env.WingetTemp, id + ".*");
                    FileInfo newest = null;
                    foreach (var d in dirs)
                        foreach (var f in new DirectoryInfo(d).GetFiles("*", SearchOption.AllDirectories))
                            if (!f.Name.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase) && (newest == null || f.LastWriteTime > newest.LastWriteTime))
                                newest = f;
                    return newest == null ? -1 : RealSize(newest.FullName);
                }
                catch { return -1; }
            }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern SafeFileHandle CreateFile(string n, uint access, uint share, IntPtr sa, uint disp, uint flags, IntPtr tmpl);
        [DllImport("kernel32.dll")] static extern bool GetFileSizeEx(SafeFileHandle h, out long size);

        /// <summary>The size Explorer shows lags until the file is closed; ask the file system directly.</summary>
        static long RealSize(string path)
        {
            using (var h = CreateFile(path, 0x80 /*READ_ATTRIBUTES*/, 7, IntPtr.Zero, 3, 0, IntPtr.Zero))
            {
                if (h.IsInvalid) return -1;
                return GetFileSizeEx(h, out var s) ? s : -1;
            }
        }

        static long ContentLength(string url)
        {
            // curl ships with Windows 10/11 and copes with mirrors where .NET's HEAD request stalls.
            var curl = Path.Combine(Environment.SystemDirectory, "curl.exe");
            if (File.Exists(curl))
            {
                try
                {
                    var outp = ProcessRunner.Capture(curl, "-sIL -m 15 -A \"Mozilla/5.0 (Windows NT 10.0; Win64; x64)\" " + Env.Q(url), TimeSpan.FromSeconds(20)).GetAwaiter().GetResult();
                    long len = -1;
                    foreach (var line in outp.Split('\n'))
                    {
                        var l = line.Trim();
                        if (l.StartsWith("HTTP/", StringComparison.OrdinalIgnoreCase)) len = -1; // a new hop: forget redirect bodies
                        else if (l.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase) && long.TryParse(l.Substring(15).Trim(), out var v)) len = v;
                    }
                    if (len > 4096) return len;
                }
                catch { }
            }
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "HEAD";
                req.AllowAutoRedirect = true;
                req.Timeout = 15000;
                req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64)";
                using (var resp = (HttpWebResponse)req.GetResponse()) return resp.ContentLength;
            }
            catch { return -1; }
        }
    }
}
