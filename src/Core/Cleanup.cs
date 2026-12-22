using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace HolyDeveloper.Core
{
    /// <summary>Removes what installs leave behind: downloaded installers, temp folders, and stuck installer processes.</summary>
    public static class Cleanup
    {
        static readonly string[] Keep = { "cache", "defaultState" };

        public static bool WingetIsRunning()
        {
            try { return Process.GetProcessesByName("winget").Length > 0; } catch { return false; }
        }

        /// <summary>Deletes %TEMP%\WinGet\&lt;id&gt;.* (winget leaves these behind, even after a successful install).</summary>
        public static long PackageTemp(string packageId)
        {
            if (string.IsNullOrEmpty(packageId) || !Directory.Exists(Env.WingetTemp)) return 0;
            long freed = 0;
            foreach (var dir in Directory.GetDirectories(Env.WingetTemp))
            {
                var name = Path.GetFileName(dir);
                if (name.StartsWith(packageId + ".", StringComparison.OrdinalIgnoreCase) || name.Equals(packageId, StringComparison.OrdinalIgnoreCase))
                    freed += DeleteDir(dir);
            }
            return freed;
        }

        /// <summary>Deletes every downloaded installer winget left behind and our own temp files.</summary>
        public static long All()
        {
            long freed = 0;
            if (Directory.Exists(Env.WingetTemp))
                foreach (var dir in Directory.GetDirectories(Env.WingetTemp))
                    if (!Keep.Contains(Path.GetFileName(dir), StringComparer.OrdinalIgnoreCase))
                        freed += DeleteDir(dir);
            if (Directory.Exists(Env.TempDir))
            {
                foreach (var f in Directory.GetFiles(Env.TempDir).Where(f => !Path.GetFileName(f).StartsWith("log-")))
                    freed += DeleteFile(f);
                foreach (var d in Directory.GetDirectories(Env.TempDir)) freed += DeleteDir(d);
            }
            return freed;
        }

        /// <summary>Installers still running out of winget's temp folder with no winget behind them are stuck: kill them.</summary>
        public static int KillOrphanInstallers(Action<string> log)
        {
            if (WingetIsRunning()) return 0; // someone may be using winget right now
            int killed = 0;
            var root = Env.WingetTemp.TrimEnd('\\') + "\\";
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    var path = ProcessTree.ImagePath(p.Id);
                    if (path != null && path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                    {
                        log?.Invoke("Stopping a stuck installer from an earlier run: " + Path.GetFileName(path));
                        ProcessTree.Kill(p.Id);
                        killed++;
                    }
                }
                catch { }
                finally { p.Dispose(); }
            }
            if (killed > 0) Thread.Sleep(1000);
            return killed;
        }

        public static long DirSize(string dir)
        {
            try { return new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => { try { return f.Length; } catch { return 0L; } }); }
            catch { return 0; }
        }

        public static long DeleteDir(string dir)
        {
            long size = DirSize(dir);
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    if (!Directory.Exists(dir)) return size;
                    foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                        try { File.SetAttributes(f, FileAttributes.Normal); } catch { }
                    Directory.Delete(dir, true);
                    return size;
                }
                catch { Thread.Sleep(400); }
            }
            return Math.Max(0, size - DirSize(dir));
        }

        static long DeleteFile(string f)
        {
            try { var len = new FileInfo(f).Length; File.Delete(f); return len; } catch { return 0; }
        }
    }
}
