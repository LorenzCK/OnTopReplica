using System.Runtime.InteropServices;
using System.Text;

namespace OnTopReplica.Core.Native;

public readonly record struct WindowRect(int X, int Y, int Width, int Height) {
    public int Right => X + Width; public int Bottom => Y + Height;
}

public sealed record WindowInfo(long Hwnd, string Title, string ClassName, bool IsMinimized, WindowRect Rect) {
    public IntPtr Handle => (IntPtr)Hwnd;
}

public static class WindowApi {
    public delegate bool EnumProc(IntPtr h, IntPtr l);
    public delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint ms);

    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
    [DllImport("user32.dll", EntryPoint = "GetWindowTextW", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RectNative r);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] public static extern int GetWindowLong(IntPtr h, int idx);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] public static extern int SetWindowLong(IntPtr h, int idx, int val);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll", EntryPoint = "ClientToScreen")] public static extern bool ClientToScreen(IntPtr h, ref PointNative p);
    [DllImport("user32.dll", EntryPoint = "GetCursorPos")] public static extern bool GetCursorPos(out PointNative p);
    [DllImport("user32.dll", EntryPoint = "PostMessageW")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);

    [StructLayout(LayoutKind.Sequential)] public struct PointNative { public int X, Y; public PointNative(int x, int y) { X = x; Y = y; } }

    [DllImport("user32.dll", EntryPoint = "WindowFromPoint")] public static extern IntPtr WindowFromPoint(PointNative pt);
    [DllImport("user32.dll", EntryPoint = "GetAncestor")] public static extern IntPtr GetAncestor(IntPtr h, uint flags);
    public const uint GA_ROOT = 2;

    /// <summary>True when no sample point of the window hits the window (or a descendant): fully covered.</summary>
    public static bool IsFullyOccluded(IntPtr h) {
        var r = RectOf(h);
        if (r.Width <= 0 || r.Height <= 0) return false;
        var root = GetAncestor(h, GA_ROOT);
        foreach (var (fx, fy) in new[] { (0.5, 0.5), (0.08, 0.08), (0.92, 0.08), (0.08, 0.92), (0.92, 0.92) }) {
            int x = r.X + (int)(r.Width * fx), y = r.Y + (int)(r.Height * fy);
            var top = WindowFromPoint(new PointNative(x, y));
            if (top != IntPtr.Zero && GetAncestor(top, GA_ROOT) == root) return false;
        }
        return true;
    }

    [DllImport("user32.dll", EntryPoint = "ChildWindowFromPointEx")] public static extern IntPtr ChildWindowFromPointEx(IntPtr parent, PointNative pt, uint flags);
    [DllImport("user32.dll", EntryPoint = "ScreenToClient")] public static extern bool ScreenToClient(IntPtr h, ref PointNative p);
    public const uint CWP_ALL = 0x0000, CWP_SKIPINVISIBLE = 0x0001, CWP_SKIPDISABLED = 0x0002, CWP_SKIPTRANSPARENT = 0x0004;

    /// <summary>Screen (physical) origin of a window's client area.</summary>
    public static (int X, int Y) ClientScreenOrigin(IntPtr h) {
        var p = new PointNative(0, 0);
        return ClientToScreen(h, ref p) ? (p.X, p.Y) : (RectOf(h).X, RectOf(h).Y);
    }
    [DllImport("user32.dll", EntryPoint = "SetWinEventHook")] public static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEventProc cb, uint pid, uint tid, uint flags);
    [DllImport("user32.dll")] public static extern bool UnhookWinEvent(IntPtr h);

    public const int GWL_EXSTYLE = -20;
    public const int WS_EX_LAYERED = 0x00080000;
    public const int WS_EX_TRANSPARENT = 0x00000020;
    public const int WS_EX_TOOLWINDOW = 0x00000080;
    public const int WS_EX_APPWINDOW = 0x00040000;
    public static readonly IntPtr HWND_TOPMOST = new(-1);
    public static readonly IntPtr HWND_NOTOPMOST = new(-2);
    public const int SW_RESTORE = 9, SW_SHOW = 5;
    public const uint SWP_NOSIZE = 0x0001, SWP_NOMOVE = 0x0002, SWP_NOZORDER = 0x0004,
        SWP_NOACTIVATE = 0x0010, SWP_FRAMECHANGED = 0x0020, SWP_SHOWWINDOW = 0x0040;
    public const uint LWA_ALPHA = 0x00000002;
    public const uint EVENT_SYSTEM_MINIMIZESTART = 0x0016;
    public const uint EVENT_SYSTEM_MINIMIZEEND = 0x0017;
    public const uint EVENT_OBJECT_DESTROY = 0x8001;
    public const uint WINEVENT_OUTOFCONTEXT = 0;

    public static string Text(IntPtr h) { var b = new StringBuilder(512); return GetWindowText(h, b, 512) > 0 ? b.ToString() : ""; }
    public static string Class(IntPtr h) { var b = new StringBuilder(256); return GetClassName(h, b, 256) > 0 ? b.ToString() : ""; }

    public static WindowRect RectOf(IntPtr h) =>
        GetWindowRect(h, out var r) ? new(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top) : new(0, 0, 0, 0);

    // --- physical-pixel monitor geometry (immune to WinForms DPI coordinate scaling) ---
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct MonitorInfoEx {
        public int CbSize; public RectNative RcMonitor; public RectNative RcWork; public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
    }
    [DllImport("user32.dll")] public static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetMonitorInfoW")] public static extern bool GetMonitorInfo(IntPtr hMon, ref MonitorInfoEx info);
    public const uint MONITOR_DEFAULTTONEAREST = 2;

    /// <summary>Full monitor rectangle (including taskbar area) in physical pixels, for the monitor showing <paramref name="h"/>.</summary>
    public static WindowRect MonitorRectForWindow(IntPtr h) {
        var mon = MonitorFromWindow(h, MONITOR_DEFAULTTONEAREST);
        var info = new MonitorInfoEx { CbSize = Marshal.SizeOf<MonitorInfoEx>() };
        if (mon == IntPtr.Zero || !GetMonitorInfo(mon, ref info)) return new WindowRect(0, 0, 0, 0);
        var r = info.RcMonitor;
        return new WindowRect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
    }

    /// <summary>Monitor work area (excludes taskbar) in physical pixels, for the monitor showing <paramref name="h"/>.</summary>
    public static WindowRect MonitorWorkRectForWindow(IntPtr h) {
        var mon = MonitorFromWindow(h, MONITOR_DEFAULTTONEAREST);
        var info = new MonitorInfoEx { CbSize = Marshal.SizeOf<MonitorInfoEx>() };
        if (mon == IntPtr.Zero || !GetMonitorInfo(mon, ref info)) return new WindowRect(0, 0, 0, 0);
        var r = info.RcWork;
        return new WindowRect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
    }

    const uint DWMWA_CLOAKED = 14;
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, uint attr, out uint value, int cb);

    /// <summary>True when DWM has cloaked the window (e.g. it lives on another virtual desktop):
    /// nothing is composited, so browsers produce no new frames for it.</summary>
    public static bool IsCloaked(IntPtr h) =>
        DwmGetWindowAttribute(h, DWMWA_CLOAKED, out uint v, Marshal.SizeOf<uint>()) == 0 && v != 0;

    /// <summary>Move a window to physical coordinates, preserving size (no DPI-unit translation, no show/activate).</summary>
    public static void SetWindowPosPhysical(IntPtr h, int x, int y) =>
        SetWindowPos(h, new IntPtr(-1 /*HWND_TOPMOST*/), x, y, 0, 0, SWP_NOACTIVATE | SWP_NOSIZE);

    [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out RectNative r);
    public static WindowRect ClientRectOf(IntPtr h) =>
        GetClientRect(h, out var r) ? new(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top) : new(0, 0, 0, 0);

    public static IReadOnlyList<WindowInfo> TopLevelWindows() {
        var list = new List<WindowInfo>();
        EnumWindows((h, _) => {
            if (!IsWindowVisible(h)) return true;
            if ((GetWindowLong(h, GWL_EXSTYLE) & WS_EX_TOOLWINDOW) != 0) return true;
            var t = Text(h); if (string.IsNullOrWhiteSpace(t)) return true;
            list.Add(new WindowInfo(h.ToInt64(), t, Class(h), IsIconic(h), RectOf(h)));
            return true;
        }, IntPtr.Zero);
        return list.OrderBy(w => w.Title, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static WindowInfo? ByTitleAndClass(string title, string cls) =>
        TopLevelWindows().FirstOrDefault(w =>
            string.Equals(w.Title, title, StringComparison.OrdinalIgnoreCase) &&
            (string.IsNullOrEmpty(cls) || string.Equals(w.ClassName, cls, StringComparison.OrdinalIgnoreCase)));
}
