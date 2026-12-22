using System;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HolyDeveloper.Core;

namespace HolyDeveloper.UI
{
    public static class Glass
    {
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        /// <summary>Dark title-bar buttons everywhere; real acrylic blur on Windows 11 22H2+. Returns true when acrylic is on.</summary>
        public static bool Apply(Window w)
        {
            try
            {
                var h = new WindowInteropHelper(w).Handle;
                int on = 1;
                DwmSetWindowAttribute(h, 20, ref on, 4);              // DWMWA_USE_IMMERSIVE_DARK_MODE
                if (Env.WindowsBuild >= 22000) { int round = 2; DwmSetWindowAttribute(h, 33, ref round, 4); } // rounded corners
                if (Env.WindowsBuild >= 22523)
                {
                    int acrylic = 3;                                  // DWMSBT_TRANSIENTWINDOW (acrylic)
                    if (DwmSetWindowAttribute(h, 38, ref acrylic, 4) == 0)
                    {
                        var src = HwndSource.FromHwnd(h);
                        if (src?.CompositionTarget != null) src.CompositionTarget.BackgroundColor = Colors.Transparent;
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }
    }

    public static class IconCache
    {
        static readonly ConcurrentDictionary<string, ImageSource> cache = new ConcurrentDictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);
        static readonly ConcurrentDictionary<string, ImageSource> logos = new ConcurrentDictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The bundled icon of a catalog app (Assets/Icons/&lt;slug&gt;.png), or null to keep the letter avatar.</summary>
        public static ImageSource Logo(string appName)
        {
            if (string.IsNullOrEmpty(appName)) return null;
            return logos.GetOrAdd(appName, n =>
            {
                var slug = System.Text.RegularExpressions.Regex.Replace(n.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
                try
                {
                    var info = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/Icons/" + slug + ".png"));
                    if (info == null) return null;
                    using (var st = info.Stream)
                    {
                        var bmp = new BitmapImage();
                        bmp.BeginInit(); bmp.CacheOption = BitmapCacheOption.OnLoad; bmp.StreamSource = st; bmp.EndInit();
                        bmp.Freeze();
                        return bmp;
                    }
                }
                catch { return null; } // no bundled icon for this app
            });
        }

        /// <summary>The Start-menu icon of an installed Windows (Store) app, read from its manifest. Call off the UI thread.</summary>
        public static ImageSource StoreLogo(string installDir)
        {
            if (string.IsNullOrEmpty(installDir)) return null;
            if (cache.TryGetValue("appx:" + installDir, out var hit)) return hit;
            ImageSource img = null;
            try
            {
                var manifest = System.IO.Path.Combine(installDir, "AppxManifest.xml");
                if (System.IO.File.Exists(manifest))
                {
                    var doc = System.Xml.Linq.XDocument.Load(manifest);
                    string rel = null;
                    foreach (var el in doc.Descendants())
                        if (el.Name.LocalName == "VisualElements")
                        {
                            foreach (var a in el.Attributes()) if (a.Name.LocalName == "Square44x44Logo") { rel = a.Value; break; }
                            if (rel != null) break;
                        }
                    if (rel == null)
                        foreach (var el in doc.Descendants())
                            if (el.Name.LocalName == "Logo" && el.Parent?.Name.LocalName == "Properties") { rel = el.Value; break; }
                    var file = BestAsset(installDir, rel);
                    if (file != null)
                    {
                        var bmp = new BitmapImage();
                        bmp.BeginInit(); bmp.CacheOption = BitmapCacheOption.OnLoad; bmp.DecodePixelWidth = 48;
                        bmp.UriSource = new Uri(file); bmp.EndInit();
                        bmp.Freeze();
                        img = bmp;
                    }
                }
            }
            catch { img = null; }
            cache["appx:" + installDir] = img;
            return img;
        }

        // "Assets\Square44x44Logo.png" is stored as qualified variants: prefer unplated ~48px, then any target size, then scale-200/100.
        static string BestAsset(string root, string rel)
        {
            if (string.IsNullOrWhiteSpace(rel)) return null;
            var full = System.IO.Path.Combine(root, rel.Replace('/', '\\'));
            if (System.IO.File.Exists(full)) return full;
            var dir = System.IO.Path.GetDirectoryName(full);
            if (!System.IO.Directory.Exists(dir)) return null;
            var stem = System.IO.Path.GetFileNameWithoutExtension(full);
            var files = System.IO.Directory.GetFiles(dir, stem + ".*" + System.IO.Path.GetExtension(full));
            if (files.Length == 0) return null;
            int Score(string f)
            {
                var n = System.IO.Path.GetFileName(f).ToLowerInvariant();
                if (n.Contains("contrast-")) return -1000;
                int score = 0;
                var m = System.Text.RegularExpressions.Regex.Match(n, @"targetsize-(\d+)");
                if (m.Success) { int t = int.Parse(m.Groups[1].Value); score += 500 - Math.Abs(t - 48) * 4 - (t < 32 ? 200 : 0); }
                if (n.Contains("altform-unplated")) score += 300;
                if (n.Contains("altform-lightunplated")) score -= 100;
                if (n.Contains("scale-200")) score += 150; else if (n.Contains("scale-100")) score += 100;
                return score;
            }
            string best = null; int bestScore = int.MinValue;
            foreach (var f in files) { int sc = Score(f); if (sc > bestScore) { best = f; bestScore = sc; } }
            return bestScore < -500 ? null : best;
        }

        /// <summary>Extracts the icon of an exe/ico (call off the UI thread; result is frozen).</summary>
        public static ImageSource Get(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            if (cache.TryGetValue(path, out var hit)) return hit;
            ImageSource img = null;
            try
            {
                if (path.EndsWith(".ico", StringComparison.OrdinalIgnoreCase))
                {
                    var dec = new IconBitmapDecoder(new Uri(path), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                    BitmapFrame best = null;
                    foreach (var f in dec.Frames) if (best == null || Math.Abs(f.PixelWidth - 32) < Math.Abs(best.PixelWidth - 32)) best = f;
                    img = best;
                }
                else
                {
                    using (var ico = System.Drawing.Icon.ExtractAssociatedIcon(path))
                    {
                        if (ico != null)
                        {
                            var bs = Imaging.CreateBitmapSourceFromHIcon(ico.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                            img = bs;
                        }
                    }
                }
                img?.Freeze();
            }
            catch { img = null; }
            cache[path] = img;
            return img;
        }
    }
}
