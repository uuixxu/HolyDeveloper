<p align="center">
  <img src="docs/logo.png" width="96" alt="Holy Developer logo">
</p>

<h1 align="center">Holy Developer</h1>

<p align="center">
  Set up a fresh Windows PC in one go: apps at the exact versions you want, sensible Windows tweaks, and a ready-to-code dev environment.
</p>

<p align="center">
  <a href="../../releases/latest"><img src="https://img.shields.io/badge/download-latest-ff8db6?style=flat-square" alt="Download"></a>
  <img src="https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-4a4a4a?style=flat-square" alt="Windows 10 and 11">
  <img src="https://img.shields.io/badge/.NET%20Framework-4.8-512bd4?style=flat-square" alt=".NET Framework 4.8">
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-3c9e6c?style=flat-square" alt="MIT license"></a>
</p>

<p align="center">
  <img src="docs/screenshots/apps.png" alt="Holy Developer: picking apps" width="900">
</p>

## Why

Reinstalling Windows is quick. Getting your machine back to where it was is not: a dozen installers, the right Python and Node versions, the same Explorer settings you always change, Git and SSH, editor extensions.

Holy Developer turns that into a checklist. Tick what you need, press **Start**, and walk away. Save your picks as a profile and the next reinstall is one click.

## Features

