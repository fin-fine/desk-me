using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Windows.Media.Control;

namespace DeskMe;

// All rectangles and points in this file are physical desktop pixels. The WPF
// application declares PerMonitorV2 awareness and performs its own DIP conversion.
public readonly record struct NativePoint(int X, int Y);

public readonly record struct NativeRect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Math.Max(0, Right - Left);
    public int Height => Math.Max(0, Bottom - Top);
    public NativePoint Center => new(Left + Width / 2, Top + Height / 2);
    public bool Contains(NativePoint point) => point.X >= Left && point.X < Right && point.Y >= Top && point.Y < Bottom;
}

public readonly record struct MonitorArea(NativeRect Bounds, NativeRect WorkArea, bool IsPrimary);

public readonly record struct WindowSnapshot(
    nint Handle, NativeRect Bounds, NativeRect WorkArea, NativeRect MonitorBounds,
    bool IsVisible, bool IsMinimized, bool IsMaximized, bool IsFullscreen, bool IsCloaked, uint Dpi)
{
    public bool CanAttach => IsVisible && !IsMinimized && !IsCloaked && !IsFullscreen && Bounds.Width >= 120 && Bounds.Height >= 80;
}

/// <summary>
/// Desktop geometry only: no document titles, document text, screenshots or
/// application contents are read. Mutation helpers reject windows not owned by
/// this process, so following another window never moves that window itself.
/// </summary>
public static class NativeWindows
{
    public const int WM_MOUSEACTIVATE = 0x0021;
    public const int MA_NOACTIVATE = 3;
    public const int WM_DPICHANGED = 0x02E0;
    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_NOACTIVATE = 0x08000000L;
    private const long WS_EX_TOOLWINDOW = 0x00000080L;
    private const long WS_EX_APPWINDOW = 0x00040000L;
    private const long WS_EX_TRANSPARENT = 0x00000020L;
    private const uint SWP_NOSIZE = 0x0001, SWP_NOMOVE = 0x0002, SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010, SWP_FRAMECHANGED = 0x0020, SWP_NOOWNERZORDER = 0x0200;
    private const uint MONITOR_DEFAULTTONEAREST = 2;
    private const uint GA_ROOT = 2;
    private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9, DWMWA_CLOAKED = 14;
    private static readonly uint OwnProcessId = (uint)Environment.ProcessId;
    private static readonly HashSet<string> ShellClasses = new(StringComparer.Ordinal)
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd",
        "NotifyIconOverflowWindow", "#32768", "MultitaskingViewFrame",
        "TaskManagerWindow", "XamlExplorerHostIslandWindow"
    };
    private static readonly HashSet<string> ShellProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "StartMenuExperienceHost", "SearchHost", "SearchApp", "ShellExperienceHost",
        "LockApp", "ScreenClippingHost", "TextInputHost", "CredentialUIBroker"
    };

    public static bool TryGetCursor(out NativePoint point)
    {
        bool success = GetCursorPos(out POINT native);
        point = new(native.X, native.Y);
        return success;
    }

    public static nint GetForegroundHandle() => GetForegroundWindow();

    public static bool IsWindowAlive(nint handle) => handle != 0 && IsWindow(handle);

    public static bool IsOwnWindow(nint handle)
    {
        if (handle == 0) return false;
        GetWindowThreadProcessId(handle, out uint pid);
        return pid == OwnProcessId;
    }

    public static bool TryGetForegroundWindow(out WindowSnapshot snapshot)
    {
        if (!TryGetWindowSnapshot(GetForegroundWindow(), out snapshot)) return false;
        return snapshot.IsVisible && !snapshot.IsMinimized && !snapshot.IsCloaked;
    }

    public static bool TryGetWindowSnapshot(nint handle, out WindowSnapshot snapshot)
    {
        snapshot = default;
        if (!IsEligibleApplicationWindow(handle)) return false;
        nint root = GetAncestor(handle, GA_ROOT);
        if (root != 0) handle = root;
        bool visible = IsWindowVisible(handle);
        bool minimized = IsIconic(handle);
        bool maximized = IsZoomed(handle);
        bool cloaked = DwmGetWindowAttributeInt(handle, DWMWA_CLOAKED, out int cloak, sizeof(int)) == 0 && cloak != 0;
        RECT native;
        // DWM reports the visible frame without invisible resize padding.
        if (DwmGetWindowAttributeRect(handle, DWMWA_EXTENDED_FRAME_BOUNDS, out native, Marshal.SizeOf<RECT>()) != 0
            && !GetWindowRect(handle, out native)) return false;
        NativeRect bounds = native.ToRect();
        MonitorArea monitor = GetMonitorArea(handle);
        bool fullscreen = visible && !minimized && !cloaked && bounds.Width > 0 && bounds.Height > 0
            && Math.Abs(bounds.Left - monitor.Bounds.Left) <= 2
            && Math.Abs(bounds.Top - monitor.Bounds.Top) <= 2
            && Math.Abs(bounds.Right - monitor.Bounds.Right) <= 2
            && Math.Abs(bounds.Bottom - monitor.Bounds.Bottom) <= 2;
        snapshot = new(handle, bounds, monitor.WorkArea, monitor.Bounds, visible, minimized, maximized, fullscreen, cloaked, GetDpi(handle));
        return true;
    }

    public static bool IsEligibleApplicationWindow(nint handle)
    {
        if (handle == 0 || !IsWindow(handle) || handle == GetDesktopWindow() || handle == GetShellWindow()) return false;
        nint root = GetAncestor(handle, GA_ROOT);
        if (root != 0) handle = root;
        GetWindowThreadProcessId(handle, out uint pid);
        if (pid == 0 || pid == OwnProcessId) return false;
        var className = new StringBuilder(256);
        GetClassName(handle, className, className.Capacity);
        if (ShellClasses.Contains(className.ToString())) return false;
        try
        {
            using Process process = Process.GetProcessById((int)pid);
            return !ShellProcesses.Contains(process.ProcessName);
        }
        catch (ArgumentException) { return false; }
        catch (System.ComponentModel.Win32Exception) { return false; }
        catch (InvalidOperationException) { return false; }
    }

    public static MonitorArea GetMonitorArea(NativePoint point) => ReadMonitor(MonitorFromPoint(new POINT { X = point.X, Y = point.Y }, MONITOR_DEFAULTTONEAREST));
    public static MonitorArea GetMonitorArea(nint handle) => ReadMonitor(MonitorFromWindow(handle, MONITOR_DEFAULTTONEAREST));

    private static MonitorArea ReadMonitor(nint handle)
    {
        var info = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
        if (GetMonitorInfo(handle, ref info)) return new(info.rcMonitor.ToRect(), info.rcWork.ToRect(), (info.dwFlags & 1) != 0);
        var fallback = new NativeRect(0, 0, GetSystemMetrics(0), GetSystemMetrics(1));
        return new(fallback, fallback, true);
    }

    public static uint GetDpi(nint handle)
    {
        uint dpi = handle == 0 ? 0 : GetDpiForWindow(handle);
        return dpi == 0 ? 96u : dpi;
    }

    public static bool MoveNoActivate(nint handle, int x, int y)
    {
        return IsOwnWindow(handle) && SetWindowPos(handle, 0, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
    }

    public static bool SetTopmostNoActivate(nint handle, bool topmost)
    {
        return IsOwnWindow(handle) && SetWindowPos(handle, topmost ? new nint(-1) : new nint(-2), 0, 0, 0, 0,
            SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
    }

    public static bool ConfigurePetWindow(nint handle, bool clickThrough = false)
    {
        if (!IsOwnWindow(handle)) return false;
        long style = GetWindowLongPointer(handle, GWL_EXSTYLE).ToInt64();
        style = (style | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW) & ~WS_EX_APPWINDOW;
        style = clickThrough ? style | WS_EX_TRANSPARENT : style & ~WS_EX_TRANSPARENT;
        SetWindowLongPointer(handle, GWL_EXSTYLE, new nint(style));
        return SetWindowPos(handle, 0, 0, 0, 0, 0,
            SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
    }

    public static nint NoActivateWndProc(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == WM_MOUSEACTIVATE)
        {
            handled = true;
            return new nint(MA_NOACTIVATE);
        }
        return 0;
    }

    private static nint GetWindowLongPointer(nint hwnd, int index) => IntPtr.Size == 8 ? GetWindowLongPtr64(hwnd, index) : new nint(GetWindowLong32(hwnd, index));
    private static nint SetWindowLongPointer(nint hwnd, int index, nint value) => IntPtr.Size == 8 ? SetWindowLongPtr64(hwnd, index, value) : new nint(SetWindowLong32(hwnd, index, value.ToInt32()));

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct RECT
    {
        public int Left, Top, Right, Bottom;
        public readonly NativeRect ToRect() => new(Left, Top, Right, Bottom);
    }
    [StructLayout(LayoutKind.Sequential)] private struct MONITORINFO
    {
        public uint cbSize;
        public RECT rcMonitor, rcWork;
        public uint dwFlags;
    }
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetCursorPos(out POINT point);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern nint GetDesktopWindow();
    [DllImport("user32.dll")] private static extern nint GetShellWindow();
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint hwnd, uint flags);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint processId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetClassNameW")] private static extern int GetClassName(nint hwnd, StringBuilder className, int count);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindow(nint hwnd);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsZoomed(nint hwnd);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetWindowRect(nint hwnd, out RECT rect);
    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")] private static extern int DwmGetWindowAttributeRect(nint hwnd, int attribute, out RECT value, int size);
    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")] private static extern int DwmGetWindowAttributeInt(nint hwnd, int attribute, out int value, int size);
    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint hwnd, uint flags);
    [DllImport("user32.dll")] private static extern nint MonitorFromPoint(POINT point, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetMonitorInfoW")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetMonitorInfo(nint monitor, ref MONITORINFO info);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)] private static extern nint GetWindowLongPtr64(nint hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)] private static extern int GetWindowLong32(nint hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)] private static extern nint SetWindowLongPtr64(nint hwnd, int index, nint value);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)] private static extern int SetWindowLong32(nint hwnd, int index, int value);
}

