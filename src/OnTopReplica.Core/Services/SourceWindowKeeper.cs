using OnTopReplica.Core.Native;

namespace OnTopReplica.Core.Services;

/// <summary>Abstraction over the Win32 manipulations needed to keep a minimized/occluded source window compositing.</summary>
public interface ISourceManipulator {
    bool IsMinimized(IntPtr h);
    bool IsAlive(IntPtr h);
    bool IsOccluded(IntPtr h) => false;
    bool IsForegroundActive(IntPtr h) => false;
    bool TryActivate(IntPtr h) => false;
    /// <summary>True when most of the window is on a visible monitor (safe to cache as restore rect).</summary>
    bool IsMostlyOnScreen(IntPtr h) {
        var r = GetRect(h); var mon = WindowApi.MonitorRectForWindow(h);
        if (mon.Width <= 0) return r.X > -30000 && r.Width > 100;
        int ix = Math.Max(0, Math.Min(r.Right, mon.Right) - Math.Max(r.X, mon.X));
        int iy = Math.Max(0, Math.Min(r.Bottom, mon.Bottom) - Math.Max(r.Y, mon.Y));
        return (long)ix * iy > (long)r.Width * r.Height / 2;
    }
    void Unminimize(IntPtr h) { }
    WindowRect GetRect(IntPtr h);
    void RestoreAndHideOffscreen(IntPtr h, WindowRect original);
    /// <summary>As <see cref="RestoreAndHideOffscreen(IntPtr, WindowRect)"/>, but keeps the visible
    /// sliver out of <paramref name="avoid"/> (the clone window's rect).</summary>
    void RestoreAndHideOffscreen(IntPtr h, WindowRect original, WindowRect avoid) => RestoreAndHideOffscreen(h, original);
    void RestoreOriginal(IntPtr h, WindowRect original);
}

public sealed class Win32SourceManipulator : ISourceManipulator {
    // Keep original extended style per window so Release restores exactly what was there.
    readonly Dictionary<IntPtr, int> _styles = new();

    public bool IsMinimized(IntPtr h) => WindowApi.IsIconic(h);
    public bool IsAlive(IntPtr h) => h != IntPtr.Zero && WindowApi.IsWindow(h);
    public bool IsOccluded(IntPtr h) {
        // Cloaked (other virtual desktop) windows composite nothing, whatever the class.
        if (WindowApi.IsCloaked(h)) return true;
        // NOTE: Mozilla windows were exempted here on the assumption Gecko keeps rendering when
        // occluded. User logs (LibreWolf clone freezing after Alt-Tab with no park ever logged)
        // disprove that for video — Gecko throttles too. No class exemption.
        return WindowApi.IsFullyOccluded(h);
    }
    public bool IsForegroundActive(IntPtr h) {
        var fg = WindowApi.GetForegroundWindow();
        return fg != IntPtr.Zero && WindowApi.GetAncestor(fg, WindowApi.GA_ROOT) == WindowApi.GetAncestor(h, WindowApi.GA_ROOT);
    }
    public bool TryActivate(IntPtr h) => WindowApi.SetForegroundWindow(h);
    public void Unminimize(IntPtr h) => WindowApi.ShowWindow(h, WindowApi.SW_RESTORE);
    public WindowRect GetRect(IntPtr h) => WindowApi.RectOf(h);

    public void RestoreAndHideOffscreen(IntPtr h, WindowRect original) => RestoreAndHideOffscreen(h, original, default);

    public void RestoreAndHideOffscreen(IntPtr h, WindowRect original, WindowRect avoid) {
        WindowApi.ShowWindow(h, WindowApi.SW_RESTORE);
        // Park by RESIZING the source to a small, fully on-screen TOPMOST window in a work-area
        // corner (avoiding the clone). Browsers' occlusion trackers (Gecko WinWindowOcclusionTracker,
        // Chromium) mark a window occluded only when covering windows above it in z-order subtract
        // its whole rect; a fully on-screen topmost rect cannot be subtracted by the maximized/
        // fullscreen app below it, so the source stays "visible" and keeps producing frames.
        // (Earlier sliver parking failed: rect mostly off-screen + WS_EX_TOOLWINDOW restyle.)
        // Do NOT restyle WS_EX_TOOLWINDOW: trackers filter tool windows out as occluders, and the
        // source must remain a qualifying visible window itself. Styles are left untouched.
        var mon = WindowApi.MonitorWorkRectForWindow(h);
        if (mon.Width <= 0) mon = WindowApi.MonitorRectForWindow(h);
        // Large, not small: empirically a small parked window stays frozen (player/Gecko
        // does not resume frame production), while a large fully-on-screen topmost window does.
        int w = Math.Min(1280, original.Width > 0 ? original.Width : 1280);
        int hh = original.Width > 0 && original.Height > 0 ? Math.Max(1, (int)Math.Round(w * (double)original.Height / original.Width)) : 270;
        var (x, y) = Geometry.ParkingRect(mon, w, hh, avoid);
        WindowApi.SetWindowPos(h, WindowApi.HWND_TOPMOST, x, y, w, hh,
            WindowApi.SWP_NOACTIVATE | WindowApi.SWP_FRAMECHANGED | WindowApi.SWP_SHOWWINDOW);
    }

