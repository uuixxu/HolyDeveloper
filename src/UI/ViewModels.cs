using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using HolyDeveloper.Core;

namespace HolyDeveloper.UI
{
    public abstract class Notify : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        protected bool Set<T>(ref T field, T value, [CallerMemberName] string name = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return false;
            field = value;
            Raise(name);
            return true;
        }
        protected void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public static class Avatars
    {
        static readonly (string a, string b)[] Pairs =
        {
            ("#FFD0E1", "#FF8DB6"), ("#E5D0FF", "#A982FF"), ("#FFE0C7", "#FF9E7A"),
            ("#CDE8FF", "#7DB4FF"), ("#C9F5DF", "#5ED19D"), ("#FFD6D6", "#FF8A9A"), ("#FFF1C2", "#F4C14E"),
        };
        static readonly Dictionary<int, Brush> cache = new Dictionary<int, Brush>();

        public static Brush For(string name)
        {
            int h = 0;
            foreach (var c in name ?? "") h = unchecked(h * 31 + c);
            int i = Math.Abs(h % Pairs.Length);
            if (cache.TryGetValue(i, out var b)) return b;
            var g = new LinearGradientBrush((Color)ColorConverter.ConvertFromString(Pairs[i].a), (Color)ColorConverter.ConvertFromString(Pairs[i].b), 45);
            g.Freeze();
            return cache[i] = g;
        }

        public static string Initial(string name)
        {
            foreach (var c in name ?? "") if (char.IsLetterOrDigit(c)) return char.ToUpperInvariant(c).ToString();
            return "?";
        }
    }

    public class AppItem : Notify
    {
        public AppDef Def { get; }
        public string Name => Def.Name;
        public string Description => Def.Description;
        public string Category => Def.Category;
        public string Initial { get; }
        public Brush Avatar { get; }
        public ImageSource Icon { get; }
        public bool HasIcon => Icon != null;
        public string SearchText { get; }
        public ObservableCollection<VersionItem> Versions { get; } = new ObservableCollection<VersionItem>();
        public VersionItem Latest { get; }
        public bool VersionsLoaded, VersionsLoading;

        public AppItem(AppDef def)
        {
            Def = def;
            Initial = Avatars.Initial(def.Name);
            Avatar = Avatars.For(def.Name);
            Icon = IconCache.Logo(def.Name);
            Latest = new VersionItem { Id = def.DefaultId, Version = null, Display = def.IsFamily ? "Latest (" + Short(def.DefaultId) + ")" : "Latest" };
            Versions.Add(Latest);
            selectedVersion = Latest;
            SearchText = (def.Name + " " + def.Description + " " + def.Category + " " + string.Join(" ", def.Ids)).ToLowerInvariant();
        }

        static string Short(string id)
        {
            var parts = id.Split('.');
            var last = parts[parts.Length - 1];
            return char.IsDigit(last[0]) ? (parts.Length >= 2 && char.IsDigit(parts[parts.Length - 2][0]) ? parts[parts.Length - 2] + "." + last : last) : last;
        }

        bool isSelected;
        public bool IsSelected { get => isSelected; set { if (Set(ref isSelected, value)) SelectionChanged?.Invoke(this); } }
        public static event Action<AppItem> SelectionChanged;

        VersionItem selectedVersion;
        public VersionItem SelectedVersion { get => selectedVersion; set { if (value != null) Set(ref selectedVersion, value); } }

        string installedId, installedVersion;
        public string InstalledId { get => installedId; set { if (Set(ref installedId, value)) { Raise(nameof(IsInstalled)); Raise(nameof(InstalledText)); } } }
        public string InstalledVersion { get => installedVersion; set { if (Set(ref installedVersion, value)) Raise(nameof(InstalledText)); } }
        public bool IsInstalled => installedId != null;
        public string InstalledText => installedId == null ? "" :
            "Installed" + (string.IsNullOrEmpty(installedVersion) || installedVersion == "Unknown" ? "" : " · " + installedVersion);

