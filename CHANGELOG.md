# Changelog

All notable changes to this project are listed here. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and versions follow [Semantic Versioning](https://semver.org/).

## [2.1.0] - 2026-12-23

### Added
- Real logos for catalog apps, Windows apps and installed programs. Apps without a logo keep their letter tile.
- New app icon and header logo.

### Changed
- The project is now called **Holy Developer** (previously HolyBone Setup). Profiles saved under the old name, `HolyBone.profile.json`, still load automatically.

### Fixed
- Program names in the Uninstall and Progress lists were drawn in black on the dark background.

## [2.0.0]

### Added
- Uninstall page for desktop programs and preinstalled Windows apps, with leftover folder removal and a bloatware quick selection.
- Detection of installer windows that wait for an answer.
- Download progress with size, speed and time left.
- Retry for failed or stopped items, and adding items to a queue that is already running.

### Changed
- New glass interface with a baby pink accent (acrylic on Windows 11, solid on Windows 10).
- Apps install for all users when the installer supports it, which avoids per-user installers hanging under an elevated session.

### Fixed
- **Stop** could leave an installer running in the background, keep the item on "Downloading" and block every later install. Stop and Skip now end the whole installer process tree and delete partial downloads.
- Leftover downloads in `%TEMP%\WinGet` are removed after each run and at startup.

## [1.0.0]

### Added
- First release: app catalog with exact version selection, Windows tweaks with a restore point, dev environment setup (Git, SSH key, VS Code extensions, npm and pip) and profiles.
