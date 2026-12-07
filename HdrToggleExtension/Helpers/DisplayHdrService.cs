using System.Globalization;
using System.Runtime.InteropServices;

namespace HdrToggleExtension.Helpers;

internal enum DisplayColorMode
{
    Sdr = 0,
    Wcg = 1,
    Hdr = 2,
}

internal sealed record DisplayHdrInfo(
    string DevicePath,
    string GdiDeviceName,
    string FriendlyName,
    uint AdapterLowPart,
    int AdapterHighPart,
    uint TargetId,
    bool IsPrimary,
    uint Width,
    uint Height,
    double RefreshRateHz,
    uint BitsPerColorChannel,
    bool IsHdrSupported,
    bool IsHdrEnabled,
    bool IsWcgSupported,
    bool IsWcgActive,
    bool IsLimitedByPolicy,
    DisplayColorMode ActiveColorMode,
    bool UsesModernHdrApi)
{
    public string ShortDeviceName
    {
        get
        {
            if (string.IsNullOrWhiteSpace(GdiDeviceName))
            {
                return $"Target-{TargetId}";
            }

            var lastSlash = GdiDeviceName.LastIndexOf('\\');
            return lastSlash >= 0 && lastSlash < GdiDeviceName.Length - 1
                ? GdiDeviceName[(lastSlash + 1)..]
                : GdiDeviceName;
        }
    }

    public string DisplayLabel =>
        string.IsNullOrWhiteSpace(FriendlyName) ? ShortDeviceName : FriendlyName;

    public string StableKey =>
        !string.IsNullOrWhiteSpace(DevicePath)
            ? DevicePath
            : !string.IsNullOrWhiteSpace(GdiDeviceName)
                ? GdiDeviceName
                : $"{AdapterHighPart:X8}:{AdapterLowPart:X8}:{TargetId}";

    public string ColorModeLabel => ActiveColorMode switch
    {
        DisplayColorMode.Hdr => "HDR",
        DisplayColorMode.Wcg => "ACM / WCG",
        _ => "SDR",
    };

    public string FormatSpecs()
    {
        var parts = new List<string>(4)
        {
            IsPrimary ? "主显示器" : "副显示器",
        };

        if (Width > 0 && Height > 0)
        {
            var res = RefreshRateHz > 0
                ? string.Create(CultureInfo.InvariantCulture, $"{Width}×{Height} @ {RefreshRateHz:0.##} Hz")
                : string.Create(CultureInfo.InvariantCulture, $"{Width}×{Height}");
            parts.Add(res);
        }

        if (BitsPerColorChannel > 0)
        {
            parts.Add($"{BitsPerColorChannel}-bit");
        }

        parts.Add($"色彩模式: {ColorModeLabel}");
        return string.Join(" · ", parts);
    }
}

internal sealed record HdrChangeResult(
    bool Success,
    bool Changed,
    DisplayHdrInfo? Display,
    bool TargetEnabled,
    int Win32Error,
    string Message);

internal sealed record BatchHdrChangeResult(
    int TargetedCount,
    int ChangedCount,
    int AlreadyInStateCount,
    int FailedCount,
    IReadOnlyList<HdrChangeResult> Details);

internal sealed record TargetResolutionResult(
    IReadOnlyList<DisplayHdrInfo> Targets,
    DisplayHdrInfo? CurrentPaletteDisplay,
    bool CurrentDisplayUnsupported,
    string ScopeLabel);

internal static class DisplayHdrService
{
    private const uint QdcOnlyActivePaths = 0x00000002;
    private const uint DisplayConfigPathActive = 0x00000001;
    private const uint DisplayConfigPathModeIdxInvalid = 0xFFFFFFFF;
    private const uint DisplayConfigModeInfoTypeSource = 1;

    private const int ErrorSuccess = 0;
    private const int ErrorNotSupported = 50;
    private const int ErrorInvalidParameter = 87;
    private const int ErrorInsufficientBuffer = 122;

