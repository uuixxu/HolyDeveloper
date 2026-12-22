using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace HolyDeveloper.Core
{
    /// <summary>Finds visible windows opened by an installer, so a hidden question never blocks setup silently.</summary>
    public static class WindowWatch
    {
        delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr l);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        struct RECT { public int L, T, R, B; }

        public static List<KeyValuePair<IntPtr, string>> VisibleWindowsOf(ICollection<int> pids)
        {
            var list = new List<KeyValuePair<IntPtr, string>>();
            if (pids == null || pids.Count == 0) return list;
            EnumWindows((h, l) =>
            {
                if (!IsWindowVisible(h)) return true;
                GetWindowThreadProcessId(h, out var pid);
                if (!pids.Contains(pid)) return true;
                if (GetWindowRect(h, out var r) && (r.R - r.L < 60 || r.B - r.T < 40)) return true; // tiny helper windows
                var sb = new StringBuilder(256);
                GetWindowText(h, sb, 256);
                if (sb.Length > 0) list.Add(new KeyValuePair<IntPtr, string>(h, sb.ToString()));
                return true;
            }, IntPtr.Zero);
            return list;
        }

        public static void BringToFront(IntPtr h)
        {
            try { ShowWindow(h, 9); SetForegroundWindow(h); } catch { }
        }
    }
}