    public void RestoreOriginal(IntPtr h, WindowRect original) {
        if (!IsAlive(h)) { _styles.Remove(h); return; }
        if (_styles.TryGetValue(h, out int ex)) { WindowApi.SetWindowLong(h, WindowApi.GWL_EXSTYLE, ex); _styles.Remove(h); }
        WindowApi.SetLayeredWindowAttributes(h, 0, 255, WindowApi.LWA_ALPHA);
        // HWND_NOTOPMOST (and no SWP_NOZORDER): undo the topmost parking.
        WindowApi.SetWindowPos(h, WindowApi.HWND_NOTOPMOST, original.X, original.Y, original.Width, original.Height,
            WindowApi.SWP_NOACTIVATE | WindowApi.SWP_FRAMECHANGED | WindowApi.SWP_SHOWWINDOW);
        WindowApi.ShowWindow(h, WindowApi.SW_SHOW);
    }
}

/// <summary>
/// State machine (testable via <see cref="ISourceManipulator"/>): when the source is minimized or fully
/// occluded (browsers then stop producing frames and the DWM thumbnail freezes), resize it to a small
/// fully-on-screen topmost window so rendering continues. Restores on foreground activation/disable/retarget/exit.
/// Limitation: elevated (high-integrity) windows may refuse style/position changes; Chromium's occlusion
/// throttling may still pause in some cases. A WinEvent hook gives instant reaction on minimize; a slow
/// poll is kept as a safety net (and drives occlusion detection).
/// </summary>
public sealed class SourceWindowKeeper : IDisposable {
    readonly ISourceManipulator _m;
    readonly Func<IntPtr?> _getSource;
    readonly Func<IntPtr?>? _foregroundTarget;
    readonly object _gate = new();
    readonly System.Threading.Timer? _poll;
    readonly WindowApi.WinEventProc _hookProc;
    IntPtr _hook;
    IntPtr _kept;
    WindowRect _original;
    IntPtr _cacheSource;
    WindowRect _lastVisibleRect;
    bool _hasVisibleRect;
    bool _seenVisible;
    DateTime _keptAtUtc;
    bool _disposed;

    public bool Enabled { get; set; }
    public bool IsKeepingAlive => _kept != IntPtr.Zero;
    public Action<string>? Log;
    public event Action<Exception>? Error;
    /// <summary>Raised after parking (for crash-orphan recovery state persistence).</summary>
    public event Action<IntPtr, WindowRect>? Parked;
    public event Action<IntPtr>? KeeperReleased;

    public SourceWindowKeeper(Func<IntPtr?> getSource, ISourceManipulator? manip = null, bool poll = true, Func<IntPtr?>? foregroundTarget = null) {
        _getSource = getSource; _m = manip ?? new Win32SourceManipulator(); _foregroundTarget = foregroundTarget;
        _hookProc = OnWinEvent;
        _hook = WindowApi.SetWinEventHook(WindowApi.EVENT_SYSTEM_MINIMIZESTART, WindowApi.EVENT_SYSTEM_MINIMIZEEND,
            IntPtr.Zero, _hookProc, 0, 0, WindowApi.WINEVENT_OUTOFCONTEXT);
        if (poll) _poll = new System.Threading.Timer(_ => Poll(), null, 500, 500);
    }

    void OnWinEvent(IntPtr hook, uint ev, IntPtr hwnd, int a, int b, uint c, uint d) {
        try {
            var src = _getSource();
            if (src is null || hwnd != src.Value) return;
            if (ev == WindowApi.EVENT_SYSTEM_MINIMIZESTART) TryKeep(src.Value);
            else if (ev == WindowApi.EVENT_OBJECT_DESTROY) Release();
        } catch (Exception ex) { Error?.Invoke(ex); }
    }

    public void Poll() {
        if (_disposed || !Enabled) return;
        lock (_gate) PollLocked();
    }