    private const int DeviceInfoGetSourceName = 1;
    private const int DeviceInfoGetTargetName = 2;
    private const int DeviceInfoGetAdvancedColorInfo = 9;
    private const int DeviceInfoSetAdvancedColorState = 10;
    private const int DeviceInfoGetAdvancedColorInfo2 = 15;
    private const int DeviceInfoSetHdrState = 16;

    public static IReadOnlyList<DisplayHdrInfo> GetDisplays()
    {
        if (!TryQueryActiveDisplayConfig(out var paths, out var modes))
        {
            return [];
        }

        var displays = new List<DisplayHdrInfo>(paths.Length);
        var seenTargets = new HashSet<(int High, uint Low, uint TargetId)>();

        foreach (var path in paths)
        {
            if ((path.Flags & DisplayConfigPathActive) == 0)
            {
                continue;
            }

            var adapterId = path.TargetInfo.AdapterId;
            var targetId = path.TargetInfo.Id;
            if (!seenTargets.Add((adapterId.HighPart, adapterId.LowPart, targetId)))
            {
                continue;
            }

            var (friendlyName, devicePath) = GetTargetDeviceName(adapterId, targetId);
            var gdiDeviceName = GetSourceDeviceName(path.SourceInfo.AdapterId, path.SourceInfo.Id);

            uint width = 0;
            uint height = 0;
            var isPrimary = false;
            var sourceModeIdx = path.SourceInfo.ModeInfoIdx;
            if (sourceModeIdx != DisplayConfigPathModeIdxInvalid && sourceModeIdx < modes.Length)
            {
                var mode = modes[sourceModeIdx];
                if (mode.InfoType == DisplayConfigModeInfoTypeSource)
                {
                    width = mode.SourceMode.Width;
                    height = mode.SourceMode.Height;
                    isPrimary = mode.SourceMode.PositionX == 0 && mode.SourceMode.PositionY == 0;
                }
            }

            var refreshRate = path.TargetInfo.RefreshRate.Denominator > 0
                ? Math.Round(
                    (double)path.TargetInfo.RefreshRate.Numerator / path.TargetInfo.RefreshRate.Denominator,
                    2)
                : 0;

            var colorInfo = GetAdvancedColorInfo(adapterId, targetId);

            displays.Add(new DisplayHdrInfo(
                DevicePath: devicePath,
                GdiDeviceName: gdiDeviceName,
                FriendlyName: friendlyName,
                AdapterLowPart: adapterId.LowPart,
                AdapterHighPart: adapterId.HighPart,
                TargetId: targetId,
                IsPrimary: isPrimary,
                Width: width,
                Height: height,
                RefreshRateHz: refreshRate,
                BitsPerColorChannel: colorInfo.BitsPerColorChannel,
                IsHdrSupported: colorInfo.IsHdrSupported,
                IsHdrEnabled: colorInfo.IsHdrEnabled,
                IsWcgSupported: colorInfo.IsWcgSupported,
                IsWcgActive: colorInfo.IsWcgActive,
                IsLimitedByPolicy: colorInfo.IsLimitedByPolicy,
                ActiveColorMode: colorInfo.ActiveColorMode,
                UsesModernHdrApi: colorInfo.UsesModernHdrApi));
        }

        // Primary display first, then HDR-capable displays, then by GDI device name
        displays.Sort((a, b) =>
        {
            var primaryCmp = b.IsPrimary.CompareTo(a.IsPrimary);
            if (primaryCmp != 0)
            {
                return primaryCmp;
            }

            var hdrCmp = b.IsHdrSupported.CompareTo(a.IsHdrSupported);
            if (hdrCmp != 0)
            {
                return hdrCmp;
            }

            return string.Compare(a.GdiDeviceName, b.GdiDeviceName, StringComparison.OrdinalIgnoreCase);
        });

        return displays;
    }

