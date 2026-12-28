# Ryzen CCD Priority Utility

A lightweight, modern **Windows 11** desktop utility built with **C# (.NET 8)** and **WinUI 3** that dynamically detects AMD Ryzen multi-CCD topology and lets you assign running processes to **CCD0**, **CCD1**, or **Both CCDs (Default)** — with persistent auto-apply rules, live affinity verification, system tray background watcher, Inno Setup installer, and built-in GitHub Releases update notifications.

## Screenshots

> _Screenshots placeholder — add captures of **Running Processes** (with live Verification Drawer), **Saved Rules**, **CPU Topology** (CCD0 vs CCD1 grid), and **Settings** after running on a dual-CCD Ryzen system._

## Features

- **Dynamic CCD Topology Detection (No Hardcoding)**
  - Uses Win32 `GetLogicalProcessorInformationEx` (`RelationCache`, `RelationProcessorCore`, `RelationGroup`) to map each L3 cache slice to its exact logical processor bitmask (`nuint`).
  - Automatically identifies **3D V-Cache** CCDs when asymmetric L3 cache sizes are detected (e.g., 96 MB vs 32 MB on dual-CCD X3D chips), otherwise labels clearly as `CCD0 (Threads X–Y)` and `CCD1 (Threads A–B)`.
  - Handles systems with **>64 logical processors** across Processor Groups gracefully.
- **Safe Process Affinity Control & Live Verification**
  - Uses `OpenProcess(PROCESS_SET_INFORMATION | PROCESS_QUERY_LIMITED_INFORMATION)` and `SetProcessAffinityMask`.
  - Immediately re-reads the active mask via `GetProcessAffinityMask` to verify success (`Verified: CCD0`, `Verified: CCD1`, `Default (All)`, `Custom`).
  - Live **Core Activity Bar / Verification Drawer** displays per-core CPU utilization (`NtQuerySystemInformation`) and per-thread ideal processor placement (`GetThreadIdealProcessorEx`).
  - Graceful **Protected** shield/lock badges for elevated or anti-cheat processes.
  - Explicit safety blocklist prevents modifying critical Windows processes.
- **Saved Rules & Background Auto-Apply Watcher**
  - Persists rules locally at `%AppData%\RyzenCCDPriorityUtility\rules.json` (match by executable name or optional full path).
  - Background watcher uses WMI `Win32_ProcessStartTrace` when elevated and automatically falls back to lightweight **2-second polling** without admin rights.
  - System tray integration (`H.NotifyIcon.WinUI`) with **Minimize to Tray on Close** and **Start on Windows Startup** (`--minimized`).
- **GitHub Releases Update Checker & Toast Notifications**
  - Checks `https://api.github.com/repos/<OWNER>/<REPO>/releases/latest` on startup and optionally every 24 hours.
  - Fires a native Windows 10/11 toast notification when a newer version is available — clicking opens the release download page in your default browser.
  - Manual **Check for Updates** button in **Settings** shows current version, last checked timestamp, and status badge (`Up to date` / `Update available` / `Offline`).
- **Windows 11 Design Language**
  - `MicaBackdrop` (fallback to Acrylic/solid respecting system Light/Dark theme).
  - Compact left `NavigationView` rail: **Processes**, **Saved Rules**, **CPU Topology**, **Settings**.

## Supported CPUs

Works dynamically with any dual-CCD / multi-CCD AMD Ryzen processor where each CCD has a separate unified L3 cache slice, including:
- **AMD Ryzen 9 9950X3D, 9900X3D, 9950X, 9900X** (Zen 5)
- **AMD Ryzen 9 7950X3D, 7900X3D, 7950X, 7900X** (Zen 4)
- **AMD Ryzen 9 5950X, 5900X, 3950X, 3900X** (Zen 3 / Zen 2)
- Multi-CCD Threadripper / EPYC systems (including >64 logical processors)

> On single-CCD Ryzen CPUs (e.g., 7800X3D, 9800X3D) or non-CCD CPUs, the utility cleanly displays `CCD0` and disables `CCD1` controls without errors.