        bool visible = true;
        public bool IsVisible { get => visible; set => Set(ref visible, value); }
        public bool CanPickVersion => Def.CanListVersions;
        public string Tooltip => Def.Name + "\n" + Def.Description + "\nwinget id: " + string.Join(", ", Def.Ids);
    }

    public class CategoryItem : Notify
    {
        public string Key { get; set; }
        public string Label { get; set; }
        public override string ToString() => Label;
        int count;
        public int Count { get => count; set => Set(ref count, value); }
    }

    public class TweakItem : Notify
    {
        public Tweak Tweak { get; }
        public TweakItem(Tweak t) { Tweak = t; }
        public string Name => Tweak.Name;
        public override string ToString() => Tweak.Name;
        public string Description => Tweak.Description;
        public bool Recommended => Tweak.Recommended;
        public string Badge => Tweak.NeedsReboot ? "Needs restart" : null;
        public string Tooltip => Tweak.Description + (Tweak.NeedsReboot ? "\nTakes effect after a restart." : Tweak.RestartExplorer ? "\nThe taskbar and Explorer refresh for a moment to apply it." : "");
        bool on;
        public bool IsOn { get => on; set { if (Set(ref on, value)) Changed?.Invoke(); } }
        public static event Action Changed;
    }

    public class ExtItem : Notify
    {
        public string Id { get; set; }
        public string Name { get; set; }
        bool on;
        public bool IsOn { get => on; set => Set(ref on, value); }
    }

    public enum JobStatus { Queued, Running, Done, Already, Restart, Failed, Skipped, Cancelled }

    public class JobItem : Notify
    {
        public string Key { get; set; }          // identifies the task, so the same thing is never queued twice
        public string Title { get; set; }
        public override string ToString() => Title;
        public string Kind { get; set; }         // Preparing, Safety, Install, Uninstall, Remove, Tweak or Dev setup
        public string Initial => Avatars.Initial(Title);
        public Brush Avatar => Avatars.For(Title);
        ImageSource icon;
        public ImageSource Icon { get => icon ?? App?.Icon; set => icon = value; }
        public bool HasIcon => Icon != null;
        public Func<JobContext, Task<JobResult>> Work { get; set; }
        public AppItem App { get; set; }
        public Action<JobResult> AfterDone { get; set; }
        public CancellationTokenSource Cts;
        public bool SkipRequested;

        JobStatus status;
        public JobStatus Status
        {
            get => status;
            set { if (Set(ref status, value)) { Raise(nameof(StatusGlyph)); Raise(nameof(StatusBrush)); Raise(nameof(IsRunning)); Raise(nameof(IsFinished)); Raise(nameof(StatusText)); } }
        }
        public bool IsRunning => status == JobStatus.Running;
        public bool IsFinished => status != JobStatus.Queued && status != JobStatus.Running;

        string message;
        public string Message { get => message; set { if (Set(ref message, value)) Raise(nameof(StatusText)); } }
        public string StatusText
        {
            get
            {
                if (!string.IsNullOrEmpty(message) && status != JobStatus.Running && status != JobStatus.Queued) return message;
                switch (status)
                {
                    case JobStatus.Queued: return "Waiting";
                    case JobStatus.Running: return phase ?? "Working";
                    case JobStatus.Done: return "Done";
                    case JobStatus.Already: return "Already done";
                    case JobStatus.Restart: return "Restart to finish";
                    case JobStatus.Skipped: return "Skipped";
                    case JobStatus.Cancelled: return "Stopped";
                    default: return "Failed";
                }
            }
        }