/// <summary>
/// Reports keyboard activity, never keyboard content. The callback deliberately
/// does NOT dereference lParam/KBDLLHOOKSTRUCT, translate keys, store keycodes or
/// intercept input. A dedicated message thread prevents animation/UI work from
/// blocking the hook callback. Dispose removes the hook and stops that thread.
/// </summary>
public sealed class ActivityMonitor : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100, WM_SYSKEYDOWN = 0x0104;
    private const uint WM_QUIT = 0x0012;
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new(false);
    private readonly LowLevelKeyboardProc _callback;
    private nint _hook;
    private uint _threadId;
    private long _lastKeyboardTick;
    private long _keyboardEvents;
    private int _enabled = 1;
    private int _disposed;
    private volatile bool _available;
    private string _status = "正在连接键盘活动";

    public ActivityMonitor()
    {
        _callback = OnKeyboard;
        _thread = new Thread(RunMessageLoop) { IsBackground = true, Name = "DeskMe input activity" };
        _thread.Start();
        _ready.Wait(TimeSpan.FromSeconds(2));
    }

    public bool Available => _available && Volatile.Read(ref _disposed) == 0;
    public bool Enabled
    {
        get => Volatile.Read(ref _enabled) != 0;
        set => Volatile.Write(ref _enabled, value ? 1 : 0);
    }
    public string Status => Volatile.Read(ref _status);
    public long LastKeyboardTick => Interlocked.Read(ref _lastKeyboardTick);
    public long KeyboardEvents => Interlocked.Read(ref _keyboardEvents);
    public double KeyboardIdleSeconds => LastKeyboardTick == 0 ? double.PositiveInfinity : Math.Max(0, Environment.TickCount64 - LastKeyboardTick) / 1000d;
    public double IdleSeconds
    {
        get
        {
            var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
            if (!GetLastInputInfo(ref info)) return 0;
            // Both inputs are 32-bit ticks; unsigned subtraction handles wrap.
            uint elapsed = unchecked((uint)Environment.TickCount64 - info.dwTime);
            return elapsed / 1000d;
        }
    }

    private void RunMessageLoop()
    {
        try
        {
            _threadId = GetCurrentThreadId();
            // Create this thread's message queue before Dispose can post WM_QUIT.
            PeekMessage(out _, 0, 0, 0, 0);
            _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _callback, GetModuleHandle(null), 0);
            _available = _hook != 0;
            Volatile.Write(ref _status, _available ? "键盘活动已连接" : "键盘活动不可用（" + Marshal.GetLastWin32Error() + "）");
            _ready.Set();
            if (!_available) return;
            while (Volatile.Read(ref _disposed) == 0 && GetMessage(out MSG message, 0, 0, 0) > 0)
            {
                TranslateMessage(ref message);
                DispatchMessage(ref message);
            }
        }
        catch (Exception ex)
        {
            Volatile.Write(ref _status, "键盘活动不可用（" + ex.GetType().Name + "）");
        }
        finally
        {
            _available = false;
            if (_hook != 0) { UnhookWindowsHookEx(_hook); _hook = 0; }
            _ready.Set();
        }
    }

    private nint OnKeyboard(int code, nint message, nint data)
    {
        if (code >= 0 && Volatile.Read(ref _disposed) == 0 && Volatile.Read(ref _enabled) != 0
            && (message == WM_KEYDOWN || message == WM_SYSKEYDOWN))
        {
            Interlocked.Exchange(ref _lastKeyboardTick, Environment.TickCount64);
            Interlocked.Increment(ref _keyboardEvents);
        }
        return CallNextHookEx(0, code, message, data);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        if (_threadId != 0) PostThreadMessage(_threadId, WM_QUIT, 0, 0);
        if (Thread.CurrentThread != _thread) _thread.Join(TimeSpan.FromSeconds(1));
        Volatile.Write(ref _status, "键盘活动已断开");
        // Do not dispose _ready while a slow-starting native thread may Set it.
        GC.SuppressFinalize(this);
    }

    private delegate nint LowLevelKeyboardProc(int code, nint wParam, nint lParam);
    [StructLayout(LayoutKind.Sequential)] private struct LASTINPUTINFO { public uint cbSize, dwTime; }
    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct MSG
    {
        public nint hwnd;
        public uint message;
        public nuint wParam;
        public nint lParam;
        public uint time;
        public POINT point;
        public uint lPrivate;
    }
    [DllImport("user32.dll", SetLastError = true, EntryPoint = "SetWindowsHookExW")] private static extern nint SetWindowsHookEx(int id, LowLevelKeyboardProc callback, nint module, uint threadId);
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] private static extern nint CallNextHookEx(nint hook, int code, nint wParam, nint lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetModuleHandleW")] private static extern nint GetModuleHandle(string? name);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll", EntryPoint = "GetMessageW")] private static extern int GetMessage(out MSG message, nint hwnd, uint min, uint max);
    [DllImport("user32.dll", EntryPoint = "PeekMessageW")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool PeekMessage(out MSG message, nint hwnd, uint min, uint max, uint flags);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool TranslateMessage(ref MSG message);
    [DllImport("user32.dll", EntryPoint = "DispatchMessageW")] private static extern nint DispatchMessage(ref MSG message);
    [DllImport("user32.dll", EntryPoint = "PostThreadMessageW", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool PostThreadMessage(uint threadId, uint message, nuint wParam, nint lParam);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetLastInputInfo(ref LASTINPUTINFO info);
}

/// <summary>
/// Read-only Windows SMTC playback state. No media title, artist, artwork, source
/// app identity, timeline or controls are accessed. Players without a Windows
/// media session cannot be detected by this API; silence is not treated as pause.
/// </summary>
public sealed class MediaMonitor : IDisposable
{
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private readonly SemaphoreSlim _initialization = new(1, 1);
    private bool _disposed;
    public bool Available { get; private set; }
    public bool IsPlaying { get; private set; }
    public int SessionCount { get; private set; }
    public string Status { get; private set; } = "播放器联动尚未连接";

    public async Task InitializeAsync()
    {
        if (_disposed) return;
        await _initialization.WaitAsync();
        try
        {
            if (_disposed) return;
            if (_manager == null)
                _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            if (_disposed) { _manager = null; return; }
            Available = _manager != null;
            Poll();
        }
        catch (Exception ex)
        {
            Available = false;
            IsPlaying = false;
            SessionCount = 0;
            Status = "播放器联动不可用（" + ex.GetType().Name + "）";
        }
        finally { _initialization.Release(); }
    }

    public void Poll()
    {
        if (_disposed || _manager == null) return;
        try
        {
            bool playing = false;
            int readable = 0;
            var sessions = _manager.GetSessions();
            SessionCount = sessions.Count;
            foreach (var session in sessions)
            {
                try
                {
                    var info = session.GetPlaybackInfo();
                    if (info == null) continue;
                    readable++;
                    if (info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                        playing = true;
                }
                catch (COMException) { /* A session can disappear between queries. */ }
                catch (InvalidOperationException) { }
            }
            IsPlaying = playing;
            Available = true;
            Status = playing ? "检测到媒体正在播放"
                : SessionCount == 0 ? "已连接，暂无 Windows 媒体会话"
                : readable == 0 ? "媒体会话正在刷新" : "媒体已暂停或停止";
        }
        catch (Exception ex)
        {
            Available = false;
            IsPlaying = false;
            SessionCount = 0;
            Status = "播放器状态暂不可用（" + ex.GetType().Name + "）";
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _manager = null;
        Available = false;
        IsPlaying = false;
        SessionCount = 0;
        Status = "播放器联动已断开";
        // No session event subscriptions or unmanaged handles are retained.
        GC.SuppressFinalize(this);
    }
}
