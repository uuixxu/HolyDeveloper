using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace HolyDeveloper.Core
{
    public class InstalledProgram
    {
        public string Name, Publisher, Version, InstallLocation, UninstallString, QuietUninstallString, IconPath, ProductCode;
        public long SizeBytes;
        public DateTime? InstallDate;
        public bool IsMsi, IsUser;
        public RegistryHive Hive; public RegistryView View; public string SubKey;
    }

    public class StoreApp
    {
        public string Name, PackageName, FullName, FamilyName, Version, Publisher, InstallLocation;
        public bool Recommended;
    }

    public static class Uninstaller
    {
        const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

        // Desktop programs

        public static List<InstalledProgram> ListPrograms()
        {
            var list = new List<InstalledProgram>();
            var sources = new[]
            {
                (RegistryHive.LocalMachine, RegistryView.Registry64), (RegistryHive.LocalMachine, RegistryView.Registry32),
                (RegistryHive.CurrentUser, RegistryView.Registry64), (RegistryHive.CurrentUser, RegistryView.Registry32),
            };
            foreach (var (hive, view) in sources)
            {
                try
                {
                    using (var b = RegistryKey.OpenBaseKey(hive, view))
                    using (var root = b.OpenSubKey(UninstallKey))
                    {
                        if (root == null) continue;
                        foreach (var name in root.GetSubKeyNames())
                        {
                            try
                            {
                                using (var k = root.OpenSubKey(name))
                                {
                                    var p = Read(k, name);
                                    if (p == null) continue;
                                    p.Hive = hive; p.View = view; p.SubKey = UninstallKey + "\\" + name; p.IsUser = hive == RegistryHive.CurrentUser;
                                    list.Add(p);
                                }
                            }
                            catch { }
                        }
                    }
                }
                catch { }
            }
            // HKCU is not redirected, so both views return the same entries: drop the duplicates.
            return list.GroupBy(p => (p.Name + "|" + p.Version).ToLowerInvariant()).Select(g => g.First())
                       .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        static InstalledProgram Read(RegistryKey k, string keyName)
        {
            var name = (k.GetValue("DisplayName") as string)?.Trim();
            if (string.IsNullOrEmpty(name)) return null;
            if (Convert.ToInt32(k.GetValue("SystemComponent") ?? 0) == 1) return null;
            if (k.GetValue("ParentKeyName") != null) return null;
            var rel = k.GetValue("ReleaseType") as string ?? "";
            if (rel.IndexOf("Update", StringComparison.OrdinalIgnoreCase) >= 0 || rel.IndexOf("Hotfix", StringComparison.OrdinalIgnoreCase) >= 0) return null;
            var un = k.GetValue("UninstallString") as string;
            var quiet = k.GetValue("QuietUninstallString") as string;
            if (string.IsNullOrWhiteSpace(un) && string.IsNullOrWhiteSpace(quiet)) return null;

            var p = new InstalledProgram
            {
                Name = name,
                Publisher = (k.GetValue("Publisher") as string ?? "").Trim(),
                Version = (k.GetValue("DisplayVersion") as string ?? "").Trim(),
                InstallLocation = (k.GetValue("InstallLocation") as string ?? "").Trim().Trim('"'),
                UninstallString = un, QuietUninstallString = quiet,
            };
            p.IsMsi = Convert.ToInt32(k.GetValue("WindowsInstaller") ?? 0) == 1 || (un ?? "").IndexOf("msiexec", StringComparison.OrdinalIgnoreCase) >= 0;
            var guid = Regex.Match(keyName + " " + un, @"\{[0-9A-Fa-f\-]{36}\}");
            if (p.IsMsi && guid.Success) p.ProductCode = guid.Value;
            try { p.SizeBytes = Convert.ToInt64(k.GetValue("EstimatedSize") ?? 0) * 1024; } catch { }
            var date = k.GetValue("InstallDate") as string;
            if (date != null && DateTime.TryParseExact(date, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) p.InstallDate = d;
            var icon = (k.GetValue("DisplayIcon") as string ?? "").Trim();
            if (icon.Length > 0)
            {
                icon = Regex.Replace(icon, @",\s*-?\d+$", "").Trim('"');
                if (File.Exists(icon)) p.IconPath = icon;
            }
            if (p.IconPath == null)
            {
                var exe = ExePart(un);
                if (exe != null && File.Exists(exe) && !exe.EndsWith("msiexec.exe", StringComparison.OrdinalIgnoreCase)) p.IconPath = exe;
            }
            return p;
        }

        public static bool StillInstalled(InstalledProgram p)
        {
            try
            {
                using (var b = RegistryKey.OpenBaseKey(p.Hive, p.View))
                using (var k = b.OpenSubKey(p.SubKey))
                    return k != null && k.GetValue("DisplayName") != null;
            }
            catch { return false; }
        }

        /// <summary>Tries the quietest reliable way first, then verifies the app is really gone.</summary>
        public static async Task<JobResult> Uninstall(InstalledProgram p, bool removeLeftovers, JobContext ctx)
        {
            ctx.Report("Uninstalling", null, p.Name);
            var attempts = new List<(string label, string file, string args)>();

            if (p.IsMsi && p.ProductCode != null)
                attempts.Add(("Windows Installer", Path.Combine(Environment.SystemDirectory, "msiexec.exe"), $"/x {p.ProductCode} /qn /norestart"));
            if (!string.IsNullOrWhiteSpace(p.QuietUninstallString))
                attempts.Add(("quiet uninstaller", null, p.QuietUninstallString));
            if (!p.IsMsi && !string.IsNullOrWhiteSpace(p.UninstallString))
            {
                var silent = SilentVariant(p.UninstallString);
                if (silent != null) attempts.Add(("silent uninstaller", null, silent));
            }
            attempts.Add(("winget", "winget", $"uninstall --name {Env.Q(p.Name)} -e --silent --accept-source-agreements --disable-interactivity"));

            foreach (var a in attempts)
            {
                if (ctx.Token.IsCancellationRequested) return new JobResult(Outcome.Cancelled, "Stopped");
                ctx.Log($"Trying {a.label}...");
                RunResult r;
                if (a.file != null) r = await ProcessRunner.Run(a.file, a.args, ctx.Log, null, ctx.Token, TimeSpan.FromMinutes(20));
                else
                {
                    var (exe, args) = Split(a.args);
                    r = exe == null ? new RunResult { ExitCode = -1 } : await ProcessRunner.Run(exe, args, ctx.Log, null, ctx.Token, TimeSpan.FromMinutes(20));
                }
                if (r.Cancelled) return new JobResult(Outcome.Cancelled, "Stopped");
                if (await WaitUntilGone(p, ctx)) return Finish(p, removeLeftovers, ctx, r.ExitCode == 3010 || r.ExitCode == 1641);
                ctx.Log($"{a.label} finished (code {r.ExitCode}) but the app is still listed.");
            }

            // Last resort: the app's own uninstaller with its normal window, so the user can finish it.
            if (!string.IsNullOrWhiteSpace(p.UninstallString))
            {
                var (exe, args) = Split(p.UninstallString);
                if (exe != null)
                {
                    ctx.Attention("Opened " + p.Name + "'s own uninstaller. Follow its steps to finish.");
                    var r = await ProcessRunner.Run(exe, args, ctx.Log, null, ctx.Token, TimeSpan.FromMinutes(30));
                    if (r.Cancelled) return new JobResult(Outcome.Cancelled, "Stopped");
                    if (await WaitUntilGone(p, ctx, 120)) return Finish(p, removeLeftovers, ctx, false);
                }
            }
            return JobResult.Fail("Couldn't remove it automatically. Try Windows Settings > Apps.");
        }

        static JobResult Finish(InstalledProgram p, bool removeLeftovers, JobContext ctx, bool reboot)
        {
            if (removeLeftovers) RemoveLeftovers(p, ctx);
            return reboot ? new JobResult(Outcome.Restart, "Removed · restart to finish") : JobResult.Done("Removed");
        }

        /// <summary>Uninstallers like Inno/NSIS copy themselves to temp and return at once: poll until the entry disappears.</summary>
        static async Task<bool> WaitUntilGone(InstalledProgram p, JobContext ctx, int seconds = 90)
        {
            for (int i = 0; i < seconds * 2; i++)
            {
                if (!StillInstalled(p)) return true;
                if (ctx.Token.IsCancellationRequested) return false;
                if (i == 4) ctx.Report("Uninstalling", null, "Waiting for the uninstaller to finish");
                try { await Task.Delay(500, ctx.Token); } catch { return false; }
            }
            return !StillInstalled(p);
        }

        static readonly string[] Roots =
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        };
        static readonly string[] NeverDelete = { "Common Files", "WindowsApps", "Microsoft", "Windows", "Microsoft Office", "Programs", "Packages", "Temp", "WinGet", "Microsoft.NET", "dotnet", "Internet Explorer", "Windows Defender", "Windows NT" };

        /// <summary>Deletes the app's own folder if the uninstaller left it, but only an app-specific folder, never a shared root.</summary>
        static void RemoveLeftovers(InstalledProgram p, JobContext ctx)
        {
            var loc = p.InstallLocation;
            if (string.IsNullOrWhiteSpace(loc) || !Directory.Exists(loc)) return;
            try
            {
                var full = Path.GetFullPath(loc).TrimEnd('\\');
                var root = Roots.Where(r => !string.IsNullOrEmpty(r)).Select(r => r.TrimEnd('\\'))
                                .FirstOrDefault(r => full.StartsWith(r + "\\", StringComparison.OrdinalIgnoreCase));
                if (root == null) { ctx.Log("Leftover folder is outside the usual app folders; left alone: " + full); return; }
                var rel = full.Substring(root.Length + 1).Split('\\');
                if (rel.Any(seg => NeverDelete.Contains(seg, StringComparer.OrdinalIgnoreCase))) { ctx.Log("Shared folder, left alone: " + full); return; }
                var freed = Cleanup.DeleteDir(full);
                ctx.Log($"Removed leftover folder {full} ({Env.Bytes(freed)}).");
                // Remove an empty publisher folder above it (e.g. Program Files\Publisher)
                var parent = Path.GetDirectoryName(full);
                if (rel.Length >= 2 && Directory.Exists(parent) && !Directory.EnumerateFileSystemEntries(parent).Any()) Directory.Delete(parent);
            }
            catch (Exception ex) { ctx.Log("Couldn't remove leftovers: " + ex.Message); }
        }

        /// <summary>Known silent switches for common uninstaller types.</summary>
        static string SilentVariant(string un)
        {
            var exe = ExePart(un);
            if (exe == null) return null;
            var file = Path.GetFileName(exe).ToLowerInvariant();
            if (file == "winget" || file == "winget.exe")                                                                      // winget portable apps
                return un + " --silent --accept-source-agreements --disable-interactivity";
            if (Regex.IsMatch(file, @"^unins\d{3}\.exe$")) return un + " /VERYSILENT /SUPPRESSMSGBOXES /NORESTART";          // Inno Setup
            if (file == "update.exe" && un.IndexOf("--uninstall", StringComparison.OrdinalIgnoreCase) >= 0) return un + " -s"; // Squirrel
            if (file.StartsWith("uninst") || file == "uninstall.exe") return un + " /S";                                      // NSIS
            return null;
        }

        static string ExePart(string cmd)
        {
            if (string.IsNullOrWhiteSpace(cmd)) return null;
            cmd = Environment.ExpandEnvironmentVariables(cmd.Trim());
            if (cmd.StartsWith("\"")) { int end = cmd.IndexOf('"', 1); return end > 1 ? cmd.Substring(1, end - 1) : null; }
            var m = Regex.Match(cmd, @"^(.+?\.exe)(\s|$)", RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value : cmd.Split(' ')[0];
        }

        static (string exe, string args) Split(string cmd)
        {
            var exe = ExePart(cmd);
            if (exe == null) return (null, null);
            cmd = Environment.ExpandEnvironmentVariables(cmd.Trim());
            var idx = cmd.StartsWith("\"") ? cmd.IndexOf('"', 1) + 1 : cmd.IndexOf(exe, StringComparison.OrdinalIgnoreCase) + exe.Length;
            var args = idx > 0 && idx <= cmd.Length ? cmd.Substring(idx).Trim() : "";
            if (!File.Exists(exe) && Env.Which(exe) == null && Env.Which(exe + ".exe") == null) return (null, null);
            return (exe, args);
        }

        // Built-in Windows (Store) apps

        static readonly Dictionary<string, string> Friendly = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Microsoft.BingNews"] = "Microsoft News", ["Microsoft.BingWeather"] = "Weather", ["Microsoft.BingSearch"] = "Bing Search",
            ["Microsoft.GetHelp"] = "Get Help", ["Microsoft.Getstarted"] = "Tips", ["Microsoft.MicrosoftSolitaireCollection"] = "Solitaire Collection",
            ["Microsoft.People"] = "People", ["Microsoft.ZuneMusic"] = "Media Player", ["Microsoft.ZuneVideo"] = "Movies & TV",
            ["Microsoft.WindowsFeedbackHub"] = "Feedback Hub", ["Microsoft.MicrosoftOfficeHub"] = "Microsoft 365 (Office)",
            ["Microsoft.Todos"] = "Microsoft To Do", ["Microsoft.PowerAutomateDesktop"] = "Power Automate", ["Clipchamp.Clipchamp"] = "Clipchamp",
            ["Microsoft.549981C3F5F10"] = "Cortana", ["MicrosoftTeams"] = "Teams (personal)", ["MSTeams"] = "Microsoft Teams",
            ["Microsoft.YourPhone"] = "Phone Link", ["Microsoft.WindowsMaps"] = "Maps", ["Microsoft.WindowsAlarms"] = "Clock",
            ["Microsoft.WindowsSoundRecorder"] = "Sound Recorder", ["Microsoft.WindowsCamera"] = "Camera", ["Microsoft.Windows.Photos"] = "Photos",
            ["Microsoft.WindowsCalculator"] = "Calculator", ["Microsoft.WindowsNotepad"] = "Notepad", ["Microsoft.Paint"] = "Paint",
            ["Microsoft.ScreenSketch"] = "Snipping Tool", ["Microsoft.XboxGamingOverlay"] = "Xbox Game Bar", ["Microsoft.GamingApp"] = "Xbox",
            ["Microsoft.Xbox.TCUI"] = "Xbox TCUI", ["Microsoft.XboxIdentityProvider"] = "Xbox Identity Provider", ["Microsoft.XboxSpeechToTextOverlay"] = "Xbox Speech to Text",
            ["Microsoft.OutlookForWindows"] = "Outlook (new)", ["Microsoft.Copilot"] = "Copilot", ["Microsoft.MicrosoftStickyNotes"] = "Sticky Notes",
            ["Microsoft.WindowsTerminal"] = "Windows Terminal", ["Microsoft.Windows.DevHome"] = "Dev Home", ["MicrosoftCorporationII.QuickAssist"] = "Quick Assist",
            ["Microsoft.MicrosoftJournal"] = "Journal", ["Microsoft.Whiteboard"] = "Whiteboard", ["Microsoft.Office.OneNote"] = "OneNote",
            ["Microsoft.SkypeApp"] = "Skype", ["Microsoft.MixedReality.Portal"] = "Mixed Reality Portal", ["Microsoft.3DBuilder"] = "3D Builder",
            ["Microsoft.Microsoft3DViewer"] = "3D Viewer", ["Microsoft.MSPaint"] = "Paint 3D", ["Microsoft.Wallet"] = "Wallet",
            ["MicrosoftWindows.CrossDevice"] = "Cross Device Experience", ["Microsoft.Edge.GameAssist"] = "Edge Game Assist",
        };

        static readonly HashSet<string> Bloat = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Microsoft.BingNews", "Microsoft.BingWeather", "Microsoft.BingSearch", "Microsoft.GetHelp", "Microsoft.Getstarted",
            "Microsoft.MicrosoftSolitaireCollection", "Microsoft.People", "Microsoft.WindowsFeedbackHub", "Microsoft.MicrosoftOfficeHub",
            "Microsoft.PowerAutomateDesktop", "Clipchamp.Clipchamp", "Microsoft.549981C3F5F10", "MicrosoftTeams", "Microsoft.WindowsMaps",
            "Microsoft.SkypeApp", "Microsoft.MixedReality.Portal", "Microsoft.3DBuilder", "Microsoft.Microsoft3DViewer", "Microsoft.Wallet",
            "Microsoft.ZuneVideo", "Microsoft.Todos", "Microsoft.OutlookForWindows", "Microsoft.Windows.DevHome", "Microsoft.MicrosoftJournal",
        };
        static readonly string[] BloatContains = { "CandyCrush", "BubbleWitch", "Disney", "Spotify", "TikTok", "Instagram", "Facebook", "Netflix", "Twitter", "king.com", "LinkedIn", "AmazonPrime", "Hulu" };

        // Never offer these: removing them breaks Windows or this app.
        static readonly string[] Protected =
        {
            "Microsoft.WindowsStore", "Microsoft.DesktopAppInstaller", "Microsoft.SecHealthUI", "Microsoft.StorePurchaseApp",
            "Microsoft.VCLibs", "Microsoft.NET", "Microsoft.UI.Xaml", "Microsoft.WindowsAppRuntime", "Microsoft.Services.Store",
            "Microsoft.Winget", "Microsoft.Windows.ShellExperienceHost", "Microsoft.Windows.StartMenuExperienceHost", "Microsoft.AAD",
            "Microsoft.AccountsControl", "Microsoft.HEIFImageExtension", "Microsoft.VP9VideoExtensions", "Microsoft.WebMediaExtensions",
            "Microsoft.WebpImageExtension", "Microsoft.HEVCVideoExtension", "Microsoft.RawImageExtension", "Microsoft.AV1VideoExtension",
            "Microsoft.AVCEncoderVideoExtension", "Microsoft.MPEG2VideoExtension", "Microsoft.ApplicationCompatibilityEnhancements",
            "Microsoft.LanguageExperiencePack", "Microsoft.WindowsAppSDK", "MicrosoftWindows.Client", "Microsoft.Windows.CloudExperienceHost",
            "Microsoft.XboxIdentityProvider", "Microsoft.Xbox.TCUI", "Microsoft.XboxSpeechToTextOverlay", "NVIDIACorp", "RealtekSemiconductor", "AdvancedMicroDevices", "AppUp.Intel", "Microsoft.Edge", "Microsoft.MicrosoftEdge",
        };

        public static async Task<List<StoreApp>> ListStoreApps()
        {
            const string script =
                "$ErrorActionPreference='SilentlyContinue';" +
                "$start=@{}; Get-StartApps | % { $pfn=($_.AppID -split '!')[0]; if(-not $start.ContainsKey($pfn)){ $start[$pfn]=$_.Name } };" +
                "Get-AppxPackage | ? { -not $_.IsFramework -and -not $_.NonRemovable -and $_.SignatureKind -ne 'System' } | " +
                "% { [pscustomobject]@{ N=$_.Name; F=$_.PackageFullName; P=$_.PackageFamilyName; V=$_.Version.ToString(); L=$_.InstallLocation; S=$start[$_.PackageFamilyName] } } | ConvertTo-Json -Compress";
            var json = await ProcessRunner.Capture("powershell.exe", Env.PsArgs(script), TimeSpan.FromMinutes(2));
            var list = new List<StoreApp>();
            try
            {
                // stderr (CLIXML records, warnings) is interleaved: keep only the JSON line
                json = (json ?? "").Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("[") || l.StartsWith("{"))
                                   .OrderByDescending(l => l.Length).FirstOrDefault();
                if (json == null) return list;
                var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                var rows = json.StartsWith("[") ? ser.Deserialize<List<Dictionary<string, object>>>(json)
                                                : new List<Dictionary<string, object>> { ser.Deserialize<Dictionary<string, object>>(json) };
                foreach (var r in rows)
                {
                    string Get(string k) => r.TryGetValue(k, out var v) ? v as string : null;
                    var pkg = Get("N");
                    if (pkg == null || Protected.Any(x => pkg.StartsWith(x, StringComparison.OrdinalIgnoreCase))) continue;
                    var display = Friendly.TryGetValue(pkg, out var f) ? f : Get("S");
                    if (string.IsNullOrWhiteSpace(display)) continue; // no Start menu entry and unknown: background component, leave it
                    list.Add(new StoreApp
                    {
                        Name = display, PackageName = pkg, FullName = Get("F"), FamilyName = Get("P"), Version = Get("V"), InstallLocation = Get("L"),
                        Recommended = Bloat.Contains(pkg) || BloatContains.Any(b => pkg.IndexOf(b, StringComparison.OrdinalIgnoreCase) >= 0),
                    });
                }
            }
            catch { }
            return list.GroupBy(a => a.FullName).Select(g => g.First()).OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        public static async Task<JobResult> RemoveStoreApp(StoreApp app, JobContext ctx)
        {
            ctx.Report("Removing", null, app.Name);
            var r = await ProcessRunner.Run("powershell.exe",
                Env.PsArgs($"Remove-AppxPackage -Package '{app.FullName.Replace("'", "")}' -ErrorAction Stop"),
                ctx.Log, null, ctx.Token, TimeSpan.FromMinutes(10));
            if (r.Cancelled) return new JobResult(Outcome.Cancelled, "Stopped");
            return r.ExitCode == 0 ? JobResult.Done("Removed") : JobResult.Fail("Windows refused to remove it (it may be needed by the system).");
        }
    }
}
