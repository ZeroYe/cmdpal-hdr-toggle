# HDR Toggle for PowerToys Command Palette

**English** | [简体中文](README.zh-CN.md)

[![Build MSIX](https://github.com/ZeroYe/cmdpal-hdr-toggle/actions/workflows/build.yml/badge.svg)](https://github.com/ZeroYe/cmdpal-hdr-toggle/actions/workflows/build.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)

A **PowerToys Command Palette** extension to inspect and toggle Windows HDR per monitor. It automatically detects which monitor currently hosts Command Palette, supports one-click and batch HDR switching, and natively uses the **Windows 11 24H2+** independent HDR Win32 API (cleanly distinguishing HDR from ACM / WCG Auto Color Management) with automatic fallback for older Windows 10/11 builds.

## Features

- **Active-Screen Auto-Follow (Default)**
  - Locates the monitor currently hosting PowerToys Command Palette (`MonitorFromWindow` + `GetMonitorInfoW`) and listens for cross-monitor activation and dragging via `SetWinEventHook`.
  - Wherever you invoke Command Palette, pressing Enter toggles HDR on **that exact monitor**.
  - If the active monitor does not support HDR, it notifies you directly instead of toggling another display by mistake.
- **Top-Level Quick Commands (Bilingual Search Friendly)**
  - **Toggle HDR (`切换屏幕 HDR`)**: One-click toggle for the active/target display with live icon and subtitle feedback.
  - **Manage HDR Displays (`管理屏幕 HDR`)**: Opens the per-monitor HDR management list.
  - **Enable HDR (`开启屏幕 HDR`)** / **Disable HDR (`关闭屏幕 HDR`)**: Explicit on/off top-level commands (optional; can be hidden in extension settings).
- **Per-Monitor Management Page**
  - Displays each active monitor's friendly name, GDI device ID (`DISPLAY1` / `DISPLAY2`), primary/secondary role, resolution, refresh rate, color bit depth, and active color mode (`HDR` / `ACM / WCG` / `SDR`).
  - Live status tags: `HDR 已开启` (On), `HDR 已关闭` (Off), `ACM`, `不支持 HDR` (Unsupported), `当前屏幕` (Active Screen), `主屏` (Primary), `默认目标` (Default Target).
  - Supports single-monitor toggling, context-menu explicit On/Off, setting a monitor as the default target, Enable All / Disable All, and `Ctrl+R` refresh.
- **Automatic System Sync**
  - Lightweight zero-polling `WM_DISPLAYCHANGE` listener automatically refreshes extension state whenever HDR is changed externally (e.g., via `Win + Alt + B` or Windows Display Settings).
- **Extension Settings**
  - Configure default quick-toggle target (`Active Screen`, `Primary Display`, `All HDR Displays`, or any specific connected HDR monitor).
  - Toggle toast notifications, auto-dismiss after quick toggle, and visibility of dedicated Enable/Disable top-level commands.

## Technical Highlights

- Built as an out-of-process COM extension using the official `Microsoft.CommandPalette.Extensions` SDK (`net10.0-windows10.0.26100.0`) with `Frozen = false` for live top-level state updates.
- Pure native Win32 CCD / DisplayConfig P/Invoke with zero external runtime dependencies and minimal manifest capability (`runFullTrust` only, no network access required):
  - **Windows 11 24H2+**: Uses `DISPLAYCONFIG_DEVICE_INFO_GET_ADVANCED_COLOR_INFO_2` and `DISPLAYCONFIG_DEVICE_INFO_SET_HDR_STATE`.
  - **Older Windows 10/11**: Falls back to `DISPLAYCONFIG_DEVICE_INFO_GET_ADVANCED_COLOR_INFO` and `DISPLAYCONFIG_DEVICE_INFO_SET_ADVANCED_COLOR_STATE`.

## Project Structure

```text
├── HdrToggleExtension.sln
├── Directory.Build.props
├── Directory.Packages.props
├── nuget.config
├── .github/workflows/build.yml      # GitHub Actions CI (x64 & ARM64 MSIX)
├── scripts/
│   ├── deploy-dev.ps1               # Build and register locally in Developer Mode
│   └── build-msix.ps1               # Build and self-sign distributable .msix packages
└── HdrToggleExtension/
    ├── Package.appxmanifest
    ├── Program.cs
    ├── HdrToggleExtension.cs
    ├── HdrToggleExtensionCommandsProvider.cs
    ├── Assets/                      # Custom high-contrast HDR icons and MSIX assets
    ├── Commands/
    │   └── HdrCommands.cs           # Single-monitor, target, batch, and refresh commands
    ├── Helpers/
    │   ├── DisplayHdrService.cs            # DisplayConfig Win32 HDR query & control
    │   ├── CommandPaletteScreenDetector.cs # Active Command Palette monitor detection
    │   ├── DisplayChangeWatcher.cs         # WM_DISPLAYCHANGE & window tracking
    │   └── SettingsManager.cs              # Persistent extension settings
    └── Pages/
        └── HdrMonitorsPage.cs       # Multi-monitor live HDR management list
```

## Requirements

- Windows 11 (24H2+ recommended) or Windows 10 19041+
- [PowerToys Command Palette](https://learn.microsoft.com/windows/powertoys/command-palette/overview)
- **.NET 10 SDK** only for local builds (MSIX tooling is restored automatically via NuGet `Microsoft.Windows.SDK.BuildTools` — Visual Studio is not required)
- Windows Developer Mode enabled for local sideload registration (or trust the self-signed `.cer` certificate when installing a locally signed `.msix`)

## Getting Started

### 1. Build & Deploy Locally (Developer Mode)

```powershell
.\scripts\deploy-dev.ps1
```

After registration, open Command Palette (default `Win + Alt + Space`), run `Reload`, and select **Reload Command Palette extensions**.

### 2. Build Distributable `.msix` Packages

```powershell
# Build and self-sign x64 .msix (outputs to AppPackages\x64\)
.\scripts\build-msix.ps1

# Build ARM64 .msix
.\scripts\build-msix.ps1 -Platform ARM64

# Build unsigned .msix (for Microsoft Store submission)
.\scripts\build-msix.ps1 -SkipSign
```

To install a self-signed `.msix` on another PC, import the generated `ZeroYe-HdrToggle.cer` into **Local Machine → Trusted Root Certification Authorities** (or **Trusted People**), then double-click the `.msix` package.

### 3. Uninstall Local Package

```powershell
Get-AppxPackage ZeroYe.HdrToggleForCommandPalette | Remove-AppxPackage
```

## License

Licensed under the [MIT License](LICENSE).