    public static HdrChangeResult SetDisplayHdr(string stableKey, bool enable)
    {
        var displays = GetDisplays();
        var display = displays.FirstOrDefault(d =>
            string.Equals(d.StableKey, stableKey, StringComparison.OrdinalIgnoreCase));

        if (display is null)
        {
            return new HdrChangeResult(
                Success: false,
                Changed: false,
                Display: null,
                TargetEnabled: enable,
                Win32Error: ErrorInvalidParameter,
                Message: "未找到对应显示器，可能已断开连接。");
        }

        return SetDisplayHdr(display, enable);
    }

    public static HdrChangeResult ToggleDisplayHdr(string stableKey)
    {
        var displays = GetDisplays();
        var display = displays.FirstOrDefault(d =>
            string.Equals(d.StableKey, stableKey, StringComparison.OrdinalIgnoreCase));

        if (display is null)
        {
            return new HdrChangeResult(
                Success: false,
                Changed: false,
                Display: null,
                TargetEnabled: false,
                Win32Error: ErrorInvalidParameter,
                Message: "未找到对应显示器，可能已断开连接。");
        }

        return SetDisplayHdr(display, !display.IsHdrEnabled);
    }

    public static HdrChangeResult SetDisplayHdr(DisplayHdrInfo display, bool enable)
    {
        if (!display.IsHdrSupported)
        {
            return new HdrChangeResult(
                Success: false,
                Changed: false,
                Display: display,
                TargetEnabled: enable,
                Win32Error: ErrorNotSupported,
                Message: $"{display.DisplayLabel} 不支持 HDR。");
        }

        if (display.IsLimitedByPolicy && enable)
        {
            return new HdrChangeResult(
                Success: false,
                Changed: false,
                Display: display,
                TargetEnabled: enable,
                Win32Error: ErrorNotSupported,
                Message: $"{display.DisplayLabel} 受系统策略限制，无法开启 HDR。");
        }

        if (display.IsHdrEnabled == enable)
        {
            var stateText = enable ? "已开启" : "已关闭";
            return new HdrChangeResult(
                Success: true,
                Changed: false,
                Display: display,
                TargetEnabled: enable,
                Win32Error: ErrorSuccess,
                Message: $"{display.DisplayLabel} 的 HDR 当前{stateText}。");
        }

        var adapterId = new Luid
        {
            LowPart = display.AdapterLowPart,
            HighPart = display.AdapterHighPart,
        };

        int err;
        if (display.UsesModernHdrApi)
        {
            err = SetHdrStateV2(adapterId, display.TargetId, enable);
            if (err is ErrorInvalidParameter or ErrorNotSupported)
            {
                err = SetAdvancedColorStateV1(adapterId, display.TargetId, enable);
            }
        }
        else
        {
            err = SetAdvancedColorStateV1(adapterId, display.TargetId, enable);
        }

        if (err != ErrorSuccess)
        {
            var actionText = enable ? "开启" : "关闭";
            return new HdrChangeResult(
                Success: false,
                Changed: false,
                Display: display,
                TargetEnabled: enable,
                Win32Error: err,
                Message: $"{actionText} {display.DisplayLabel} 的 HDR 失败（Win32 错误码: {err}）。");
        }

        var actionDone = enable ? "已开启" : "已关闭";
        return new HdrChangeResult(
            Success: true,
            Changed: true,
            Display: display with
            {
                IsHdrEnabled = enable,
                ActiveColorMode = enable
                    ? DisplayColorMode.Hdr
                    : (display.IsWcgSupported && display.IsWcgActive ? DisplayColorMode.Wcg : DisplayColorMode.Sdr),
            },
            TargetEnabled: enable,
            Win32Error: ErrorSuccess,
            Message: $"{actionDone} {display.DisplayLabel} 的 HDR");
    }

    public static BatchHdrChangeResult SetDisplaysHdr(IEnumerable<DisplayHdrInfo> targets, bool enable)
    {
        var list = targets.Where(d => d.IsHdrSupported).ToList();
        var results = new List<HdrChangeResult>(list.Count);
        var changed = 0;
        var already = 0;
        var failed = 0;

        foreach (var display in list)
        {
            var res = SetDisplayHdr(display, enable);
            results.Add(res);
            if (!res.Success)
            {
                failed++;
            }
            else if (res.Changed)
            {
                changed++;
            }
            else
            {
                already++;
            }
        }

        return new BatchHdrChangeResult(list.Count, changed, already, failed, results);
    }

