using System.Runtime.InteropServices;

namespace HdrToggleExtension.Helpers;

/// <summary>
/// Listens for system-wide WM_DISPLAYCHANGE messages and Command Palette window
/// focus/move events on a single lightweight hidden Win32 message-loop thread.
/// </summary>
internal sealed partial class DisplayChangeWatcher : IDisposable
{
    private const uint WmDestroy = 0x0002;
    private const uint WmDisplayChange = 0x007E;
    private const uint WmAppStop = 0x8001;
    private const uint WsOverlapped = 0x00000000;
    private const uint WsExToolWindow = 0x00000080;
    private const uint WsExNoActivate = 0x08000000;

    private const uint EventSystemForeground = 0x0003;
    private const uint EventSystemMoveSizeEnd = 0x000B;
    private const uint WinEventOutOfContext = 0x0000;
    private const uint WinEventSkipOwnProcess = 0x0002;

    private readonly Action _onDisplayChanged;
    private readonly Action _onCommandPaletteScreenMayHaveChanged;
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _readyEvent = new(false);
    private readonly WndProcDelegate _wndProc;
    private readonly WinEventDelegate _winEventProc;

    private IntPtr _hwnd;
    private IntPtr _foregroundHook;
    private IntPtr _moveSizeEndHook;
    private volatile bool _disposed;

    public DisplayChangeWatcher(
        Action onDisplayChanged,
        Action onCommandPaletteScreenMayHaveChanged)
    {
        _onDisplayChanged = onDisplayChanged;
        _onCommandPaletteScreenMayHaveChanged = onCommandPaletteScreenMayHaveChanged;
        _wndProc = WindowProc;
        _winEventProc = WinEventProc;

        _thread = new Thread(MessageLoop)
        {
            Name = "HdrToggle.DisplayAndWindowWatcher",
            IsBackground = true,
        };
        _thread.Start();
        _readyEvent.Wait(TimeSpan.FromSeconds(2));
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        var hwnd = _hwnd;
        if (hwnd != IntPtr.Zero)
        {
            PostMessageW(hwnd, WmAppStop, IntPtr.Zero, IntPtr.Zero);
        }

        _thread.Join(TimeSpan.FromSeconds(2));
        _readyEvent.Dispose();
    }

    private void MessageLoop()
    {
        var className = $"ZeroYe_HdrToggle_DisplayWatcher_{Environment.ProcessId}_{Guid.NewGuid():N}";
        var hInstance = GetModuleHandleW(null);
        ushort atom = 0;

        try
        {
            var wc = new WndClassEx
            {
                CbSize = (uint)Marshal.SizeOf<WndClassEx>(),
                LpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
                HInstance = hInstance,
                LpszClassName = className,
            };

            atom = RegisterClassExW(ref wc);
            if (atom == 0)
            {
                return;
            }

            // Must be a hidden top-level window (NOT HWND_MESSAGE) to receive WM_DISPLAYCHANGE broadcasts.
            _hwnd = CreateWindowExW(
                WsExToolWindow | WsExNoActivate,
                className,
                string.Empty,
                WsOverlapped,
                0,
                0,
                0,
                0,
                IntPtr.Zero,
                IntPtr.Zero,
                hInstance,
                IntPtr.Zero);

            _foregroundHook = SetWinEventHook(
                EventSystemForeground,
                EventSystemForeground,
                IntPtr.Zero,
                _winEventProc,
                0,
                0,
                WinEventOutOfContext | WinEventSkipOwnProcess);

            _moveSizeEndHook = SetWinEventHook(
                EventSystemMoveSizeEnd,
                EventSystemMoveSizeEnd,
                IntPtr.Zero,
                _winEventProc,
                0,
                0,
                WinEventOutOfContext | WinEventSkipOwnProcess);

            _readyEvent.Set();

            if (_hwnd == IntPtr.Zero)
            {
                return;
            }

            while (GetMessageW(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                TranslateMessage(ref msg);
                DispatchMessageW(ref msg);
            }
        }
        finally
        {
            if (_foregroundHook != IntPtr.Zero)
            {
                UnhookWinEvent(_foregroundHook);
                _foregroundHook = IntPtr.Zero;
            }

            if (_moveSizeEndHook != IntPtr.Zero)
            {
                UnhookWinEvent(_moveSizeEndHook);
                _moveSizeEndHook = IntPtr.Zero;
            }

            _readyEvent.Set();
            _hwnd = IntPtr.Zero;
            if (atom != 0)
            {
                UnregisterClassW(className, hInstance);
            }
        }
    }

    private void WinEventProc(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        if (_disposed || hwnd == IntPtr.Zero)
        {
            return;
        }

        if (!CommandPaletteScreenDetector.IsCommandPaletteWindow(hwnd))
        {
            return;
        }

        CommandPaletteScreenDetector.TryUpdateFromCommandPaletteWindow(hwnd);
        _onCommandPaletteScreenMayHaveChanged();
    }

    private IntPtr WindowProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case WmDisplayChange:
                if (!_disposed)
                {
                    CommandPaletteScreenDetector.ClearPidCache();
                    _onDisplayChanged();
                }

                return IntPtr.Zero;

            case WmAppStop:
                DestroyWindow(hwnd);
                return IntPtr.Zero;

            case WmDestroy:
                PostQuitMessage(0);
                return IntPtr.Zero;

            default:
                return DefWindowProcW(hwnd, msg, wParam, lParam);
        }
    }

    private delegate IntPtr WndProcDelegate(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    private delegate void WinEventDelegate(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WndClassEx
    {
        public uint CbSize;
        public uint Style;
        public IntPtr LpfnWndProc;
        public int CbClsExtra;
        public int CbWndExtra;
        public IntPtr HInstance;
        public IntPtr HIcon;
        public IntPtr HCursor;
        public IntPtr HbrBackground;
        public string? LpszMenuName;
        public string LpszClassName;
        public IntPtr HIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeMsg
    {
        public IntPtr Hwnd;
        public uint Message;
        public IntPtr WParam;
        public IntPtr LParam;
        public uint Time;
        public NativePoint Pt;
        public uint LPrivate;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern IntPtr GetModuleHandleW(string? lpModuleName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern ushort RegisterClassExW(ref WndClassEx lpwcx);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterClassW(string lpClassName, IntPtr hInstance);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern IntPtr CreateWindowExW(
        uint dwExStyle,
        string lpClassName,
        string lpWindowName,
        uint dwStyle,
        int x,
        int y,
        int nWidth,
        int nHeight,
        IntPtr hWndParent,
        IntPtr hMenu,
        IntPtr hInstance,
        IntPtr lpParam);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int GetMessageW(out NativeMsg lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TranslateMessage(ref NativeMsg lpMsg);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr DispatchMessageW(ref NativeMsg lpMsg);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr DefWindowProcW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern void PostQuitMessage(int nExitCode);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr SetWinEventHook(
        uint eventMin,
        uint eventMax,
        IntPtr hmodWinEventProc,
        WinEventDelegate lpfnWinEventProc,
        uint idProcess,
        uint idThread,
        uint dwFlags);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWinEvent(IntPtr hWinEventHook);
}