## Safety Notes

- **Critical Windows processes are strictly blocked:** `System`, `csrss.exe`, `wininit.exe`, `lsass.exe`, `services.exe`, `dwm.exe`, `smss.exe`, `winlogon.exe`, `fontdrvhost.exe`, and `Registry` can never have their affinity changed.
- **Anti-cheat & protected games:** Kernel-level anti-cheat tools block `OpenProcess` with `PROCESS_SET_INFORMATION`. These processes display a **Protected** lock badge with toggles disabled and will never crash the utility.
- **Least privilege by default:** The app launches as a standard user (`asInvoker`). Click **Restart as Admin** only if you need to control elevated applications or enable WMI event tracing.

## Installation

### Option 1: Windows Installer (Recommended)
1. Download `RyzenCCDPriorityUtility-Setup-vX.Y.Z.exe` from the [Releases](https://github.com/vhj1995/ryzen-ccd-priority-utility/releases) page.
2. Run the setup wizard. If a required prerequisite (such as Microsoft Visual C++ 2015–2022 Redistributable x64) is missing, the wizard offers to download and install it automatically.
3. Choose optional **Start Menu**, **Desktop**, and **Start automatically on Windows startup** options.
4. **Updating:** Running a newer Setup installer automatically detects the existing installation, closes any running tray instance, updates in place (reusing the previous install folder and shortcuts), and preserves all saved `%AppData%` rules and settings.
5. To uninstall later, use **Windows Settings → Apps → Installed apps** (you will be asked whether to keep or remove your saved `%AppData%` rules and logs).

### Option 2: Portable ZIP
1. Download `RyzenCCDPriorityUtility-Portable-vX.Y.Z-win-x64.zip`.
2. Extract to any folder and run `RyzenCcdPriority.exe`.

## Usage

1. **Processes:** Search or sort running apps, toggle **Hide system background**, and click **All**, **CCD0**, or **CCD1** on any unlocked row. Select a row to inspect live affinity readback and per-core thread activity.
2. **Pin a Rule:** Click the pin icon on any process row (or add manually in **Saved Rules**) to automatically reapply its CCD assignment every time it launches.
3. **CPU Topology:** Inspect detected L3 cache sizes, 3D V-Cache badges, bitmasks, and live per-thread utilization across CCD0 and CCD1.
4. **Settings:** Configure minimize-to-tray, Windows startup (`--minimized`), theme, elevation, and updates.

## Building from Source

### Prerequisites
- Windows 11 (x64)
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (or newer with .NET 8 targeting packs)
- Optional: [Inno Setup 6](https://jrsoftware.org/isinfo.php) to compile `installer/setup.iss`

### Commands

```powershell
# Run unit tests
dotnet test tests/RyzenCcdPriority.Core.Tests/RyzenCcdPriority.Core.Tests.csproj -c Release

# Build WinUI 3 app
dotnet build src/RyzenCcdPriority.App/RyzenCcdPriority.App.csproj -c Release -r win-x64

# Publish self-contained x64 binary
dotnet publish src/RyzenCcdPriority.App/RyzenCcdPriority.App.csproj -c Release -r win-x64 --self-contained true -p:WindowsAppSDKSelfContained=true -o publish/win-x64

# Compile Inno Setup installer (requires Inno Setup 6)
"C:\Program Files (x86)\Inno Setup 6\ISCC.exe" /DMyAppVersion=1.0.0 /DPublishDir=..\publish\win-x64 installer\setup.iss
```

### Regenerating Icons
```powershell
powershell -ExecutionPolicy Bypass -File scripts/generate-icons.ps1
```

## Automated Releases (CI/CD)

The GitHub Actions workflow at [.github/workflows/release.yml](.github/workflows/release.yml) automatically builds, tests, publishes the self-contained binary, creates the portable `.zip` and Inno Setup `.exe` installer, tags the commit, and publishes a GitHub Release whenever:
- `VERSION` or `<Version>` in `RyzenCcdPriority.App.csproj` is updated on `main`, **or**
- A version tag matching `v*.*.*` is pushed.

## License

MIT
