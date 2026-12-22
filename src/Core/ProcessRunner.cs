using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace HolyDeveloper.Core
{
    public sealed class RunResult
    {
        public int ExitCode;
        public bool Cancelled;
        public bool TimedOut;
        public string Output = "";
        public bool Ok => !Cancelled && !TimedOut && ExitCode == 0;
    }

    /// <summary>
    /// Runs a child process hidden, streams its output, reports progress lines separately,
    /// and can be stopped at any moment: Stop kills the whole process tree (installers included).
    /// It never blocks on the output pipes after the process exits, because installers often start
    /// background services that inherit those pipes and keep them open forever.
    /// </summary>
    public static class ProcessRunner
    {
        static readonly HashSet<int> live = new HashSet<int>();

        /// <summary>Kills every process this app started that is still running (used on exit).</summary>
        public static void KillAll()
        {
            int[] pids;
            lock (live) pids = live.ToArray();
            foreach (var pid in pids) { try { ProcessTree.Kill(pid); } catch { } }
        }

        public static async Task<RunResult> Run(string file, string args,
            Action<string> onLine = null, Action<string> onProgress = null,
            CancellationToken ct = default, TimeSpan? timeout = null, bool capture = false, Action<int> onStarted = null)
        {
            var result = new RunResult();
            var psi = new ProcessStartInfo(file, args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.System),
            };

            var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
            var exited = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            p.Exited += (s, e) => exited.TrySetResult(true);
            var captured = capture ? new StringBuilder() : null;

            try { p.Start(); }
            catch (Exception ex)
            {
                onLine?.Invoke("Could not start " + file + ": " + ex.Message);
                result.ExitCode = -1;
                return result;
            }
            try { p.StandardInput.Close(); } catch { } // any prompt reads EOF instead of waiting forever

            int pid = p.Id;
            lock (live) live.Add(pid);
            try { onStarted?.Invoke(pid); } catch { }
            Action<string> line = l => { if (captured != null) lock (captured) captured.AppendLine(l); onLine?.Invoke(l); };
            var readOut = Task.Run(() => Pump(p.StandardOutput, line, onProgress));
            var readErr = Task.Run(() => Pump(p.StandardError, line, onProgress));

            var cancelTask = Task.Delay(Timeout.Infinite, ct);
            var timeoutTask = timeout.HasValue ? Task.Delay(timeout.Value) : Task.Delay(Timeout.Infinite);
            var first = await Task.WhenAny(exited.Task, cancelTask, timeoutTask).ConfigureAwait(false);

            if (first != exited.Task)
            {
                result.Cancelled = first == cancelTask;
                result.TimedOut = first == timeoutTask;
                ProcessTree.Kill(pid);
                await Task.WhenAny(exited.Task, Task.Delay(5000)).ConfigureAwait(false);
            }

            // Give the readers a moment to drain; never wait for pipes held open by orphaned children.
            await Task.WhenAny(Task.WhenAll(readOut, readErr), Task.Delay(1500)).ConfigureAwait(false);
            try { result.ExitCode = p.HasExited ? p.ExitCode : -1; } catch { result.ExitCode = -1; }
            if (captured != null) lock (captured) result.Output = captured.ToString();
            lock (live) live.Remove(pid);
            try { p.Dispose(); } catch { }
            return result;
        }

        /// <summary>Runs through cmd.exe so .cmd shims (npm, code) and PATH lookups work.</summary>
        public static Task<RunResult> Cmd(string commandLine, Action<string> onLine = null, CancellationToken ct = default, TimeSpan? timeout = null)
            => Run(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d /s /c \"" + commandLine + "\"", onLine, null, ct, timeout);

        public static async Task<string> Capture(string file, string args, TimeSpan? timeout = null, CancellationToken ct = default)
            => (await Run(file, args, null, null, ct, timeout ?? TimeSpan.FromMinutes(3), capture: true).ConfigureAwait(false)).Output;

        // Splits the stream on \n (log lines) and \r (in-place progress redraws).
        static void Pump(StreamReader reader, Action<string> onLine, Action<string> onProgress)
        {
            var buf = new char[4096];
            var cur = new StringBuilder();
            bool pendingCr = false; // saw '\r': either CRLF (a normal line end) or a lone CR (progress redraw)
            try
            {
                int n;
                while ((n = reader.Read(buf, 0, buf.Length)) > 0)
                {
                    for (int i = 0; i < n; i++)
                    {
                        char c = buf[i];
                        if (pendingCr)
                        {
                            pendingCr = false;
                            if (c == '\n') { Emit(cur.ToString(), onLine, onProgress); cur.Clear(); continue; }
                            // Lone CR: the text so far was redrawn in place
                            if (cur.Length > 0) { var seg = cur.ToString(); if (IsProgress(seg)) onProgress?.Invoke(seg.Trim()); else Emit(seg, onLine, onProgress); }
                            cur.Clear();
                        }
                        if (c == '\n') { Emit(cur.ToString(), onLine, onProgress); cur.Clear(); }
                        else if (c == '\r') pendingCr = true;
                        else cur.Append(c);
                    }
                    // A progress redraw that hasn't been terminated yet
                    if (cur.Length > 0 && IsProgress(cur.ToString())) onProgress?.Invoke(cur.ToString().Trim());
                }
                if (cur.Length > 0) Emit(cur.ToString(), onLine, onProgress);
            }
            catch { }
        }

        static void Emit(string raw, Action<string> onLine, Action<string> onProgress)
        {
            var l = raw.TrimEnd();
            if (l.Trim().Length == 0) return;
            if (IsProgress(l)) { onProgress?.Invoke(l.Trim()); return; }
            if (l.Trim().All(ch => ch == '-' || ch == '\\' || ch == '|' || ch == '/')) { if (l.Trim().Length > 2) onLine?.Invoke(l); return; }
            onLine?.Invoke(l);
        }

        public static bool IsProgress(string s) =>
            s.IndexOf('█') >= 0 || s.IndexOf('▒') >= 0 ||
            (s.Trim().Length <= 2 && s.Trim().All(ch => ch == '-' || ch == '\\' || ch == '|' || ch == '/'));
    }

    public static class ProcessTree
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct PROCESSENTRY32
        {
            public uint dwSize, cntUsage, th32ProcessID;
            public IntPtr th32DefaultHeapID;
            public uint th32ModuleID, cntThreads, th32ParentProcessID;
            public int pcPriClassBase;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile;
        }
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32First(IntPtr snap, ref PROCESSENTRY32 e);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32Next(IntPtr snap, ref PROCESSENTRY32 e);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder name, ref int size);

        /// <summary>Parent PID of every running process, keyed by PID.</summary>
        public static Dictionary<int, int> ParentMap()
        {
            var map = new Dictionary<int, int>();
            var snap = CreateToolhelp32Snapshot(0x2, 0);
            if (snap == IntPtr.Zero || snap == new IntPtr(-1)) return map;
            try
            {
                var e = new PROCESSENTRY32 { dwSize = (uint)Marshal.SizeOf(typeof(PROCESSENTRY32)) };
                if (Process32First(snap, ref e))
                    do map[(int)e.th32ProcessID] = (int)e.th32ParentProcessID; while (Process32Next(snap, ref e));
            }
            finally { CloseHandle(snap); }
            return map;
        }

        public static List<int> Descendants(int root)
        {
            var map = ParentMap();
            var result = new List<int>();
            var queue = new Queue<int>(); queue.Enqueue(root);
            while (queue.Count > 0)
            {
                int cur = queue.Dequeue();
                foreach (var kv in map)
                    if (kv.Value == cur && kv.Key != cur && kv.Key != root && !result.Contains(kv.Key))
                    { result.Add(kv.Key); queue.Enqueue(kv.Key); }
            }
            return result;
        }

        /// <summary>Kills the process and everything it started, children first.</summary>
        public static void Kill(int pid)
        {
            List<int> kids;
            try { kids = Descendants(pid); } catch { kids = new List<int>(); }
            kids.Reverse();
            foreach (var k in kids.Concat(new[] { pid }))
            {
                try
                {
                    using (var proc = Process.GetProcessById(k))
                    {
                        // Never touch the shared Windows Installer service; it rolls back on its own.
                        if (proc.ProcessName.Equals("msiexec", StringComparison.OrdinalIgnoreCase) && k != pid && IsService(k)) continue;
                        proc.Kill();
                    }
                }
                catch { }
            }
        }

        static bool IsService(int pid)
        {
            try { return ParentMap().TryGetValue(pid, out var parent) && Process.GetProcessById(parent).ProcessName.Equals("services", StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }

        public static string ImagePath(int pid)
        {
            var h = OpenProcess(0x1000, false, pid); // PROCESS_QUERY_LIMITED_INFORMATION
            if (h == IntPtr.Zero) return null;
            try
            {
                var sb = new StringBuilder(1024); int size = sb.Capacity;
                return QueryFullProcessImageName(h, 0, sb, ref size) ? sb.ToString() : null;
            }
            finally { CloseHandle(h); }
        }
    }
}
