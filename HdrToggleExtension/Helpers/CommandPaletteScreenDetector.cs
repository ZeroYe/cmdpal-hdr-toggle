using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace HdrToggleExtension.Helpers;

/// <summary>
/// Detects which physical monitor (GDI device name, e.g. \\.\DISPLAY1) currently hosts
/// the PowerToys Command Palette (Microsoft.CmdPal.UI.exe) window.
/// </summary>
internal static class CommandPaletteScreenDetector
{
    private const uint MonitorDefaultToNearest = 0x00000002;
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const int MinVisibleWindowEdgePx = 40;

    private static readonly ConcurrentDictionary<uint, bool> PidIsCmdPalCache = new();
    private static volatile string? _lastDetectedDeviceName;

    public static bool IsCommandPaletteWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return false;
        }

        _ = GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == 0)
        {
            return false;
        }

        return IsCommandPaletteProcess(pid);
    }

    public static string? TryUpdateFromCommandPaletteWindow(IntPtr hwnd)
    {
        if (!IsCommandPaletteWindow(hwnd))
        {
            return null;
        }

        if (!GetWindowRect(hwnd, out var rect))
        {
            return null;
        }

        var width = rect.Right - rect.Left;
        var height = rect.Bottom - rect.Top;
        if (width < MinVisibleWindowEdgePx || height < MinVisibleWindowEdgePx)
        {
            return null;
        }

        var deviceName = GetMonitorDeviceNameFromWindow(hwnd);
        if (!string.IsNullOrWhiteSpace(deviceName))
        {
            _lastDetectedDeviceName = deviceName;
        }

        return deviceName;
    }

    /// <summary>
    /// Resolves the GDI device name of the monitor hosting Command Palette right now.
    /// Priority:
    /// 1. Foreground window if it belongs to Microsoft.CmdPal.UI
    /// 2. Largest visible top-level Microsoft.CmdPal.UI window
    /// 3. Non-zero sized (even if currently hiding) Microsoft.CmdPal.UI window
    /// 4. Last known Command Palette monitor
    /// 5. Current cursor monitor fallback
    /// </summary>
    public static string? TryGetCurrentCommandPaletteDeviceName()
    {
        // 1. Foreground window (most accurate at the moment user invokes a command)
        var fg = GetForegroundWindow();
        if (fg != IntPtr.Zero && IsCommandPaletteWindow(fg))
        {
            var fgDevice = TryUpdateFromCommandPaletteWindow(fg);
            if (!string.IsNullOrWhiteSpace(fgDevice))
            {
                return fgDevice;
            }
        }

        // 2 & 3. Enumerate top-level windows belonging to Microsoft.CmdPal.UI
        IntPtr bestVisibleHwnd = IntPtr.Zero;
        long bestVisibleArea = 0;
        IntPtr bestHiddenHwnd = IntPtr.Zero;
        long bestHiddenArea = 0;

        EnumWindows(
            (hwnd, _) =>
            {
                if (!IsCommandPaletteWindow(hwnd))
                {
                    return true;
                }

                if (!GetWindowRect(hwnd, out var rect))
                {
                    return true;
                }

                var width = rect.Right - rect.Left;
                var height = rect.Bottom - rect.Top;
                if (width < MinVisibleWindowEdgePx || height < MinVisibleWindowEdgePx)
                {
                    return true;
                }

                var area = (long)width * height;
                if (IsWindowVisible(hwnd))
                {
                    if (area > bestVisibleArea)
                    {
                        bestVisibleArea = area;
                        bestVisibleHwnd = hwnd;
                    }
                }
                else if (area > bestHiddenArea)
                {
                    bestHiddenArea = area;
                    bestHiddenHwnd = hwnd;
                }

                return true;
            },
            IntPtr.Zero);

        if (bestVisibleHwnd != IntPtr.Zero)
        {
            var device = GetMonitorDeviceNameFromWindow(bestVisibleHwnd);
            if (!string.IsNullOrWhiteSpace(device))
            {
                _lastDetectedDeviceName = device;
                return device;
            }
        }

        if (bestHiddenHwnd != IntPtr.Zero)
        {
            var device = GetMonitorDeviceNameFromWindow(bestHiddenHwnd);
            if (!string.IsNullOrWhiteSpace(device))
            {
                _lastDetectedDeviceName = device;
                return device;
            }
        }

        // 4. Cached last detected device
        if (!string.IsNullOrWhiteSpace(_lastDetectedDeviceName))
        {
            return _lastDetectedDeviceName;
        }

        // 5. Cursor position fallback
        if (GetCursorPos(out var pt))
        {
            var hMonitor = MonitorFromPoint(pt, MonitorDefaultToNearest);
            var device = GetMonitorDeviceNameFromMonitor(hMonitor);
            if (!string.IsNullOrWhiteSpace(device))
            {
                return device;
            }
        }

        return null;
    }

    public static void ClearPidCache() => PidIsCmdPalCache.Clear();

    private static bool IsCommandPaletteProcess(uint pid)
    {
        if (PidIsCmdPalCache.TryGetValue(pid, out var cached))
        {
            return cached;
        }

        // Keep cache bounded over long sessions when PIDs churn
        if (PidIsCmdPalCache.Count > 256)
        {
            PidIsCmdPalCache.Clear();
        }

        var isCmdPal = QueryIsCommandPaletteProcess(pid);
        PidIsCmdPalCache[pid] = isCmdPal;
        return isCmdPal;
    }

    private static unsafe bool QueryIsCommandPaletteProcess(uint pid)
    {
        var hProcess = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (hProcess == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            var buffer = stackalloc char[512];
            uint size = 512;
            if (!QueryFullProcessImageNameW(hProcess, 0, buffer, ref size) || size == 0)
            {
                return false;
            }

            var path = new ReadOnlySpan<char>(buffer, (int)size);
            var lastSlash = path.LastIndexOf('\\');
            var fileName = lastSlash >= 0 ? path[(lastSlash + 1)..] : path;
            return fileName.Equals("Microsoft.CmdPal.UI.exe", StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            CloseHandle(hProcess);
        }
    }

    private static string? GetMonitorDeviceNameFromWindow(IntPtr hwnd)
    {
        var hMonitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
        return GetMonitorDeviceNameFromMonitor(hMonitor);
    }

    private static unsafe string? GetMonitorDeviceNameFromMonitor(IntPtr hMonitor)
    {
        if (hMonitor == IntPtr.Zero)
        {
            return null;
        }

        var info = new MonitorInfoExW
        {
            CbSize = (uint)sizeof(MonitorInfoExW),
        };

        if (!GetMonitorInfoW(hMonitor, &info))
        {
            return null;
        }

        var len = 0;
        while (len < 32 && info.SzDevice[len] != '\0')
        {
            len++;
        }

        return len == 0 ? null : new string(info.SzDevice, 0, len).Trim();
    }

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct MonitorInfoExW
    {
        public uint CbSize;
        public NativeRect RcMonitor;
        public NativeRect RcWork;
        public uint DwFlags;
        public fixed char SzDevice[32];
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out NativeRect lpRect);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out NativePoint lpPoint);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr MonitorFromPoint(NativePoint pt, uint dwFlags);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern unsafe bool GetMonitorInfoW(IntPtr hMonitor, MonitorInfoExW* lpmi);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, uint dwProcessId);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern unsafe bool QueryFullProcessImageNameW(IntPtr hProcess, uint dwFlags, char* lpExeName, ref uint lpdwSize);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);
}
