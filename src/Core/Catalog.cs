using System.Collections.Generic;

namespace HolyDeveloper.Core
{
    /// <summary>One installable entry. A "family" groups several winget IDs
    /// (e.g. Python 3.10..3.15) so the version list shows every release of all of them.</summary>
    public class AppDef
    {
        public string Name;
        public string Category;
        public string Description;
        public string[] Ids;          // first one is the default for "Latest"
        public string Source = "winget";
        public string CustomArgs;     // passed to winget --custom (appended to installer silent args)

        public bool IsFamily => Ids.Length > 1;
        public bool CanListVersions => Source == "winget";
        public string DefaultId => Ids[0];
    }

    public static class Catalog
    {
        public static readonly string[] Categories =
        {
            "Browsers", "Languages & Runtimes", "Editors & IDEs", "Developer Tools", "SDKs & Redistributables",
            "AI", "Communication", "Media & Creative", "Utilities", "Hardware & Monitoring", "Gaming", "Office & Notes"
        };

        public static readonly List<AppDef> Apps = new List<AppDef>();

        static string cat;
        static void C(string c) => cat = c;
        static AppDef A(string name, string id, string desc)
        {
            var a = new AppDef { Name = name, Category = cat, Description = desc, Ids = new[] { id } };
            Apps.Add(a);
            return a;
        }
        static AppDef F(string name, string desc, params string[] ids)
        {
            var a = new AppDef { Name = name, Category = cat, Description = desc, Ids = ids };
            Apps.Add(a);
            return a;
        }

