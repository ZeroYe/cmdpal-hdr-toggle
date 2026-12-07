# 屏幕 HDR 开关 (HDR Toggle for Command Palette)

[English](README.md) | **简体中文**

[![Build MSIX](https://github.com/ZeroYe/cmdpal-hdr-toggle/actions/workflows/build.yml/badge.svg)](https://github.com/ZeroYe/cmdpal-hdr-toggle/actions/workflows/build.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)

一款面向 **PowerToys Command Palette（命令面板）** 的 Windows 屏幕 HDR 控制扩展。支持自动跟随命令面板所在屏幕、多屏实时检测与单独切换、一键批量开关，完整适配 **Windows 11 24H2+** 独立 HDR Win32 API（精准区分 HDR 与 ACM / WCG 自动色彩管理），同时兼容旧版 Windows 10/11。

## 功能特性

- **自动跟随 Command Palette 所在屏幕（默认）**
  - 通过 `MonitorFromWindow` + `GetMonitorInfoW` 实时识别 PowerToys Command Palette 窗口所在的物理显示器，并借助 `SetWinEventHook` 监听跨屏呼出与拖动；在哪块屏幕呼出命令面板，就一键开关哪块屏幕的 HDR。
  - 若当前所在屏幕不支持 HDR，会直接提示而不误操作其他显示器。
- **主页顶层快捷命令（中英双语关键词搜索）**
  - **切换屏幕 HDR (Toggle HDR)**：一键切换当前目标显示器的 HDR，图标与副标题实时反映状态（支持搜索 `hdr` / `toggle` / `切换`）。
  - **管理屏幕 HDR (HDR Displays)**：进入多屏管理列表，查看所有活动显示器的 HDR 与色彩模式状态。
  - **开启屏幕 HDR (Enable HDR)** / **关闭屏幕 HDR (Disable HDR)**：明确开启或关闭目标显示器的 HDR（可在设置中隐藏以精简主页）。
- **多屏实时管理列表**
  - 展示每块活动显示器的友好名称、GDI 编号（`DISPLAY1` / `DISPLAY2`）、主副屏标识、分辨率、刷新率、色深与当前色彩模式（`HDR` / `ACM / WCG` / `SDR`）。
  - 实时状态标签：`HDR 已开启` / `HDR 已关闭` / `ACM` / `不支持 HDR` / `当前屏幕` / `主屏` / `默认目标`。
  - 支持单屏切换、右键明确开/关、一键设为默认目标、全部开启/全部关闭与快捷键 `Ctrl+R` 刷新。
- **系统显示变更自动同步**
  - 后台零轮询监听 `WM_DISPLAYCHANGE`，即使通过 `Win + Alt + B` 或 Windows 系统设置切换 HDR，扩展状态也会自动刷新。
- **扩展设置页**
  - 自定义默认一键控制目标（Command Palette 所在屏幕 / 主显示器 / 所有支持 HDR 的显示器 / 任意指定显示器）。
  - 自定义切换后是否显示 Toast 通知、主页一键操作后是否自动收起面板、主页是否展示独立开/关命令。

## 技术实现

- 基于官方 `Microsoft.CommandPalette.Extensions`（`net10.0-windows10.0.26100.0`）实现进程外 COM 扩展（`Frozen = false` 动态顶层命令）。
- 底层通过原生 Win32 CCD / DisplayConfig API 控制 HDR，无需外部依赖或网络权限（清单仅声明 `runFullTrust`）：
  - **Windows 11 24H2+**：优先调用 `DISPLAYCONFIG_DEVICE_INFO_GET_ADVANCED_COLOR_INFO_2` 与 `DISPLAYCONFIG_DEVICE_INFO_SET_HDR_STATE`。
  - **旧版 Windows 10/11**：自动回退至 `DISPLAYCONFIG_DEVICE_INFO_GET_ADVANCED_COLOR_INFO` 与 `DISPLAYCONFIG_DEVICE_INFO_SET_ADVANCED_COLOR_STATE`。

## 目录结构

```text
├── HdrToggleExtension.sln
├── Directory.Build.props
├── Directory.Packages.props
├── nuget.config
├── .github/workflows/build.yml      # GitHub Actions (x64 & ARM64 MSIX CI)
├── scripts/
│   ├── deploy-dev.ps1               # 一键编译并本地开发注册到 Command Palette
│   └── build-msix.ps1               # 一键构建并自签名可分发 .msix 安装包
└── HdrToggleExtension/
    ├── Package.appxmanifest
    ├── Program.cs
    ├── HdrToggleExtension.cs
    ├── HdrToggleExtensionCommandsProvider.cs
    ├── Assets/                      # 定制高对比度 HDR 状态图标与 MSIX 资产
    ├── Commands/
    │   └── HdrCommands.cs           # 单屏 / 目标屏 / 批量切换与刷新命令
    ├── Helpers/
    │   ├── DisplayHdrService.cs            # DisplayConfig Win32 HDR 读写封装
    │   ├── CommandPaletteScreenDetector.cs # Command Palette 所在屏幕识别
    │   ├── DisplayChangeWatcher.cs         # WM_DISPLAYCHANGE 与窗口跨屏监听
    │   └── SettingsManager.cs              # 扩展设置持久化管理
    └── Pages/
        └── HdrMonitorsPage.cs       # 多屏 HDR 实时列表页
```

## 环境要求

- Windows 11（推荐 24H2 及以上）或 Windows 10 19041+
- [PowerToys Command Palette](https://learn.microsoft.com/zh-cn/windows/powertoys/command-palette/overview)
- 本地编译仅需 **.NET 10 SDK**（通过 NuGet `Microsoft.Windows.SDK.BuildTools` 打包，无需安装 Visual Studio）
- 本地开发注册或安装自签名 `.msix` 需开启 Windows 开发者模式（或信任自签名证书）

## 快速开始

### 1. 本地编译并注册到本机 Command Palette

```powershell
.\scripts\deploy-dev.ps1
```

注册完成后，打开 Command Palette（默认 `Win + Alt + Space`），输入 `Reload` 并执行 **Reload Command Palette extensions** 即可生效。

### 2. 构建可分发的 `.msix` 安装包

```powershell
# 生成并自签名 x64 .msix（输出至 AppPackages\x64\）
.\scripts\build-msix.ps1

# 生成 ARM64 .msix
.\scripts\build-msix.ps1 -Platform ARM64

# 仅生成未签名 .msix（适用于提交 Microsoft Store）
.\scripts\build-msix.ps1 -SkipSign
```

在其他电脑安装自签名 `.msix` 前，请先将同目录生成的 `ZeroYe-HdrToggle.cer` 导入「本地计算机 → 受信任的根证书颁发机构 / 受信任人」，然后双击 `.msix` 安装。

### 3. 卸载本地包

```powershell
Get-AppxPackage ZeroYe.HdrToggleForCommandPalette | Remove-AppxPackage
```

## 许可证

本项目采用 [MIT License](LICENSE) 开源。
