using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace HolyDeveloper.Core
{
    public class Tweak
    {
        public string Key, Name, Description;
        public bool Recommended, RestartExplorer, NeedsReboot;
        public Func<Action<string>, Task> Apply;
    }

    public static class Tweaks
    {
        const string Adv = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
        const string Cdm = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";

        static void Set(RegistryHive hive, string path, string name, object value, RegistryValueKind kind = RegistryValueKind.DWord)
        {
            using (var b = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64))
            using (var k = b.CreateSubKey(path, true))
                k.SetValue(name, value, kind);
        }
        static void U(string path, string name, int v) => Set(RegistryHive.CurrentUser, path, name, v);
        static void M(string path, string name, int v) => Set(RegistryHive.LocalMachine, path, name, v);
        static Task Done() => Task.FromResult(0);

        static Tweak T(string key, string name, string desc, Func<Action<string>, Task> apply,
                       bool rec = false, bool explorer = false, bool reboot = false)
            => new Tweak { Key = key, Name = name, Description = desc, Apply = apply, Recommended = rec, RestartExplorer = explorer, NeedsReboot = reboot };

        public static readonly List<Tweak> All = new List<Tweak>
        {
            T("dark", "Dark mode", "Dark theme for Windows and apps", l =>
            {
                const string p = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
                U(p, "AppsUseLightTheme", 0); U(p, "SystemUsesLightTheme", 0); return Done();
            }, rec: true, explorer: true),

            T("ext", "Show file extensions", "See .exe, .txt, .py at the end of file names", l =>
            { U(Adv, "HideFileExt", 0); return Done(); }, rec: true, explorer: true),

            T("hidden", "Show hidden files", "Show hidden files and folders in Explorer", l =>
            { U(Adv, "Hidden", 1); return Done(); }, explorer: true),

            T("thispc", "Open Explorer to 'This PC'", "Instead of Home / Quick access", l =>
            { U(Adv, "LaunchTo", 1); return Done(); }, rec: true, explorer: true),

            T("classicmenu", "Classic right-click menu", "Windows 11: full context menu without 'Show more options'", l =>
            {
                Set(RegistryHive.CurrentUser, @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32",
                    "", "", RegistryValueKind.String);
                return Done();
            }, rec: true, explorer: true),

            T("taskleft", "Taskbar icons on the left", "Windows 11: align taskbar to the left", l =>
            { U(Adv, "TaskbarAl", 0); return Done(); }, explorer: true),

            T("seconds", "Show seconds on the clock", "Taskbar clock shows seconds", l =>
            { U(Adv, "ShowSecondsInSystemClock", 1); return Done(); }, explorer: true),

            T("bing", "Remove web/Bing results from Start", "Start menu search only finds things on your PC", l =>
            {
                U(@"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1);
                U(@"Software\Microsoft\Windows\CurrentVersion\Search", "BingSearchEnabled", 0);
                return Done();
            }, rec: true, explorer: true),

            T("ads", "Turn off ads and suggestions", "No suggested apps, tips, lock-screen ads or auto-installed apps", l =>
            {
                foreach (var v in new[] { "SubscribedContent-338388Enabled", "SubscribedContent-338389Enabled",
                    "SubscribedContent-353694Enabled", "SubscribedContent-353696Enabled", "SubscribedContent-310093Enabled",
                    "SystemPaneSuggestionsEnabled", "SilentInstalledAppsEnabled", "SoftLandingEnabled",
                    "RotatingLockScreenOverlayEnabled", "PreInstalledAppsEnabled", "OemPreInstalledAppsEnabled" })
                    U(Cdm, v, 0);
                U(Adv, "ShowSyncProviderNotifications", 0);
                U(Adv, "Start_IrisRecommendations", 0);
                return Done();
            }, rec: true, explorer: true),

            T("telemetry", "Reduce telemetry and ad tracking", "Minimum diagnostic data, no advertising ID", l =>
            {
                M(@"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", 0);
                U(@"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 0);
                U(@"Software\Microsoft\Windows\CurrentVersion\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", 0);
                return Done();
            }, rec: true),

            T("copilot", "Turn off Copilot", "Hide Windows Copilot", l =>
            {
                U(@"Software\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", 1);
                U(Adv, "ShowCopilotButton", 0);
                return Done();
            }, explorer: true),

            T("mouse", "Turn off mouse acceleration", "Raw, consistent aim (gamers like this)", l =>
            {
                const string p = @"Control Panel\Mouse";
                Set(RegistryHive.CurrentUser, p, "MouseSpeed", "0", RegistryValueKind.String);
                Set(RegistryHive.CurrentUser, p, "MouseThreshold1", "0", RegistryValueKind.String);
                Set(RegistryHive.CurrentUser, p, "MouseThreshold2", "0", RegistryValueKind.String);
                return Done();
            }),

            T("stickykeys", "Stop the Sticky Keys pop-up", "No pop-up when you press Shift 5 times", l =>
            {
                Set(RegistryHive.CurrentUser, @"Control Panel\Accessibility\StickyKeys", "Flags", "506", RegistryValueKind.String);
                return Done();
            }),

            T("ultimate", "Ultimate Performance power plan", "Adds and turns on the fastest power plan", async l =>
            {
                var outp = await ProcessRunner.Capture("powercfg", "-duplicatescheme e9a42b02-d5df-448d-aa00-03f14749eb61");
                var m = Regex.Match(outp, @"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}");
                if (m.Success) { await ProcessRunner.Run("powercfg", "-setactive " + m.Value, l); l("Power plan: Ultimate Performance"); }
                else
                {
                    await ProcessRunner.Run("powercfg", "-setactive 8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c", l);
                    l("Ultimate plan not available here; switched to High Performance.");
                }
            }),

            T("hibernate", "Turn off hibernation", "Frees several GB on C: (removes hiberfil.sys)", l =>
                ProcessRunner.Run("powercfg", "-h off", l)),

            T("longpaths", "Enable long file paths", "Avoids 'path too long' errors with node_modules and Git", l =>
            { M(@"SYSTEM\CurrentControlSet\Control\FileSystem", "LongPathsEnabled", 1); return Done(); }, rec: true),

            T("devmode", "Developer Mode", "Allows symlinks without admin and sideloading apps", l =>
            {
                M(@"SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock", "AllowDevelopmentWithoutDevLicense", 1);
                return Done();
            }),

            T("wsl", "Install WSL + Ubuntu", "Linux inside Windows (needed by Docker). Needs a restart", l =>
                ProcessRunner.Run("wsl.exe", "--install -d Ubuntu --no-launch", l), reboot: true),

            T("sandbox", "Enable Windows Sandbox", "A throwaway Windows for testing unknown files (Pro only). Needs a restart", l =>
                ProcessRunner.Run("dism.exe", "/online /enable-feature /featurename:Containers-DisposableClientVM /all /norestart", l),
                reboot: true),
        };

        public static async Task CreateRestorePoint(Action<string> log)
        {
            log("Creating a restore point (so you can undo tweaks)...");
            try
            {
                // Windows allows one restore point per 24h by default; lift that so this one is created.
                M(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore", "SystemRestorePointCreationFrequency", 0);
            }
            catch { }
            await ProcessRunner.Run("powershell.exe", Env.PsArgs(
                "Enable-ComputerRestore -Drive \"$env:SystemDrive\\\"; Checkpoint-Computer -Description 'Holy Developer' -RestorePointType MODIFY_SETTINGS"),
                log, null, default, TimeSpan.FromMinutes(5));
        }

        public static async Task RestartExplorer(Action<string> log)
        {
            log("Restarting Explorer to apply changes...");
            await ProcessRunner.Run("taskkill.exe", "/f /im explorer.exe");
            // Windows restarts the shell by itself (as the normal user). Only start it if that didn't happen.
            await Task.Delay(3000);
            if (System.Diagnostics.Process.GetProcessesByName("explorer").Length == 0)
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe") { UseShellExecute = true });
        }
    }
}