        static Catalog()
        {
            C("Browsers");
            A("Google Chrome", "Google.Chrome", "Google's web browser");
            A("Mozilla Firefox", "Mozilla.Firefox", "Open-source, privacy focused");
            A("Brave", "Brave.Brave", "Chromium with built-in ad blocking");
            A("Microsoft Edge", "Microsoft.Edge", "Windows' default browser");
            A("Opera GX", "Opera.OperaGX", "Browser made for gamers");
            A("Opera", "Opera.Opera", "Browser with free VPN");
            A("Vivaldi", "Vivaldi.Vivaldi", "Highly customizable browser");
            A("Arc", "TheBrowserCompany.Arc", "Sidebar-first browser");
            A("Zen Browser", "Zen-Team.Zen-Browser", "Firefox-based, calm design");
            A("LibreWolf", "LibreWolf.LibreWolf", "Hardened Firefox fork");

            C("Languages & Runtimes");
            F("Python", "Pick any release of 3.8 to 3.15 (adds to PATH)",
                "Python.Python.3.14", "Python.Python.3.15", "Python.Python.3.13", "Python.Python.3.12",
                "Python.Python.3.11", "Python.Python.3.10", "Python.Python.3.9", "Python.Python.3.8")
                .CustomArgs = "PrependPath=1";
            F("Node.js", "Any release of Node 16 up to the current one",
                "OpenJS.NodeJS.LTS", "OpenJS.NodeJS", "OpenJS.NodeJS.24", "OpenJS.NodeJS.22",
                "OpenJS.NodeJS.20", "OpenJS.NodeJS.18", "OpenJS.NodeJS.16");
            F("Java JDK (Temurin)", "Eclipse Temurin JDK 8 to 27",
                "EclipseAdoptium.Temurin.25.JDK", "EclipseAdoptium.Temurin.27.JDK", "EclipseAdoptium.Temurin.26.JDK",
                "EclipseAdoptium.Temurin.21.JDK", "EclipseAdoptium.Temurin.17.JDK", "EclipseAdoptium.Temurin.11.JDK",
                "EclipseAdoptium.Temurin.8.JDK");
            F(".NET SDK", ".NET SDK 6 to 11",
                "Microsoft.DotNet.SDK.10", "Microsoft.DotNet.SDK.11", "Microsoft.DotNet.SDK.9",
                "Microsoft.DotNet.SDK.8", "Microsoft.DotNet.SDK.7", "Microsoft.DotNet.SDK.6");
            A("Go", "GoLang.Go", "The Go programming language");
            A("Rust (rustup)", "Rustlang.Rustup", "Rust toolchain installer");
            A("Bun", "Oven-sh.Bun", "Fast JS runtime and package manager");
            A("Deno", "DenoLand.Deno", "Secure TypeScript runtime");
            A("PHP 8.4", "PHP.PHP.8.4", "PHP interpreter");
            A("Ruby + DevKit", "RubyInstallerTeam.RubyWithDevKit.3.4", "Ruby 3.4 with build tools");
            A("NVM for Windows", "CoreyButler.NVMforWindows", "Switch between Node versions");
            A("uv", "astral-sh.uv", "Very fast Python package manager");
            A("Miniconda", "Anaconda.Miniconda3", "Minimal conda for Python and data science");
            A("pnpm", "pnpm.pnpm", "Fast, disk-efficient npm alternative");
            A("Yarn", "Yarn.Yarn", "JavaScript package manager");

            C("Editors & IDEs");
            A("Visual Studio Code", "Microsoft.VisualStudioCode", "The everyday code editor");
            A("Cursor", "Anysphere.Cursor", "AI-first code editor");
            A("Zed", "ZedIndustries.Zed", "Very fast, collaborative editor");
            A("Notepad++", "Notepad++.Notepad++", "Lightweight text editor");
            A("Sublime Text 4", "SublimeHQ.SublimeText.4", "Fast text editor");
            A("Neovim", "Neovim.Neovim", "Modern Vim");
            A("JetBrains Toolbox", "JetBrains.Toolbox", "Install IntelliJ, PyCharm, Rider...");
            A("Visual Studio 2022 Community", "Microsoft.VisualStudio.2022.Community", "Full IDE for C#, C++");
            A("Android Studio", "Google.AndroidStudio", "Android IDE and Android SDK");

            C("Developer Tools");
            A("Git", "Git.Git", "Version control (includes Git Bash)");
            A("GitHub Desktop", "GitHub.GitHubDesktop", "Git with a GUI");
            A("GitHub CLI", "GitHub.cli", "gh: GitHub from the terminal");
            A("Windows Terminal", "Microsoft.WindowsTerminal", "Modern tabbed terminal");
            A("PowerShell 7", "Microsoft.PowerShell", "Latest cross-platform PowerShell");
            A("Docker Desktop", "Docker.DockerDesktop", "Containers (needs WSL 2)");
            A("Postman", "Postman.Postman", "API testing");
            A("Insomnia", "Insomnia.Insomnia", "API client");
            A("DBeaver", "DBeaver.DBeaver.Community", "Universal database GUI");
            A("PostgreSQL 17", "PostgreSQL.PostgreSQL.17", "Database server");
            A("MongoDB Compass", "MongoDB.Compass.Full", "MongoDB GUI");
            A("CMake", "Kitware.CMake", "C/C++ build system");
            A("Ninja", "Ninja-build.Ninja", "Small fast build tool");
            A("VS 2022 Build Tools", "Microsoft.VisualStudio.2022.BuildTools", "MSVC compiler without the IDE");
            A("WinMerge", "WinMerge.WinMerge", "Compare files and folders");
            A("WinSCP", "WinSCP.WinSCP", "SFTP / FTP client");
            A("PuTTY", "PuTTY.PuTTY", "SSH and telnet client");
            A("Terraform", "Hashicorp.Terraform", "Infrastructure as code");
            A("kubectl", "Kubernetes.kubectl", "Kubernetes CLI");
            A("AWS CLI", "Amazon.AWSCLI", "Amazon Web Services CLI");
            A("ngrok", "Ngrok.Ngrok", "Expose localhost to the internet");

            C("SDKs & Redistributables");
            A("Visual C++ Redist (x64)", "Microsoft.VCRedist.2015+.x64", "Needed by most games and apps");
            A("Visual C++ Redist (x86)", "Microsoft.VCRedist.2015+.x86", "32-bit version, for older apps");
            A("DirectX Runtime", "Microsoft.DirectX", "Legacy DirectX files for games");
            A(".NET Desktop Runtime 8", "Microsoft.DotNet.DesktopRuntime.8", "Runs .NET 8 desktop apps");
            A(".NET Desktop Runtime 9", "Microsoft.DotNet.DesktopRuntime.9", "Runs .NET 9 desktop apps");
            A("Java Runtime (Oracle)", "Oracle.JavaRuntimeEnvironment", "Runs Java apps (e.g. Minecraft mods)");
            A("Windows SDK", "Microsoft.WindowsSDK.10.0.26100", "Windows 11 SDK headers and tools");
            A("Android Platform Tools", "Google.PlatformTools", "adb and fastboot");
            A("WebView2 Runtime", "Microsoft.EdgeWebView2Runtime", "Needed by many modern apps");

            C("AI");
            A("Claude", "Anthropic.Claude", "Claude desktop app");
            A("Ollama", "Ollama.Ollama", "Run LLMs locally");
            A("LM Studio", "ElementLabs.LMStudio", "Download and chat with local models");

            C("Communication");
            A("Discord", "Discord.Discord", "Voice and chat");
            A("Telegram", "Telegram.TelegramDesktop", "Messaging");
            A("WhatsApp", "9NKSQGP7F2NH", "From the Microsoft Store").Source = "msstore";
            A("Zoom", "Zoom.Zoom", "Video meetings");
            A("Slack", "SlackTechnologies.Slack", "Team chat");
            A("Microsoft Teams", "Microsoft.Teams", "Meetings and chat");
            A("Signal", "OpenWhisperSystems.Signal", "Private messaging");

            C("Media & Creative");
            A("VLC", "VideoLAN.VLC", "Plays every video format");
            A("PotPlayer", "Daum.PotPlayer", "Feature-rich video player");
            A("MPC-HC", "clsid2.mpc-hc", "Light classic media player");
            A("K-Lite Codec Pack", "CodecGuide.K-LiteCodecPack.Standard", "Codecs for all formats");
            A("OBS Studio", "OBSProject.OBSStudio", "Recording and streaming");
            A("Audacity", "Audacity.Audacity", "Audio editor");
            A("HandBrake", "HandBrake.HandBrake", "Video converter");
            A("FFmpeg", "Gyan.FFmpeg", "Command-line audio/video tool");
            A("yt-dlp", "yt-dlp.yt-dlp", "Download videos from the command line");
            A("GIMP", "GIMP.GIMP.3", "Image editor");
            A("Krita", "KDE.Krita", "Digital painting");
            A("Inkscape", "Inkscape.Inkscape", "Vector graphics");
            A("Blender", "BlenderFoundation.Blender", "3D modeling and animation");
            A("Figma", "Figma.Figma", "UI design");

            C("Utilities");
            A("7-Zip", "7zip.7zip", "Open zip, rar, 7z...");
            A("WinRAR", "RARLab.WinRAR", "Archive manager");
            A("PowerToys", "Microsoft.PowerToys", "Microsoft's power-user toolkit");
            A("Everything", "voidtools.Everything", "Instant file search");
            A("Flow Launcher", "Flow-Launcher.Flow-Launcher", "Quick launcher (like Spotlight)");
            A("Klakk", "Klakk.Klakk", "Keyboard sounds (3-day trial)");
            A("ShareX", "ShareX.ShareX", "Screenshots and screen recording");
            A("Lightshot", "Skillbrains.Lightshot", "Simple screenshots");
            A("Revo Uninstaller", "RevoUninstaller.RevoUninstaller", "Uninstall apps completely");
            A("WizTree", "AntibodySoftware.WizTree", "See what fills your disk");
            A("BleachBit", "BleachBit.BleachBit", "Clean junk files");
            A("qBittorrent", "qBittorrent.qBittorrent", "Torrent client, no ads");
            A("AnyDesk", "AnyDesk.AnyDesk", "Remote desktop");
            A("TeamViewer", "TeamViewer.TeamViewer", "Remote desktop");
            A("Bitwarden", "Bitwarden.Bitwarden", "Password manager");
            A("KeePassXC", "KeePassXCTeam.KeePassXC", "Offline password manager");
            A("Malwarebytes", "Malwarebytes.Malwarebytes", "Malware scanner");
            A("Rufus", "Rufus.Rufus", "Make bootable USB drives");
            A("Ventoy", "Ventoy.Ventoy", "Multi-ISO bootable USB");

            C("Hardware & Monitoring");
            A("CPU-Z", "CPUID.CPU-Z", "CPU, RAM and motherboard info");
            A("GPU-Z", "TechPowerUp.GPU-Z", "Graphics card info");
            A("HWiNFO", "REALiX.HWiNFO", "Sensors and temperatures");
            A("CrystalDiskInfo", "CrystalDewWorld.CrystalDiskInfo", "Disk health");
            A("CrystalDiskMark", "CrystalDewWorld.CrystalDiskMark", "Disk speed test");
            A("MSI Afterburner", "Guru3D.Afterburner", "GPU overclocking and FPS overlay");
            A("Display Driver Uninstaller", "Wagnardsoft.DisplayDriverUninstaller", "Clean GPU driver removal");
            A("Process Explorer", "Microsoft.Sysinternals.ProcessExplorer", "Task Manager on steroids");

            C("Gaming");
            A("Steam", "Valve.Steam", "PC games store");
            A("Epic Games Launcher", "EpicGames.EpicGamesLauncher", "Free weekly games");
            A("EA app", "ElectronicArts.EADesktop", "EA games");
            A("Ubisoft Connect", "Ubisoft.Connect", "Ubisoft games");
            A("Battle.net", "Blizzard.BattleNet", "Blizzard games");
            A("GOG Galaxy", "GOG.Galaxy", "DRM-free games");
            A("Playnite", "Playnite.Playnite", "One library for all launchers");
            A("Roblox", "Roblox.Roblox", "Roblox player");
            A("Roblox Studio", "Roblox.RobloxStudio", "Make Roblox games");

            C("Office & Notes");
            A("LibreOffice", "TheDocumentFoundation.LibreOffice", "Free office suite");
            A("Adobe Acrobat Reader", "Adobe.Acrobat.Reader.64-bit", "PDF reader");
            A("SumatraPDF", "SumatraPDF.SumatraPDF", "Tiny fast PDF reader");
            A("Obsidian", "Obsidian.Obsidian", "Markdown notes");
            A("Notion", "Notion.Notion", "Notes and docs");
            A("Google Drive", "Google.GoogleDrive", "Cloud storage sync");
            A("Dropbox", "Dropbox.Dropbox", "Cloud storage sync");
        }

        public static readonly Dictionary<string, string[]> Presets = new Dictionary<string, string[]>
        {
            ["Essentials"] = new[] { "Google Chrome", "7-Zip", "VLC", "Everything", "PowerToys", "SumatraPDF",
                                     "Visual C++ Redist (x64)", "WebView2 Runtime" },
            ["Developer"] = new[] { "Google Chrome", "Visual Studio Code", "Git", "GitHub CLI", "Python", "Node.js",
                                    "Windows Terminal", "PowerShell 7", "7-Zip", "Postman", "Visual C++ Redist (x64)" },
            ["Gamer"] = new[] { "Steam", "Epic Games Launcher", "Discord", "Visual C++ Redist (x64)",
                                "Visual C++ Redist (x86)", "DirectX Runtime", "MSI Afterburner", "HWiNFO", "7-Zip" },
        };
    }
}