    public static DisplayHdrInfo? FindCommandPaletteDisplay(IReadOnlyList<DisplayHdrInfo> allDisplays)
    {
        if (allDisplays.Count == 0)
        {
            return null;
        }

        var deviceName = CommandPaletteScreenDetector.TryGetCurrentCommandPaletteDeviceName();
        if (!string.IsNullOrWhiteSpace(deviceName))
        {
            var matched = allDisplays.FirstOrDefault(d =>
                string.Equals(d.GdiDeviceName, deviceName, StringComparison.OrdinalIgnoreCase));
            if (matched is not null)
            {
                return matched;
            }
        }

        return allDisplays.FirstOrDefault(d => d.IsPrimary) ?? allDisplays[0];
    }

    public static TargetResolutionResult ResolveTargets(
        IReadOnlyList<DisplayHdrInfo> allDisplays,
        string targetSelection)
    {
        var currentPaletteDisplay = FindCommandPaletteDisplay(allDisplays);
        var hdrCapable = allDisplays.Where(d => d.IsHdrSupported).ToList();

        if (string.IsNullOrWhiteSpace(targetSelection) ||
            string.Equals(targetSelection, TargetSelectionModes.Current, StringComparison.OrdinalIgnoreCase))
        {
            if (currentPaletteDisplay is null)
            {
                return new TargetResolutionResult([], null, false, "当前屏幕");
            }

            if (!currentPaletteDisplay.IsHdrSupported)
            {
                return new TargetResolutionResult(
                    Targets: [],
                    CurrentPaletteDisplay: currentPaletteDisplay,
                    CurrentDisplayUnsupported: true,
                    ScopeLabel: $"当前屏幕 ({currentPaletteDisplay.DisplayLabel})");
            }

            return new TargetResolutionResult(
                Targets: [currentPaletteDisplay],
                CurrentPaletteDisplay: currentPaletteDisplay,
                CurrentDisplayUnsupported: false,
                ScopeLabel: $"当前屏幕 ({currentPaletteDisplay.DisplayLabel})");
        }

        if (hdrCapable.Count == 0)
        {
            return new TargetResolutionResult([], currentPaletteDisplay, false, "支持 HDR 的显示器");
        }

        if (string.Equals(targetSelection, TargetSelectionModes.Primary, StringComparison.OrdinalIgnoreCase))
        {
            var primary = hdrCapable.FirstOrDefault(d => d.IsPrimary) ?? hdrCapable[0];
            return new TargetResolutionResult([primary], currentPaletteDisplay, false, $"主显示器 ({primary.DisplayLabel})");
        }

        if (string.Equals(targetSelection, TargetSelectionModes.All, StringComparison.OrdinalIgnoreCase))
        {
            return new TargetResolutionResult(hdrCapable, currentPaletteDisplay, false, "所有支持 HDR 的显示器");
        }

        var matched = hdrCapable.FirstOrDefault(d =>
            string.Equals(d.StableKey, targetSelection, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(d.GdiDeviceName, targetSelection, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(d.DisplayLabel, targetSelection, StringComparison.OrdinalIgnoreCase));

        if (matched is not null)
        {
            return new TargetResolutionResult([matched], currentPaletteDisplay, false, matched.DisplayLabel);
        }

        var fallback = hdrCapable.FirstOrDefault(d => d.IsPrimary) ?? hdrCapable[0];
        return new TargetResolutionResult([fallback], currentPaletteDisplay, false, $"主显示器 ({fallback.DisplayLabel})");
    }

    private static unsafe bool TryQueryActiveDisplayConfig(
        out DisplayConfigPathInfo[] paths,
        out DisplayConfigModeInfo[] modes)
    {
        for (var attempt = 0; attempt < 4; attempt++)
        {
            var sizeErr = GetDisplayConfigBufferSizes(QdcOnlyActivePaths, out var pathCount, out var modeCount);
            if (sizeErr != ErrorSuccess || pathCount == 0)
            {
                paths = [];
                modes = [];
                return false;
            }

            paths = new DisplayConfigPathInfo[pathCount];
            modes = new DisplayConfigModeInfo[modeCount];

            fixed (DisplayConfigPathInfo* pPaths = paths)
            fixed (DisplayConfigModeInfo* pModes = modes)
            {
                var queryErr = QueryDisplayConfig(
                    QdcOnlyActivePaths,
                    ref pathCount,
                    pPaths,
                    ref modeCount,
                    pModes,
                    IntPtr.Zero);

                if (queryErr == ErrorSuccess)
                {
                    if (pathCount < paths.Length)
                    {
                        Array.Resize(ref paths, (int)pathCount);
                    }

                    if (modeCount < modes.Length)
                    {
                        Array.Resize(ref modes, (int)modeCount);
                    }

                    return true;
                }

                if (queryErr != ErrorInsufficientBuffer)
                {
                    paths = [];
                    modes = [];
                    return false;
                }
            }
        }

        paths = [];
        modes = [];
        return false;
    }

    private static unsafe (string FriendlyName, string DevicePath) GetTargetDeviceName(Luid adapterId, uint targetId)
    {
        var packet = new DisplayConfigTargetDeviceName
        {
            Header = new DisplayConfigDeviceInfoHeader
            {
                Type = DeviceInfoGetTargetName,
                Size = (uint)sizeof(DisplayConfigTargetDeviceName),
                AdapterId = adapterId,
                Id = targetId,
            },
        };

        var err = DisplayConfigGetDeviceInfo(&packet.Header);
        if (err != ErrorSuccess)
        {
            return (string.Empty, string.Empty);
        }

        var friendly = ReadNullTerminatedString(packet.MonitorFriendlyDeviceName, 64);
        var path = ReadNullTerminatedString(packet.MonitorDevicePath, 128);
        return (friendly, path);
    }

    private static unsafe string GetSourceDeviceName(Luid adapterId, uint sourceId)
    {
        var packet = new DisplayConfigSourceDeviceName
        {
            Header = new DisplayConfigDeviceInfoHeader
            {
                Type = DeviceInfoGetSourceName,
                Size = (uint)sizeof(DisplayConfigSourceDeviceName),
                AdapterId = adapterId,
                Id = sourceId,
            },
        };

        var err = DisplayConfigGetDeviceInfo(&packet.Header);
        if (err != ErrorSuccess)
        {
            return string.Empty;
        }

        return ReadNullTerminatedString(packet.ViewGdiDeviceName, 32);
    }

    private static unsafe AdvancedColorQueryResult GetAdvancedColorInfo(Luid adapterId, uint targetId)
    {
        // Prefer Windows 11 24H2+ API (DISPLAYCONFIG_DEVICE_INFO_GET_ADVANCED_COLOR_INFO_2)
        // which cleanly separates HDR from WCG/ACM.
        var info2 = new DisplayConfigGetAdvancedColorInfo2
        {
            Header = new DisplayConfigDeviceInfoHeader
            {
                Type = DeviceInfoGetAdvancedColorInfo2,
                Size = (uint)sizeof(DisplayConfigGetAdvancedColorInfo2),
                AdapterId = adapterId,
                Id = targetId,
            },
        };

        if (DisplayConfigGetDeviceInfo(&info2.Header) == ErrorSuccess)
        {
            var value = info2.Value;
            var limitedByPolicy = (value & (1u << 3)) != 0;
            var hdrSupported = (value & (1u << 4)) != 0;
            var hdrUserEnabled = (value & (1u << 5)) != 0;
            var wcgSupported = (value & (1u << 6)) != 0;
            var activeMode = info2.ActiveColorMode switch
            {
                2 => DisplayColorMode.Hdr,
                1 => DisplayColorMode.Wcg,
                _ => DisplayColorMode.Sdr,
            };

            return new AdvancedColorQueryResult(
                IsHdrSupported: hdrSupported,
                IsHdrEnabled: activeMode == DisplayColorMode.Hdr || hdrUserEnabled,
                IsWcgSupported: wcgSupported,
                IsWcgActive: activeMode == DisplayColorMode.Wcg,
                IsLimitedByPolicy: limitedByPolicy,
                BitsPerColorChannel: info2.BitsPerColorChannel,
                ActiveColorMode: activeMode,
                UsesModernHdrApi: true);
        }

        // Fallback for older Windows 10 / Windows 11 (< 24H2)
        var info1 = new DisplayConfigGetAdvancedColorInfo
        {
            Header = new DisplayConfigDeviceInfoHeader
            {
                Type = DeviceInfoGetAdvancedColorInfo,
                Size = (uint)sizeof(DisplayConfigGetAdvancedColorInfo),
                AdapterId = adapterId,
                Id = targetId,
            },
        };

        if (DisplayConfigGetDeviceInfo(&info1.Header) == ErrorSuccess)
        {
            var value = info1.Value;
            var supported = (value & (1u << 0)) != 0;
            var enabled = (value & (1u << 1)) != 0;
            var wcgEnforced = (value & (1u << 2)) != 0;
            var limitedByPolicy = (value & (1u << 3)) != 0;

            var isHdrActive = enabled && !wcgEnforced;
            var mode = isHdrActive
                ? DisplayColorMode.Hdr
                : (wcgEnforced ? DisplayColorMode.Wcg : DisplayColorMode.Sdr);

            return new AdvancedColorQueryResult(
                IsHdrSupported: supported,
                IsHdrEnabled: isHdrActive,
                IsWcgSupported: wcgEnforced,
                IsWcgActive: wcgEnforced,
                IsLimitedByPolicy: limitedByPolicy,
                BitsPerColorChannel: info1.BitsPerColorChannel,
                ActiveColorMode: mode,
                UsesModernHdrApi: false);
        }

        return new AdvancedColorQueryResult(
            IsHdrSupported: false,
            IsHdrEnabled: false,
            IsWcgSupported: false,
            IsWcgActive: false,
            IsLimitedByPolicy: false,
            BitsPerColorChannel: 0,
            ActiveColorMode: DisplayColorMode.Sdr,
            UsesModernHdrApi: false);
    }

    private static unsafe int SetHdrStateV2(Luid adapterId, uint targetId, bool enable)
    {
        var packet = new DisplayConfigSetHdrState
        {
            Header = new DisplayConfigDeviceInfoHeader
            {
                Type = DeviceInfoSetHdrState,
                Size = (uint)sizeof(DisplayConfigSetHdrState),
                AdapterId = adapterId,
                Id = targetId,
            },
            Value = enable ? 1u : 0u,
        };

        return DisplayConfigSetDeviceInfo(&packet.Header);
    }

    private static unsafe int SetAdvancedColorStateV1(Luid adapterId, uint targetId, bool enable)
    {
        var packet = new DisplayConfigSetAdvancedColorState
        {
            Header = new DisplayConfigDeviceInfoHeader
            {
                Type = DeviceInfoSetAdvancedColorState,
                Size = (uint)sizeof(DisplayConfigSetAdvancedColorState),
                AdapterId = adapterId,
                Id = targetId,
            },
            Value = enable ? 1u : 0u,
        };

        return DisplayConfigSetDeviceInfo(&packet.Header);
    }

    private static unsafe string ReadNullTerminatedString(char* buffer, int maxLength)
    {
        var length = 0;
        while (length < maxLength && buffer[length] != '\0')
        {
            length++;
        }

        return length == 0 ? string.Empty : new string(buffer, 0, length).Trim();
    }

    private readonly record struct AdvancedColorQueryResult(
        bool IsHdrSupported,
        bool IsHdrEnabled,
        bool IsWcgSupported,
        bool IsWcgActive,
        bool IsLimitedByPolicy,
        uint BitsPerColorChannel,
        DisplayColorMode ActiveColorMode,
        bool UsesModernHdrApi);

    [StructLayout(LayoutKind.Sequential)]
    private struct Luid
    {
        public uint LowPart;
        public int HighPart;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DisplayConfigRational
    {
        public uint Numerator;
        public uint Denominator;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DisplayConfigPathSourceInfo
    {
        public Luid AdapterId;
        public uint Id;
        public uint ModeInfoIdx;
        public uint StatusFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DisplayConfigPathTargetInfo
    {
        public Luid AdapterId;
        public uint Id;
        public uint ModeInfoIdx;
        public uint OutputTechnology;
        public uint Rotation;
        public uint Scaling;
        public DisplayConfigRational RefreshRate;
        public uint ScanLineOrdering;
        public int TargetAvailable;
        public uint StatusFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DisplayConfigPathInfo
    {
        public DisplayConfigPathSourceInfo SourceInfo;
        public DisplayConfigPathTargetInfo TargetInfo;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DisplayConfigSourceMode
    {
        public uint Width;
        public uint Height;
        public uint PixelFormat;
        public int PositionX;
        public int PositionY;
    }

    [StructLayout(LayoutKind.Explicit, Size = 64)]
    private struct DisplayConfigModeInfo
    {
        [FieldOffset(0)]
        public uint InfoType;

        [FieldOffset(4)]
        public uint Id;

        [FieldOffset(8)]
        public Luid AdapterId;

        [FieldOffset(16)]
        public DisplayConfigSourceMode SourceMode;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DisplayConfigDeviceInfoHeader
    {
        public int Type;
        public uint Size;
        public Luid AdapterId;
        public uint Id;
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct DisplayConfigTargetDeviceName
    {
        public DisplayConfigDeviceInfoHeader Header;
        public uint Flags;
        public uint OutputTechnology;
        public ushort EdidManufactureId;
        public ushort EdidProductCodeId;
        public uint ConnectorInstance;
        public fixed char MonitorFriendlyDeviceName[64];
        public fixed char MonitorDevicePath[128];
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct DisplayConfigSourceDeviceName
    {
        public DisplayConfigDeviceInfoHeader Header;
        public fixed char ViewGdiDeviceName[32];
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DisplayConfigGetAdvancedColorInfo
    {
        public DisplayConfigDeviceInfoHeader Header;
        public uint Value;
        public uint ColorEncoding;
        public uint BitsPerColorChannel;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DisplayConfigGetAdvancedColorInfo2
    {
        public DisplayConfigDeviceInfoHeader Header;
        public uint Value;
        public uint ColorEncoding;
        public uint BitsPerColorChannel;
        public uint ActiveColorMode;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DisplayConfigSetAdvancedColorState
    {
        public DisplayConfigDeviceInfoHeader Header;
        public uint Value;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DisplayConfigSetHdrState
    {
        public DisplayConfigDeviceInfoHeader Header;
        public uint Value;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int GetDisplayConfigBufferSizes(
        uint flags,
        out uint numPathArrayElements,
        out uint numModeInfoArrayElements);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern unsafe int QueryDisplayConfig(
        uint flags,
        ref uint numPathArrayElements,
        DisplayConfigPathInfo* pathArray,
        ref uint numModeInfoArrayElements,
        DisplayConfigModeInfo* modeInfoArray,
        IntPtr currentTopologyId);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern unsafe int DisplayConfigGetDeviceInfo(
        DisplayConfigDeviceInfoHeader* requestPacket);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern unsafe int DisplayConfigSetDeviceInfo(
        DisplayConfigDeviceInfoHeader* setPacket);
}

internal static class TargetSelectionModes
{
    public const string Current = "current";
    public const string Primary = "primary";
    public const string All = "all";
}
