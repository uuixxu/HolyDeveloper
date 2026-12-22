using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using HolyDeveloper.Core;

namespace HolyDeveloper
{
    public partial class App : Application
    {
        static Mutex single;

        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);

        protected override void OnStartup(StartupEventArgs e)
        {
            // One copy at a time: two copies would fight over winget and the installers.
            single = new Mutex(true, @"Local\HolyDeveloper.SingleInstance", out bool first);
            if (!first)
            {
                try
                {
                    var me = Process.GetCurrentProcess();
                    foreach (var p in Process.GetProcessesByName(me.ProcessName))
                        if (p.Id != me.Id && p.MainWindowHandle != IntPtr.Zero) { ShowWindow(p.MainWindowHandle, 9); SetForegroundWindow(p.MainWindowHandle); }
                }
                catch { }
                Shutdown();
                return;
            }

            DispatcherUnhandledException += (s, ex) =>
            {
                Logger.Write("Unexpected error: " + ex.Exception);
                ex.Handled = true;
                try { (MainWindow as MainWindow)?.ShowError(ex.Exception.Message); } catch { }
            };
            AppDomain.CurrentDomain.UnhandledException += (s, ex) => Logger.Write("Fatal error: " + ex.ExceptionObject);
            TaskScheduler.UnobservedTaskException += (s, ex) => { Logger.Write("Background error: " + ex.Exception?.GetBaseException().Message); ex.SetObserved(); };

            base.OnStartup(e);
            var win = new MainWindow(e.Args.Length > 0 ? e.Args[0] : null);
            MainWindow = win;
            win.Show();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            try { single?.ReleaseMutex(); } catch { }
            base.OnExit(e);
        }
    }
}