    void PollLocked() {
        try {
            var src = _getSource(); if (src is null) { Release(); return; }
            var h = src.Value;
            if (!_m.IsAlive(h)) { Release(); return; }
            if (_cacheSource != h) { _cacheSource = h; _hasVisibleRect = false; _seenVisible = false; }
            if (_kept == h) {
                // User switched back to the source window: put it back where it was.
                // Time guard avoids the keep-time race (foreground still reports the
                // source for a few ms after parking on minimize).
                if (_m.IsForegroundActive(h) && DateTime.UtcNow - _keptAtUtc > TimeSpan.FromSeconds(2)) { Log?.Invoke("keeper: foreground reacquired, restoring source"); Release(); }
                return;
            }
            bool minimized = _m.IsMinimized(h);
            bool occluded = !minimized && _m.IsOccluded(h);
            if (!minimized && _m.IsMostlyOnScreen(h)) {
                // Cache the real rect even when covered (it's still the restore target);
                // minimized/iconic and parked-sliver rects are excluded by IsMostlyOnScreen.
                var r = _m.GetRect(h);
                if (r.Width > 100 && r.Height > 50 && r.X > -30000 && r.Y > -30000) { _lastVisibleRect = r; _hasVisibleRect = true; }
                if (!occluded) _seenVisible = true;
            }
            // Minimized: always keep alive. Occluded: only after we've actually seen it
            // visible since cloning (don't yank a window the user cloned in the background).
            // Merely unfocused-but-visible windows are left untouched (matches original app).
            if (minimized || (occluded && _seenVisible)) TryKeep(h);
        } catch (Exception ex) { Error?.Invoke(ex); }
    }

    public void TryKeep(IntPtr h) {
        lock (_gate) TryKeepLocked(h);
    }

    void TryKeepLocked(IntPtr h) {
        if (!Enabled || _kept == h || !_m.IsAlive(h)) return;
        _original = _hasVisibleRect && _cacheSource == h ? _lastVisibleRect : _m.GetRect(h);
        // An iconic rect (-32000,-32000, small size) is never a usable restore target: parking with
        // it as _original (seen in logs) restored the window off-screen afterwards.
        static bool Usable(WindowRect r) => r.Width > 100 && r.Height > 50 && r.X > -30000 && r.Y > -30000;
        if (!Usable(_original) || !_m.IsMostlyOnScreen(h)) {
            // No usable rect cached (e.g. cloned while minimized): un-minimize first
            // so Windows gives us the real restored size instead of the iconic rect.
            // Restore is async — if the rect is still iconic, bail; the poll retries while minimized.
            _m.Unminimize(h);
            var r = _m.GetRect(h);
            if (Usable(r) && _m.IsMostlyOnScreen(h)) _original = r;
            else { Log?.Invoke($"keeper: not parking 0x{h.ToInt64():X}, window not on-screen (rect={r})"); return; }
        }
        if (_original.Width <= 0) _original = new WindowRect(0, 0, 800, 600);
        Log?.Invoke($"keeper: parking source (minimized={_m.IsMinimized(h)} occluded={_m.IsOccluded(h)}) small-topmost,orig={_original}");
        // Keep the sliver out from under the (topmost) clone window, or it is occluded again.
        WindowRect avoid = default;
        if (_foregroundTarget?.Invoke() is { } ct0 && ct0 != IntPtr.Zero && ct0 != h) avoid = _m.GetRect(ct0);
        _m.RestoreAndHideOffscreen(h, _original, avoid);
        _kept = h; _keptAtUtc = DateTime.UtcNow;
        // Un-minimizing re-activates the source; move focus to the clone so the
        // foreground-release path doesn't immediately undo the park. Only when the source
        // currently holds focus — never steal focus from the app the user Alt-Tabbed to.
        if (_m.IsForegroundActive(h) && _foregroundTarget?.Invoke() is { } ct && ct != IntPtr.Zero && ct != h) _m.TryActivate(ct);
        Parked?.Invoke(h, _original);
    }

    /// <summary>Restore the source window to its pre-keep position/styles (on disable, retarget, or exit).</summary>
    public void Release() {
        lock (_gate) {
            if (_kept == IntPtr.Zero) return;
            var h = _kept;
            try { _m.RestoreOriginal(h, _original); } catch (Exception ex) { Error?.Invoke(ex); }
            _kept = IntPtr.Zero;
            KeeperReleased?.Invoke(h);
        }
    }

    public void Dispose() {
        _disposed = true; _poll?.Dispose(); Release();
        if (_hook != IntPtr.Zero) WindowApi.UnhookWinEvent(_hook);
    }
}
