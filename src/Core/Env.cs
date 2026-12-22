using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Text;

namespace HolyDeveloper.Core
{
    public static class Env
    {
        public static readonly bool IsAdmin = CheckAdmin();
        public static readonly string TempDir = Path.Combine(Path.GetTempPath(), "HolyDeveloper");
        public static readonly string WingetTemp = Path.Combine(Path.GetTempPath(), "WinGet");
        public static int WindowsBuild => Environment.OSVersion.Version.Build;
        public static bool IsWindows11 => WindowsBuild >= 22000;

        static bool CheckAdmin()
        {
            try { using (var id = WindowsIdentity.GetCurrent()) return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator); }
            catch { return false; }
        }

        /// <summary>Re-reads PATH from the registry so tools installed a moment ago are found.</summary>
        public static void RefreshPath()
        {
            var machine = Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.Machine) ?? "";
            var user = Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.User) ?? "";
            var extra = new[]
            {
                @"%LOCALAPPDATA%\Microsoft\WindowsApps", @"%ProgramFiles%\Git\cmd", @"%ProgramFiles%\nodejs", @"%APPDATA%\npm",
                @"%LOCALAPPDATA%\Programs\Microsoft VS Code\bin", @"%ProgramFiles%\Microsoft VS Code\bin",
                @"%LOCALAPPDATA%\Microsoft\WinGet\Links", @"%ProgramFiles%\WinGet\Links",
            };
            var all = (machine + ";" + user).Split(';').Concat(extra)
                .Select(Environment.ExpandEnvironmentVariables)
                .Where(x => x.Trim().Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase);
            Environment.SetEnvironmentVariable("PATH", string.Join(";", all));
        }

        public static string Which(string exe)
        {
            foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
            {
                try { var p = Path.Combine(dir.Trim(), exe); if (File.Exists(p)) return p; }
                catch { }
            }
            return null;
        }

        public static string FirstExisting(params string[] paths)
            => paths.Select(Environment.ExpandEnvironmentVariables).FirstOrDefault(File.Exists);

        /// <summary>Arguments for powershell.exe that run a script with no quoting problems and UTF-8 output.</summary>
        public static string PsArgs(string script)
            => "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " +
               Convert.ToBase64String(Encoding.Unicode.GetBytes("$ProgressPreference='SilentlyContinue';[Console]::OutputEncoding=[Text.Encoding]::UTF8;" + script));

        public static string Q(string s) => "\"" + (s ?? "").Replace("\"", "") + "\"";

        public static string Bytes(double b)
        {
            if (b < 0) return "?";
            string[] u = { "B", "KB", "MB", "GB", "TB" };
            int i = 0;
            while (b >= 1024 && i < u.Length - 1) { b /= 1024; i++; }
            return (i == 0 ? b.ToString("0") : b.ToString(b >= 100 ? "0" : "0.0")) + " " + u[i];
        }
    }

    /// <summary>App-wide log: written to a UTF-8 file and forwarded to the UI.</summary>
    public static class Logger
    {
        static readonly object gate = new object();
        public static string FilePath { get; private set; }
        public static event Action<string> Line;

        static Logger()
        {
            try
            {
                Directory.CreateDirectory(Env.TempDir);
                // Keep the 10 most recent logs
                foreach (var old in new DirectoryInfo(Env.TempDir).GetFiles("log-*.txt").OrderByDescending(f => f.LastWriteTime).Skip(9))
                    try { old.Delete(); } catch { }
                FilePath = Path.Combine(Env.TempDir, "log-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt");
                File.WriteAllText(FilePath, "", new UTF8Encoding(true));
            }
            catch { }
        }

        public static void Write(string text)
        {
            if (text == null) return;
            var stamped = DateTime.Now.ToString("HH:mm:ss") + "  " + text;
            lock (gate)
            {
                try { if (FilePath != null) File.AppendAllText(FilePath, stamped + Environment.NewLine, Encoding.UTF8); } catch { }
            }
            Line?.Invoke(stamped);
        }
    }
}