        public string StatusGlyph
        {
            get
            {
                switch (status)
                {
                    case JobStatus.Queued: return "\uE916";      // stopwatch
                    case JobStatus.Running: return "\uE895";     // sync
                    case JobStatus.Done: return "\uE73E";        // check
                    case JobStatus.Already: return "\uE73E";
                    case JobStatus.Restart: return "\uE777";     // restart arrow
                    case JobStatus.Skipped: return "\uE893";     // next
                    case JobStatus.Cancelled: return "\uE71A";   // stop
                    default: return "\uE711";                    // x
                }
            }
        }

        public Brush StatusBrush
        {
            get
            {
                switch (status)
                {
                    case JobStatus.Done: case JobStatus.Already: return Res("Success");
                    case JobStatus.Restart: return Res("Warn");
                    case JobStatus.Failed: return Res("Danger");
                    case JobStatus.Running: return Res("Accent");
                    default: return Res("Muted");
                }
            }
        }
        static Brush Res(string key) => (Brush)System.Windows.Application.Current.FindResource(key);

        string phase, detail, attention;
        double progress; bool indeterminate = true;
        public string Phase { get => phase; set { if (Set(ref phase, value)) Raise(nameof(StatusText)); } }
        public string Detail { get => detail; set => Set(ref detail, value); }
        public double Progress { get => progress; set => Set(ref progress, value); }
        public bool Indeterminate { get => indeterminate; set => Set(ref indeterminate, value); }
        public string Attention { get => attention; set { if (Set(ref attention, value)) Raise(nameof(HasAttention)); } }
        public bool HasAttention => !string.IsNullOrEmpty(attention);
    }

    public class ProgramItem : Notify
    {
        public InstalledProgram P { get; }
        public ProgramItem(InstalledProgram p) { P = p; }
        public string Name => P.Name;
        public override string ToString() => P.Name;
        public string Publisher => string.IsNullOrEmpty(P.Publisher) ? "Unknown publisher" : P.Publisher;
        public string Version => P.Version;
        public string SizeText => P.SizeBytes > 0 ? Env.Bytes(P.SizeBytes) : "";
        public string DateText => P.InstallDate?.ToString("d MMM yyyy") ?? "";
        public string Initial => Avatars.Initial(P.Name);
        public Brush Avatar => Avatars.For(P.Name);
        public string Meta => string.Join("  ·  ", new[] { Publisher, P.Version, SizeText, DateText }).Replace("  ·    ·  ", "  ·  ").Trim(' ', '·');
        public string SearchText => (P.Name + " " + P.Publisher).ToLowerInvariant();
        ImageSource icon;
        public ImageSource Icon { get => icon; set { if (Set(ref icon, value)) Raise(nameof(HasIcon)); } }
        public bool HasIcon => icon != null;
        bool sel;
        public bool IsSelected { get => sel; set { if (Set(ref sel, value)) Changed?.Invoke(); } }
        public static event Action Changed;
        bool busy;
        public bool Busy { get => busy; set => Set(ref busy, value); }
    }

    public class StoreAppItem : Notify
    {
        public StoreApp A { get; }
        public StoreAppItem(StoreApp a) { A = a; }
        public string Name => A.Name;
        public override string ToString() => A.Name;
        public string PackageName => A.PackageName;
        public bool Recommended => A.Recommended;
        public string Initial => Avatars.Initial(A.Name);
        public Brush Avatar => Avatars.For(A.Name);
        public string SearchText => (A.Name + " " + A.PackageName).ToLowerInvariant();
        ImageSource icon;
        public ImageSource Icon { get => icon; set { if (Set(ref icon, value)) Raise(nameof(HasIcon)); } }
        public bool HasIcon => icon != null;
        bool sel;
        public bool IsSelected { get => sel; set { if (Set(ref sel, value)) Changed?.Invoke(); } }
        public static event Action Changed;
        bool busy;
        public bool Busy { get => busy; set => Set(ref busy, value); }
    }

    public class Toast : Notify
    {
        public string Text { get; set; }
        public string Glyph { get; set; }
        public Brush Brush { get; set; }
    }
}
