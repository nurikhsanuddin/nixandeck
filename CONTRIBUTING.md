# Contributing to NixanDeck (`nixandock`)

Thank you for your interest in contributing to **NixanDeck**! This guide covers how to set up your development environment, follow the repository's architecture and safety rules, and submit pull requests cleanly.

---

## Table of Contents

- [Prerequisites](#prerequisites)
- [Getting Started](#getting-started)
- [Project Structure](#project-structure)
- [Architecture & Engineering Guidelines](#architecture--engineering-guidelines)
- [Privacy & Windows Permissions](#privacy--windows-permissions)
- [Building a Shareable Release](#building-a-shareable-release)
- [Submitting Changes](#submitting-changes)
- [License](#license)

---

## Prerequisites

- **OS:** Windows 11 (x64, Build `10.0.19041.0` or newer)
- **SDK:** [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- **Developer Mode:** Enabled under **Windows Settings → System → For developers** (required to register the local MSIX dev package so `UserNotificationListener` receives Windows toast notifications)
- **Optional:** GitHub CLI (`gh`) for managing releases

---

## Getting Started

1. **Fork and clone the repository:**
   ```powershell
   git clone https://github.com/<your-username>/nixandeck.git
   cd nixandeck
   ```

2. **Build in Debug configuration:**
   ```powershell
   dotnet build src/WinMacShell/WinMacShell.csproj --configuration Debug
   ```
   Changes should compile with **`0 Warning(s), 0 Error(s)`**.

3. **Register the local dev package:**
   ```powershell
   pwsh -NoProfile -ExecutionPolicy Bypass -File .\Scripts\Register-DevPackage.ps1
   ```
   > This stops any running `WinMacShell` instance, copies `Package.appxmanifest` into the Debug output folder, and registers the dev package via `Add-AppxPackage -Register`.

4. **Launch and test:**
   Run **NixanDeck (nixandock)** from the Start Menu or directly from:
   ```powershell
   .\src\WinMacShell\bin\Debug\net10.0-windows10.0.19041.0\WinMacShell.exe
   ```

5. **Safety reminder while testing:**
   - Press **`Ctrl + Alt + Shift + R`** at any time to toggle the native Windows taskbar.
   - Right-click an empty area of the Top Bar → **Restore Default Windows & Exit** to cleanly restore the taskbar and work area.

---

## Project Structure

```text
src/
  WinMacShell/                # Main WPF shell (net10.0-windows10.0.19041.0)
    Core/
      Interop/                # Win32 P/Invoke, DWM helpers, multi-monitor & window tracking
      Safety/                 # TaskbarGuard (AppBar work-area reservation & failsafe hotkey)
      Services/               # Media (SMTC), Notifications, System Status, GPU PDH monitor, Shell
    Models/                   # AppConfig, DockItem, NotificationItem
    Persistence/              # ConfigManager (%AppData%\WinMacShell\config.json)
    Theme/                    # DesignTokens.xaml & Controls.xaml
    Views/                    # NotchWindow (Top Bar + Dynamic Island), DockWindow, SettingsWindow
  NixanDeck.Watchdog/         # Companion watchdog process that restores the taskbar on forced exit
Scripts/
  Register-DevPackage.ps1     # Registers Debug build in Developer Mode
  Build-ShareableRelease.ps1  # Publishes self-contained win-x64 release, signs MSIX, zips dist/
```

---

## Architecture & Engineering Guidelines

NixanDeck is designed to stay lightweight, leak-free, and safe as a Windows shell overlay. Please keep the following invariants in mind when contributing:

### 1. Event-Driven Design & Allowed Timers
Avoid adding new polling loops. Stick to the existing lightweight timers:
- The `2s` background tick in `NotchWindow` for clock/date text and lightweight telemetry (`GetSystemTimes`, `GlobalMemoryStatusEx`, and native PDH GPU 3D utilization).
- Short one-shot UI interaction timers (hover debounce, mouse-leave collapse delay, toast auto-collapse, and dock edge-dwell reveal).

### 2. Zero Handle & Memory Leaks
- **`HICON` (`IconHelper.cs`):** Always call `NativeMethods.DestroyIcon(hIcon)` in a `finally` block right after `Imaging.CreateBitmapSourceFromHIcon(...)`, and call `.Freeze()` on the resulting `BitmapSource`.
- **Streams & Bitmaps:** Wrap `IRandomAccessStreamReference.OpenReadAsync()`, `.AsStreamForRead()`, `FileStream`, and `MemoryStream` in `using` blocks, decode with `BitmapCacheOption.OnLoad` and bounded `DecodePixelWidth`, and call `.Freeze()`.
- **`Process` Instances:** Always dispose `Process` objects from `Process.GetProcessById`, `Process.GetProcesses`, or `Process.Start` via `using`/`finally`.
- **Win32 Hooks (`WindowTracker.cs`):** Store callback delegates in readonly instance fields (and pin if needed) so the GC never collects them, and unhook all hooks in `Dispose()`.
- **Multi-Monitor Secondary Windows:** Any secondary `NotchWindow` created for additional displays must unsubscribe all service/tracker events and call `TaskbarGuard.UnregisterSecondaryAppBar(...)` in `Closed`.

### 3. WPF vs. WinForms Ambiguity (`CS0104`)
`WinMacShell.csproj` enables both `<UseWPF>true</UseWPF>` and `<UseWindowsForms>true</UseWindowsForms>`, so `System.Windows.Forms` and `System.Drawing` are excluded from implicit usings. Reference them explicitly (e.g. `System.Windows.Forms.SystemInformation`).

### 4. WinRT Projections on .NET 10
Target framework `net10.0-windows10.0.19041.0` natively includes WinRT projections. Do **not** add the deprecated `Microsoft.Windows.SDK.Contracts` package.

### 5. Per-Monitor DPI (`PerMonitorV2`)
- Never rely on `SystemParameters.PrimaryScreenWidth` / `PrimaryScreenHeight` for placement or hit-testing on multi-monitor setups.
- Use `DwmHelper` monitor helpers (`GetAllMonitors`, `GetPrimaryMonitor`, `GetMonitorFromPoint`, `PositionWindowOnMonitorPixels`) and handle mixed-DPI moves with the two-step reposition pattern so WPF does not inflate window widths across monitors.
- Keep `TopBarBorder` flat and opaque (macOS style) and keep translucent Liquid Glass styling on popups, dropdowns, Dock, and Settings.

### 6. UI Craft Principles
- Keep UI calm, legible, and free of decorative bloat (no gratuitous neon glows, nested borders, or redundant badges).
- Use `Typography.NumeralAlignment="Tabular"` for live numeric readouts (CPU/RAM/GPU, clock, volume, battery) to prevent jitter.
- Use the shared `SlimGlassScrollViewerStyle`, `SettingsToggleSwitchStyle`, and `NotificationRowTemplate` resources where appropriate.

---

## Privacy & Windows Permissions

When running NixanDeck on **Windows 11 24H2 or newer**, Windows may display a **"Precise Location"** permission prompt.

- **Why:** NixanDeck reads Wi-Fi signal quality and the connected SSID using native `wlanapi.dll` (`WlanQueryInterface`) and `WlanConnectionProfileDetails.GetConnectedSsid()` solely to render accurate 3-bar Wi-Fi signal icons and tooltips. Microsoft classifies Wi-Fi network identifiers as location-sensitive in Windows 11 24H2+.
- **What NixanDeck does NOT do:** It declares no `location` capability in `Package.appxmanifest`, never reads GPS coordinates, and never collects or transmits any user data.

If you modify networking code in `SystemStatusService.cs`, avoid introducing any new location-sensitive APIs unless strictly necessary and documented.

---

## Building a Shareable Release

To produce the self-contained `win-x64` release package (`publish/dist/NixanDeck.msix`, `NixanDeck.cer`, `Install.bat`, and `publish/NixanDeck-Windows11-x64.zip`):

```powershell
pwsh -NoProfile -ExecutionPolicy Bypass -File .\Scripts\Build-ShareableRelease.ps1
```

Do **not** commit anything under `publish/`, `*.msix`, `*.cer`, `*.pfx`, or `*.zip` (these are ignored in `.gitignore`).

---

## Submitting Changes

1. Create a descriptive branch from `main`:
   ```powershell
   git checkout -b feat/your-feature-name
   ```
   Use prefixes like `feat:`, `fix:`, `docs:`, `refactor:`, or `perf:` for commit messages.
2. Verify your build produces **`0 Warning(s), 0 Error(s)`** and test manually (including dual/multi-monitor DPI setups if your change touches layout, positioning, or `TaskbarGuard`).
3. Include screenshots or a short recording in your PR description for UI changes.
4. Keep pull requests focused on a single logical change.

---

## License

By contributing to NixanDeck, you agree that your contributions will be licensed under the [MIT License](LICENSE).