**Apps**
- 130 curated apps in 12 categories: browsers, languages and runtimes, editors, developer tools, SDKs, AI tools, communication, media, utilities, hardware monitoring, gaming and office.
- Pick any published version, not just the latest. Python, Node.js, Java, .NET and other language families list every release across all their major versions.
- Everything installs silently, one after another, through [winget](https://github.com/microsoft/winget-cli). Each download is verified by winget's hash check.
- Live progress for each download (size, speed, time left), a running log, and a summary at the end.
- Shows which apps are already installed and their versions.
- Quick picks for common setups: *Essentials*, *Developer* and *Gamer*.

**Reliable stop and cleanup**
- **Stop** and **Skip** work at any moment. They end the installer and everything it started, then delete the half-finished downloads.
- If an installer opens a window that needs an answer, the app brings it to the front and tells you, so a hidden prompt never stalls the queue.
- Leftover installers and temp files from earlier runs are cleaned up at start and after every run.

**Windows tweaks**
- 19 tweaks: dark mode, file extensions, classic right-click menu, no Bing results in Start, no ads or suggestions, less telemetry, long paths, Developer Mode, WSL, Windows Sandbox and more.
- Creates a System Restore point first, so every tweak can be undone.

**Dev setup**
- Git identity and good defaults (`main` branch, long paths, credential manager).
- An `ed25519` SSH key, with the public key copied to the clipboard for GitHub. Existing keys are never replaced.
- VS Code extensions, global npm packages and pip packages, installed after the apps they depend on.

**Uninstall**
- Removes desktop programs the quiet way first (Windows Installer, the app's own silent switches, winget), confirms the app is really gone, and can delete the folder it leaves behind.
- Removes preinstalled Windows apps, with a one-click selection of the usual bloatware. Components Windows needs are never offered.

**Profiles**
- Save everything you picked (apps and versions, tweaks, dev settings) to a JSON file and load it on the next machine.

<p align="center">
  <img src="docs/screenshots/tweaks.png" alt="Windows tweaks" width="440">
  <img src="docs/screenshots/dev.png" alt="Dev setup" width="440">
</p>
<p align="center">
  <img src="docs/screenshots/uninstall.png" alt="Uninstall" width="440">
  <img src="docs/screenshots/progress.png" alt="Progress and log" width="440">
</p>

## Download

1. Download `HolyDeveloper-vX.Y.Z.zip` from the [latest release](../../releases/latest).
2. Extract it anywhere and run `HolyDeveloper.exe`. Nothing is installed; the exe is the whole program.
3. Allow the administrator prompt. With admin rights installers run without asking you anything.

> [!NOTE]
> The exe isn't code-signed, so Windows SmartScreen may warn the first time. Choose **More info**, then **Run anyway**. You can also build it yourself from this source (see below).

**Requirements:** Windows 10 (1809 or later) or Windows 11. winget (App Installer) ships with current Windows; if it's missing, Holy Developer installs it from Microsoft for you.

## Using profiles

Press the save icon in the header to write your picks to `HolyDeveloper.profile.json`. A profile is loaded in any of these ways:

- put it next to `HolyDeveloper.exe`, and it loads at startup;
- drag the file onto the window;
- use the open icon in the header;
- pass its path on the command line: `HolyDeveloper.exe D:\my-setup.json`.

A profile is plain JSON, so it is easy to keep in a dotfiles repo:

```json
{
  "FormatVersion": 1,
  "Apps": [
    { "Name": "Python", "Id": "Python.Python.3.12", "Version": "3.12.8" },
    { "Name": "Node.js", "Id": "OpenJS.NodeJS.LTS", "Version": null },
    { "Name": "Visual Studio Code", "Id": "Microsoft.VisualStudioCode", "Version": null }
  ],
  "Tweaks": [ "dark", "ext", "longpaths" ],
  "RestorePoint": true,
  "GitEnabled": true,
  "GitName": "Ada Lovelace",
  "GitEmail": "ada@example.com",
  "GitDefaults": true
}
```

A `null` version means "latest". Fields that are left out keep their defaults.

## Building from source

You need the [.NET SDK](https://dotnet.microsoft.com/download) (6 or later) on Windows. The project targets .NET Framework 4.8, which every supported Windows already has, so the result is a single exe with no runtime to install.

```powershell
git clone https://github.com/uuixxu/HolyDeveloper.git
cd HolyDeveloper
.\build.ps1
```

`build.ps1` builds a Release exe and packages it as `dist\HolyDeveloper-v<version>.zip`. For a quick build without the zip:

```powershell
dotnet build src -c Release
```

The exe is written to `src\bin\Release\net48\HolyDeveloper.exe`. Its manifest asks for administrator rights; to run a debug build without elevation, set `__COMPAT_LAYER=RunAsInvoker` in the environment first.

## Project layout

```
src/
├─ Core/                  everything that touches the system, no UI code
│  ├─ Catalog.cs          the app list, categories and quick picks
│  ├─ Winget.cs           version lookup, install, uninstall, download progress
│  ├─ ProcessRunner.cs    runs child processes, streams output, kills whole process trees
│  ├─ Cleanup.cs          removes leftover installers and temp files
│  ├─ Uninstaller.cs      desktop programs (registry) and Windows (Appx) apps
│  ├─ Tweaks.cs           Windows tweaks and the restore point
│  ├─ DevSetup.cs         Git, SSH, VS Code extensions, npm and pip
│  ├─ Profile.cs          profile file format
│  ├─ WindowWatch.cs      spots installer windows that need the user
│  ├─ Jobs.cs             the job contract the queue runs
│  └─ Env.cs              paths, PATH refresh, logging
├─ UI/                    view models, theme, icon loading, window glass
├─ Assets/                app logo and bundled app icons
├─ MainWindow.xaml        the window
└─ MainWindow.*.cs        page logic: apps, queue, uninstall
```

## Adding an app

Apps live in [`src/Core/Catalog.cs`](src/Core/Catalog.cs). Find the package ID with `winget search <name>` and add a line under the right category:

```csharp
A("Bruno", "Bruno.Bruno", "Offline API client");
```

For a language with one winget ID per major version, use `F(...)` with every ID, newest first, so the version list covers all of them. To show a logo, add a 72×72 PNG to `src/Assets/Icons/` named after the app in lowercase with dashes (`Bruno` becomes `bruno.png`). Without one, the app gets a coloured letter tile.

## Privacy

Holy Developer has no telemetry and no accounts. It only talks to the network through winget (and Microsoft's App Installer download if winget is missing). The log of each run stays on your PC in `%TEMP%\HolyDeveloper`.

## Contributing

Issues and pull requests are welcome, especially new catalog entries and fixes for installers that misbehave. When reporting an install problem, please attach the log of that run: on the **Progress** page, use the *Open the full log file* button above the log.

## License

[MIT](LICENSE).

App names and logos belong to their respective owners and are shown only to identify each app. Most bundled logos come from the [dashboard-icons](https://github.com/homarr-labs/dashboard-icons) collection.
