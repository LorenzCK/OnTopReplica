using System.ComponentModel;
using System.Runtime.InteropServices;
using OnTopReplica.Core.Models;
using OnTopReplica.Core.Native;
using OnTopReplica.Core.Services;

namespace OnTopReplica.App;

sealed class MainForm : Form {
    readonly SettingsStore _store = new();
    readonly SimpleLog _log = new();
    readonly AppSettings _settings;
    readonly DwmThumbnailManager _thumb = new();
    // NOTE: intentionally no child panel covering the client area. The DWM thumbnail is drawn
    // into this form's surface; an opaque dock-filled child panel paints over it (black clone).
    readonly Label _empty = new() { Dock = DockStyle.Fill, ForeColor = Color.White, TextAlign = ContentAlignment.MiddleCenter, Text = "Right-click → Select a window to clone" };
    readonly NotifyIcon _tray = new();
    readonly ContextMenuStrip _menu = new();
    readonly ContextMenuStrip _trayMenu = new();
    readonly System.Windows.Forms.Timer _thumbTimer = new() { Interval = 120 };
    ToolStripMenuItem _miClickThrough = null!, _miCloseToTray = null!, _miFullscreen = null!, _miBorderless = null!, _miRemember = null!, _miRestoreSize = null!, _miAspect = null!;
    (int W, int H) _lastSrcSize;
    ToolStripMenuItem _miClickForwarding = null!, _miGroupSwitch = null!;
    readonly CliOptions? _cli;
    SnapCorner? _positionLock;
    bool _applyingLock;
    double _baseOpacity = 1.0;
    readonly List<(WindowInfo W, DateTime LastUsed)> _group = new();
    IntPtr _lastForeground;
    bool _fullscreen;
    enum DragMode { None, Move, Resize }
    DragMode _dragMode;
    Point _dragStartCursor;
    WindowRect _dragStartRect;
    IntPtr _source;
    string _sourceTitle = "", _sourceClass = "";
    (int X, int Y, int W, int H)? _crop;
    (int X, int Y, int W, int H) _fitted;
    bool _exit, _cropMode, _drawing;
    Point _drawStart, _drawNow;
    const int HK_TOGGLE = 1, HK_CLONE = 2, HK_CLICK = 3;
    const int WM_HOTKEY = 0x0312;

    [DllImport("user32.dll", SetLastError = true)] static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
    [DllImport("user32.dll", SetLastError = true)] static extern bool UnregisterHotKey(IntPtr h, int id);
    const int GWL_EXSTYLE2 = -20;

    public MainForm(CliOptions? cli = null) {
        _cli = cli;
        _settings = _store.Load();
        Text = "OnTopReplica";
        try { var ip = Path.Combine(AppContext.BaseDirectory, "icon.ico"); if (File.Exists(ip)) Icon = new Icon(ip); } catch { /* keep default */ }
        StartPosition = FormStartPosition.Manual;
        var s = _settings.LastScene;
        if (_settings.RestoreSizeAndPosition) {
            Location = new Point(s.WindowX, s.WindowY); Size = new Size(Math.Max(200, s.WindowWidth), Math.Max(120, s.WindowHeight));
        } else { Location = new Point(80, 80); Size = new Size(640, 400); }
        if (Enum.TryParse<SnapCorner>(s.PositionLock, out var lockPos)) _positionLock = lockPos;
        // keep on screen if the saved monitor is gone
        var scr = Screen.FromPoint(Location);
        if (!scr.WorkingArea.Contains(Location)) Location = scr.WorkingArea.Location;
        TopMost = true; BackColor = Color.Black; ControlBox = false; // matches original form
        _settings.Borderless = s.Borderless;
        _settings.KeepAspectRatio = s.KeepAspectRatio;
        // Like the original app (SizableToolWindow): a tool window. Browsers' occlusion trackers
        // (Gecko WinWindowOcclusionTracker, Chromium) ignore WS_EX_TOOLWINDOW windows as occluders
        // and don't hook their process for move events — a normal app-window clone above the game
        // triggers occlusion recalculation and the source (e.g. LibreWolf under a fullscreen game)
        // gets marked occluded and stops producing frames.
        FormBorderStyle = s.Borderless ? FormBorderStyle.None : FormBorderStyle.SizableToolWindow;
        ShowInTaskbar = false;
        Opacity = Math.Clamp(s.Opacity, 0.1, 1.0);
        _crop = s.HasCrop ? (s.CropX!.Value, s.CropY!.Value, s.CropWidth!.Value, s.CropHeight!.Value) : null;

        Controls.Add(_empty);
        MouseDown += HostMouseDown; MouseMove += HostMouseMove; MouseUp += HostMouseUp;
        Paint += HostPaint;
        BuildMenus();
        // No source manipulation (matches original app): plain DWM thumbnail only.
        // One-time recovery for windows parked by older keeper builds.
        RestoreOrphanedParkedWindow();
        // Re-applying the thumbnail on a slow tick matters: right after registering, DWM may not
        // report a source size yet, and the source may be resized while we clone it. Without this
        // retry the clone stays black until the user happens to resize/move our window.
        _baseOpacity = Opacity;
        _thumbTimer.Tick += (_, _) => {
            if (_source != IntPtr.Zero && !WindowApi.IsWindow(_source)) ClearSource();
            else if (_source != IntPtr.Zero) {
                // Like the original app: only re-apply thumbnail properties when the source
                // size changed (plus on resize/move/SetSource) — not on a polling timer.
                var sz = _thumb.SourceSize;
                if (sz.W > 0 && sz != _lastSrcSize) { _lastSrcSize = sz; UpdateThumbnail(); RefreshAspectRatio(); }
            }
            PollGroupSwitch();
            PollClickThroughHover();
        };
        _thumbTimer.Start();
        Shown += (_, _) => {
            RegisterHotKeys();
            TryRestoreLast();
            ApplyClickThrough(s.ClickThrough, silent: true);
            if (_positionLock is { } lp) QuickPosition(lp);
            ApplyCli();
        };
        DpiChanged += (_, _) => UpdateThumbnail();
    }

    string KeeperStatePath() => Path.Combine(_store.DirectoryPath, "keeper-parked.json");

    /// <summary>If a previous instance was killed while a source was parked, put that window back.</summary>
    void RestoreOrphanedParkedWindow() {
        try {
            string p = KeeperStatePath();
            if (!File.Exists(p)) return;
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(p));
            var root = doc.RootElement;
            var h = (IntPtr)root.GetProperty("Hwnd").GetInt64();
            File.Delete(p);
            if (h == IntPtr.Zero || !WindowApi.IsWindow(h)) return;
            int ex = root.GetProperty("ExStyle").GetInt32();
            WindowApi.SetWindowLong(h, WindowApi.GWL_EXSTYLE, ex);
            WindowApi.SetLayeredWindowAttributes(h, 0, 255, WindowApi.LWA_ALPHA);
            WindowApi.SetWindowPos(h, WindowApi.HWND_NOTOPMOST,
                root.GetProperty("X").GetInt32(), root.GetProperty("Y").GetInt32(),
                root.GetProperty("W").GetInt32(), root.GetProperty("H").GetInt32(),
                WindowApi.SWP_NOACTIVATE | WindowApi.SWP_FRAMECHANGED | WindowApi.SWP_SHOWWINDOW);
            _log.Write($"keeper: restored orphaned parked window 0x{h.ToInt64():X}");
        } catch (Exception ex) { _log.WriteException("RestoreOrphanedParkedWindow", ex); }
    }

    // ---------- menus ----------
    void BuildMenus() {
        // Set renderers BEFORE adding items: dropdown strips capture the renderer's
        // color table when created, so assigning afterwards leaves them unthemed.
        _menu.Renderer = Theme.MenuRenderer;
        _trayMenu.Renderer = Theme.MenuRenderer;
        ToolStripMenuItem M(string t, Action? a = null, bool check = false) {
            var mi = new ToolStripMenuItem(t) { CheckOnClick = check };
            if (a is not null) mi.Click += (_, _) => a();
            return mi;
        }
        var scenes = new ToolStripMenuItem("Scenes");
        scenes.DropDownOpening += (_, _) => RebuildScenesMenu(scenes);
        _miClickThrough = M("Click-through", () => ApplyClickThrough(_miClickThrough.Checked), check: true);

        _miCloseToTray = M("Close button hides to tray", () => { _settings.CloseToTray = _miCloseToTray.Checked; Save(); }, check: true);
        _miCloseToTray.Checked = _settings.CloseToTray;
        _miFullscreen = M("Fullscreen / windowed", ToggleFullscreen, check: true);
        _miBorderless = M("Borderless", () => ApplyBorderless(_miBorderless.Checked), check: true);
        _miBorderless.Checked = _settings.Borderless;
        _miAspect = M("Keep aspect ratio", () => { _settings.KeepAspectRatio = _miAspect.Checked; RefreshAspectRatio(); Save(); }, check: true);
        _miAspect.Checked = _settings.KeepAspectRatio;
        _miRemember = M("Remember last cloned window", () => { _settings.RememberLastWindow = _miRemember.Checked; Save(); }, check: true);
        _miRemember.Checked = _settings.RememberLastWindow;
        _miRestoreSize = M("Restore position and size", () => { _settings.RestoreSizeAndPosition = _miRestoreSize.Checked; Save(); }, check: true);
        _miRestoreSize.Checked = _settings.RestoreSizeAndPosition;
        _miClickForwarding = M("Click forwarding", () => { _settings.LastScene.ClickForwarding = _miClickForwarding.Checked; Save(); }, check: true);
        _miClickForwarding.Checked = _settings.LastScene.ClickForwarding;
        _miGroupSwitch = M("Group switch mode…", OpenGroupSwitch, check: true);
        var windowList = new ToolStripMenuItem("Window list");
        windowList.DropDownOpening += (_, _) => RebuildWindowListMenu(windowList);
        _menu.Items.AddRange(new ToolStripItem[] {
            M("Select a window…", PickWindow),
            M("Clone foreground window", CloneForeground),
            new ToolStripSeparator(),
            QuickPositionMenu(M),
            M("Crop region (drag on clone)…", () => { _cropMode = true; Cursor = Cursors.Cross; }),
            M("Clear crop", () => { _crop = null; _cropMode = false; UpdateThumbnail(); RefreshAspectRatio(); }),
            new ToolStripSeparator(),
            OpacityMenu(), _miClickThrough, _miFullscreen, _miBorderless, _miAspect, _miRemember, _miClickForwarding,
            new ToolStripSeparator(),
            windowList,
            M("Switch to cloned window", SwitchToSource),
            ResizeMenu(M),
            FullscreenModeMenu(M),
            M("Region editor (numeric/saved)…", OpenRegionEditor),
            _miGroupSwitch,
            new ToolStripSeparator(), scenes,
            _miRestoreSize,
            _miCloseToTray,
            new ToolStripSeparator(),
            M("Options…", OpenOptions),
            M("About…", () => ShowDialogAboveClone(new AboutDialog())),
            M("Hide", () => Hide()),
            M("Exit", ExitApp),
        });
        ContextMenuStrip = _menu;
        _empty.ContextMenuStrip = _menu; // label covers the client area before a clone is selected

        var trayWindowList = new ToolStripMenuItem("Window list");
        trayWindowList.DropDownOpening += (_, _) => RebuildWindowListMenu(trayWindowList);
        _trayMenu.Items.AddRange(new ToolStripItem[] {
            new ToolStripMenuItem("Show / hide", null, (_, _) => ToggleVisible()),
            new ToolStripMenuItem("Select a window…", null, (_, _) => { Show(); PickWindow(); }),
            trayWindowList,
            new ToolStripMenuItem("Switch to cloned window", null, (_, _) => SwitchToSource()),
            QuickPositionMenu(null),
            new ToolStripMenuItem("Reset window", null, (_, _) => ResetMainFormWithConfirmation()),
            new ToolStripMenuItem("Exit", null, (_, _) => ExitApp()),
        });
        _tray.Icon = Icon; _tray.Text = "OnTopReplica"; _tray.Visible = true; _tray.ContextMenuStrip = _trayMenu;
        _tray.DoubleClick += (_, _) => ShowFromTray();
    }

    ToolStripMenuItem QuickPositionMenu(Func<string, Action?, bool, ToolStripMenuItem>? unused = null) {
        var m = new ToolStripMenuItem("Quick position");
        m.DropDownOpening += (_, _) => {
            m.DropDownItems.Clear();
            var off = new ToolStripMenuItem("Disabled (unlocked)") { Checked = _positionLock is null };
            off.Click += (_, _) => { _positionLock = null; Save(); };
            m.DropDownItems.Add(off);
            m.DropDownItems.Add(new ToolStripSeparator());
            foreach (var (label, pos) in new[] {
                ("Top-left", SnapCorner.TopLeft), ("Top-right", SnapCorner.TopRight),
                ("Bottom-left", SnapCorner.BottomLeft), ("Bottom-right", SnapCorner.BottomRight),
                ("Center", SnapCorner.Center) }) {
                var p = pos;
                var mi = new ToolStripMenuItem(label, null, (_, _) => QuickPosition(p)) { Checked = _positionLock == p };
                m.DropDownItems.Add(mi);
            }
        };
        return m;
    }

    /// <summary>
    /// Snap flush to a corner/center of the monitor's full bounds (physical pixels, taskbar included),
    /// so the window edge coincides with the screen edge. Using WinForms Location/WorkingArea here
    /// mixes DPI-scaled units and leaves a visible gap at 125%/150% scaling.
    /// </summary>
    void QuickPosition(SnapCorner pos) {
        _positionLock = pos; // original app locks: re-applied on resize/display changes
        ApplyPositionLock();
        Save();
    }

    void ApplyPositionLock() {
        if (_positionLock is not { } pos || _fullscreen || _applyingLock) return;
        if (WindowState == FormWindowState.Maximized) WindowState = FormWindowState.Normal;
        var mon = WindowApi.MonitorRectForWindow(Handle);
        var win = WindowApi.RectOf(Handle);
        if (mon.Width <= 0 || win.Width <= 0) return;
        var (x, y) = Geometry.SnapToCorner(mon.X, mon.Y, mon.Width, mon.Height, win.Width, win.Height, pos);
        if (x == win.X && y == win.Y) return;
        _applyingLock = true;
        try { WindowApi.SetWindowPosPhysical(Handle, x, y); } finally { _applyingLock = false; }
        UpdateThumbnail();
    }

    /// <summary>Borderless clone: no title bar/frame. Drag to move, drag bottom-right corner to resize.
    /// The client area keeps the same screen rect across the toggle (frame thickness compensated).</summary>
    void ApplyBorderless(bool on) {
        if (_fullscreen && on) ToggleFullscreen();
        // capture client rect on screen (physical) + frame delta before the change
        var winBefore = WindowApi.RectOf(Handle);
        var co = WindowApi.ClientScreenOrigin(Handle);
        var clientBefore = WindowApi.ClientRectOf(Handle);
        FormBorderStyle = on ? FormBorderStyle.None : FormBorderStyle.SizableToolWindow;
        if (Handle != IntPtr.Zero && winBefore.Width > 0) {
            var winAfter = WindowApi.RectOf(Handle);
            var coAfter = WindowApi.ClientScreenOrigin(Handle);
            var clientAfter = WindowApi.ClientRectOf(Handle);
            // client origin offset within the window + frame thickness, after the style change
            int offX = coAfter.X - winAfter.X, offY = coAfter.Y - winAfter.Y;
            int frameW = winAfter.Width - clientAfter.Width, frameH = winAfter.Height - clientAfter.Height;
            // place the window so its client rect exactly matches the pre-toggle client rect
            WindowApi.SetWindowPos(Handle, new IntPtr(-1), co.X - offX, co.Y - offY,
                clientBefore.Width + frameW, clientBefore.Height + frameH, WindowApi.SWP_NOACTIVATE);
        }
        _settings.Borderless = on;
        _miBorderless.Checked = on;
        Cursor = on ? Cursors.SizeAll : Cursors.Default;
        ApplyPositionLock(); // keep window edges flush after frame compensation shifted them
        UpdateThumbnail(); Save();
    }

    // ---------- original-app features ----------
    void RebuildWindowListMenu(ToolStripMenuItem parent) {
        parent.DropDownItems.Clear();
        var wins = WindowApi.TopLevelWindows().Where(w => w.Handle != Handle).ToList();
        if (wins.Count == 0) { parent.DropDownItems.Add(new ToolStripMenuItem("(no windows)") { Enabled = false }); return; }
        foreach (var w in wins) {
            var ww = w;
            var mi = new ToolStripMenuItem(ww.IsMinimized ? ww.Title + "  (minimized)" : ww.Title, null, (_, _) => SetSource(ww));
            parent.DropDownItems.Add(mi);
        }
    }

    void SwitchToSource() {
        if (_source == IntPtr.Zero) return;
        Hide();
        WindowApi.ShowWindow(_source, WindowApi.SW_RESTORE);
        WindowApi.SetForegroundWindow(_source);
    }

    ToolStripMenuItem ResizeMenu(Func<string, Action?, bool, ToolStripMenuItem> M) {
        var m = new ToolStripMenuItem("Resize");
        m.DropDownItems.Add(new ToolStripMenuItem("Original size (100%)", null, (_, _) => ResizePreset(1.0)));
        m.DropDownItems.Add(new ToolStripMenuItem("Double size (200%)", null, (_, _) => ResizePreset(2.0)));
        m.DropDownItems.Add(new ToolStripMenuItem("Half size (50%)", null, (_, _) => ResizePreset(0.5)));
        m.DropDownItems.Add(new ToolStripMenuItem("Quarter size (25%)", null, (_, _) => ResizePreset(0.25)));
        m.DropDownItems.Add(new ToolStripMenuItem("Fullscreen", null, (_, _) => ToggleFullscreen()));
        return m;
    }

    /// <summary>Effective aspect (w/h) of what's displayed: crop if set, else full source window.</summary>
    double EffectiveAspect() {
        if (_crop is { } c && c.W > 0 && c.H > 0) return (double)c.W / c.H;
        var (w, h) = _lastSrcSize.W > 0 ? _lastSrcSize : _thumb.SourceSize;
        if (w <= 0 || h <= 0) { var cr = WindowApi.ClientRectOf(_source); w = cr.Width; h = cr.Height; }
        return w > 0 && h > 0 ? (double)w / h : 0;
    }

    /// <summary>
    /// Resize the clone window so its client aspect matches the source (kills letterbox bars).
    /// Keeps client width, adjusts height around the window center, clamped to the monitor.
    /// </summary>
    void RefreshAspectRatio() {
        if (!_settings.KeepAspectRatio || _fullscreen || _source == IntPtr.Zero) return;
        double aspect = EffectiveAspect();
        if (aspect <= 0 || Handle == IntPtr.Zero) return;
        var win = WindowApi.RectOf(Handle); var cl = WindowApi.ClientRectOf(Handle);
        if (win.Width <= 0 || cl.Width <= 0) return;
        int frameW = win.Width - cl.Width, frameH = win.Height - cl.Height;
        int targetClientH = Geometry.HeightForWidth(cl.Width, aspect);
        int newWinH = targetClientH + frameH;
        int newWinW = win.Width;
        if (Math.Abs(newWinH - win.Height) <= 1) return;
        int cx = win.X + win.Width / 2, cy = win.Y + win.Height / 2;
        var mon = WindowApi.MonitorRectForWindow(Handle);
        if (mon.Width > 0 && newWinH > mon.Height) {
            targetClientH = Math.Max(30, mon.Height - frameH);
            newWinH = targetClientH + frameH;
            newWinW = Geometry.WidthForHeight(targetClientH, aspect) + frameW;
        }
        int nx = cx - newWinW / 2, ny = cy - newWinH / 2;
        if (mon.Width > 0) {
            nx = newWinW >= mon.Width ? mon.X : Math.Clamp(nx, mon.X, mon.X + mon.Width - newWinW);
            ny = newWinH >= mon.Height ? mon.Y : Math.Clamp(ny, mon.Y, mon.Y + mon.Height - newWinH);
        }
        WindowApi.SetWindowPos(Handle, new IntPtr(-1), nx, ny, newWinW, newWinH, WindowApi.SWP_NOACTIVATE);
        ApplyPositionLock();
        UpdateThumbnail();
    }

    /// <summary>Resize clone so its client area is scale× the source client (or crop) size, clamped on-screen.</summary>
    void ResizePreset(double scale) {
        if (_source == IntPtr.Zero) return;
        if (_fullscreen) ToggleFullscreen();
        int sw, sh;
        if (_crop is { } c) { sw = c.W; sh = c.H; }
        else { var cr = WindowApi.ClientRectOf(_source); sw = cr.Width; sh = cr.Height; }
        if (sw <= 0 || sh <= 0) return;
        var win = WindowApi.RectOf(Handle); var cl = WindowApi.ClientRectOf(Handle);
        int frameW = win.Width - cl.Width, frameH = win.Height - cl.Height;
        int tw = Math.Max(40, (int)Math.Round(sw * scale)) + frameW;
        int th = Math.Max(30, (int)Math.Round(sh * scale)) + frameH;
        // keep fully on the current monitor (physical px)
        var mon = WindowApi.MonitorRectForWindow(Handle);
        int x = win.X, y = win.Y;
        if (mon.Width > 0) {
            x = tw >= mon.Width ? mon.X : Math.Clamp(x, mon.X, mon.X + mon.Width - tw);
            y = th >= mon.Height ? mon.Y : Math.Clamp(y, mon.Y, mon.Y + mon.Height - th);
        }
        WindowApi.SetWindowPos(Handle, new IntPtr(-1), x, y, tw, th, WindowApi.SWP_NOACTIVATE);
        ApplyPositionLock();
        UpdateThumbnail(); Save();
    }

    ToolStripMenuItem FullscreenModeMenu(Func<string, Action?, bool, ToolStripMenuItem> M) {
        var m = new ToolStripMenuItem("Fullscreen mode");
        m.DropDownOpening += (_, _) => {
            m.DropDownItems.Clear();
            foreach (var mode in new[] { "Standard", "Fullscreen", "AllScreens" }) {
                var mm = mode;
                var mi = new ToolStripMenuItem(mode == "AllScreens" ? "All screens" : mode, null, (_, _) => {
                    _settings.FullscreenMode = mm; Save();
                    if (_fullscreen) { ToggleFullscreen(); ToggleFullscreen(); }
                }) { Checked = _settings.FullscreenMode == mm };
                m.DropDownItems.Add(mi);
            }
        };
        return m;
    }

    void OpenRegionEditor() {
        using var d = new RegionDialog(_crop, _settings.SavedRegions);
        if (ShowDialogAboveClone(d) == DialogResult.OK) {
            _crop = d.ResetRequested ? null : d.Region;
            UpdateThumbnail(); RefreshAspectRatio(); Save();
        }
    }

    void OpenGroupSwitch() {
        var wins = WindowApi.TopLevelWindows().Where(w => w.Handle != Handle).ToList();
        using var d = new GroupSwitchDialog(wins, _group.Select(g => g.W.Hwnd).ToHashSet());
        if (ShowDialogAboveClone(d) == DialogResult.OK && d.SelectedWindows.Count > 0) {
            _group.Clear();
            var now = DateTime.Now;
            foreach (var w in d.SelectedWindows) _group.Add((w, now));
            _miGroupSwitch.Checked = true;
            _log.Write($"Group switch enabled ({_group.Count} windows)");
        } else if (d.DialogResult == DialogResult.Cancel) {
            _group.Clear(); _miGroupSwitch.Checked = false;
        }
    }

    void PollGroupSwitch() {
        if (_group.Count == 0) return;
        var fg = WindowApi.GetForegroundWindow();
        if (fg == IntPtr.Zero || fg == _lastForeground || fg == Handle) return;
        _lastForeground = fg;
        int idx = _group.FindIndex(g => g.W.Handle == fg);
        if (idx < 0) return;
        var now = DateTime.Now;
        _group[idx] = (_group[idx].W, now);
        _group.Sort((a, b) => a.LastUsed.CompareTo(b.LastUsed));
        var next = _group[0].W;
        if (next.Handle != _source && WindowApi.IsWindow(next.Handle)) {
            _log.Write($"Group switch: cloning LRU window '{next.Title}'");
            SetSource(next);
        }
    }

    void OpenOptions() {
        using var d = new OptionsDialog(_settings);
        if (ShowDialogAboveClone(d) != DialogResult.OK) return;
        _settings.HotkeyToggleVisible = d.TxtShowHide.Text;
        _settings.HotkeyCloneForeground = d.TxtClone.Text;
        _settings.HotkeyToggleClickThrough = d.TxtClickThrough.Text;
        _settings.RememberLastWindow = d.ChkRestoreWindow.Checked; _miRemember.Checked = d.ChkRestoreWindow.Checked;
        _settings.RestoreSizeAndPosition = d.ChkRestoreSize.Checked; _miRestoreSize.Checked = d.ChkRestoreSize.Checked;
        _settings.CloseToTray = d.ChkCloseToTray.Checked; _miCloseToTray.Checked = d.ChkCloseToTray.Checked;
        _settings.Language = d.CmbLanguage.SelectedItem?.ToString() is { } l && l != "(system default)" ? l : "";
        if (d.ChkBorderless.Checked != _settings.Borderless) ApplyBorderless(d.ChkBorderless.Checked);
        // re-register hotkeys with the new specs
        UnregisterHotKey(Handle, HK_TOGGLE); UnregisterHotKey(Handle, HK_CLONE); UnregisterHotKey(Handle, HK_CLICK);
        RegisterHotKeys();
        Save();
    }

    void ResetMainFormWithConfirmation() {
        if (MessageBox.Show(this, "Reset the clone window to its initial state?\nThis clears the current clone, crop and position.", "OnTopReplica",
            MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        _crop = null; ClearSource();
        if (_fullscreen) ToggleFullscreen();
        var wa = Screen.PrimaryScreen.WorkingArea;
        Location = new Point(wa.X + 40, wa.Y + 40); Size = new Size(640, 400);
        ShowFromTray(); UpdateThumbnail(); Save();
    }

    void PollClickThroughHover() {
        if (!Visible || !_miClickThrough.Checked) { if (Opacity != _baseOpacity && _miClickThrough.Checked) Opacity = _baseOpacity; return; }
        WindowApi.GetCursorPos(out var p);
        var r = WindowApi.RectOf(Handle);
        bool inside = p.X >= r.X && p.X < r.Right && p.Y >= r.Y && p.Y < r.Bottom;
        double want = inside ? 0.6 : _baseOpacity;
        if (Math.Abs(Opacity - want) > 0.001) Opacity = want;
    }

    /// <summary>Forward a mouse click on the clone to the same relative point in the source window.</summary>
    void ForwardClick(MouseEventArgs e) {
        if (_source == IntPtr.Zero || _fitted.W <= 0) { _log.Write($"forward skip: source={_source} fitted={_fitted.W}x{_fitted.H}"); return; }
        var (sw, sh) = _thumb.SourceSize;
        if (sw <= 0) { _log.Write("forward skip: source size 0"); return; }
        var crop = _crop is { } c ? Geometry.ClampCrop(c.X, c.Y, c.W, c.H, sw, sh) : (X: 0, Y: 0, W: sw, H: sh);
        double fx = Math.Clamp((e.Location.X - _fitted.X) / (double)_fitted.W, 0, 1);
        double fy = Math.Clamp((e.Location.Y - _fitted.Y) / (double)_fitted.H, 0, 1);
        int sx = crop.X + (int)Math.Round(fx * crop.W), sy = crop.Y + (int)Math.Round(fy * crop.H);
        // source rect is window coords; messages need client coords (legacy: post to the
        // child control under the point, with coords relative to that child)
        var winR = WindowApi.RectOf(_source);
        var co = WindowApi.ClientScreenOrigin(_source);
        int cx = Math.Max(0, sx - (co.X - winR.X)), cy = Math.Max(0, sy - (co.Y - winR.Y));
        var child = WindowApi.ChildWindowFromPointEx(_source, new WindowApi.PointNative(cx, cy),
            WindowApi.CWP_SKIPINVISIBLE | WindowApi.CWP_SKIPDISABLED | WindowApi.CWP_SKIPTRANSPARENT);
        IntPtr target = child != IntPtr.Zero ? child : _source;
        if (target != _source) {
            var pt = new WindowApi.PointNative(co.X + cx, co.Y + cy);
            if (WindowApi.ScreenToClient(target, ref pt)) { cx = pt.X; cy = pt.Y; }
        }
        IntPtr lp = (IntPtr)((cy << 16) | (cx & 0xFFFF));
        (uint down, uint up, IntPtr wk) = e.Button switch {
            MouseButtons.Right => (0x0204u, 0x0205u, (IntPtr)0x0002),
            MouseButtons.Middle => (0x0207u, 0x0208u, (IntPtr)0x0010),
            _ => (0x0201u, 0x0202u, (IntPtr)0x0001),
        };
        WindowApi.PostMessage(target, down, wk, lp);
        WindowApi.PostMessage(target, up, wk, lp);
        _log.Write($"forwarded {e.Button} click to hwnd=0x{target.ToInt64():X} at {cx},{cy}");
    }

    void ApplyCli() {
        if (_cli is null) return;
        if (_cli.OpacitySet) { Opacity = _baseOpacity = Math.Clamp(_cli.Opacity / 255.0, 0.05, 1.0); }
        // seek source window
        WindowInfo? found = null;
        var wins = WindowApi.TopLevelWindows().Where(w => w.Handle != Handle).ToList();
        if (!_cli.MustBeVisible) wins = wins.Concat(WindowApi.TopLevelWindows().Where(w => w.Handle != Handle)).DistinctBy(w => w.Hwnd).ToList();
        if (_cli.WindowId is { } id && id != 0) { var h = (IntPtr)id; if (WindowApi.IsWindow(h)) found = wins.FirstOrDefault(w => w.Handle == h) ?? new WindowInfo(id, WindowApi.Text(h), WindowApi.Class(h), WindowApi.IsIconic(h), WindowApi.RectOf(h)); }
        else if (!string.IsNullOrEmpty(_cli.WindowTitle)) found = wins.FirstOrDefault(w => w.Title.Contains(_cli.WindowTitle, StringComparison.OrdinalIgnoreCase));
        else if (!string.IsNullOrEmpty(_cli.WindowClass)) found = wins.FirstOrDefault(w => string.Equals(w.ClassName, _cli.WindowClass, StringComparison.OrdinalIgnoreCase));
        if (found is not null) SetSource(found);
        if (_cli.Region is { } rg) { _crop = rg; UpdateThumbnail(); }
        else if (_cli.Padding is { } pd && _source != IntPtr.Zero) {
            var (sw, sh) = _thumb.SourceSize; if (sw <= 0) { var cr = WindowApi.ClientRectOf(_source); sw = cr.Width; sh = cr.Height; }
            if (sw > 0) _crop = Geometry.ClampCrop(pd.L, pd.T, sw - pd.L - pd.R, sh - pd.T - pd.B, sw, sh);
            UpdateThumbnail();
        }
        if (_cli.Size is { } sz) Size = new Size(Math.Max(50, sz.W), Math.Max(30, sz.H));
        else if (_cli.Width is { } wdt) Size = new Size(Math.Max(50, wdt), Size.Height);
        else if (_cli.Height is { } hgt) Size = new Size(Size.Width, Math.Max(30, hgt));
        if (_cli.Position is { } ps) Location = new Point(ps.X, ps.Y);
        if (_cli.ClickForwarding) { _miClickForwarding.Checked = true; _settings.LastScene.ClickForwarding = true; }
        if (_cli.ClickThrough) ApplyClickThrough(true);
        if (_cli.ChromeOff) ApplyBorderless(true); // before screenPosition: borderless compensation would un-flush a snap
        if (_cli.ScreenPosition is { } sp) QuickPosition(sp);
        if (_cli.Fullscreen) ToggleFullscreen();
        RefreshAspectRatio();
        Save();
    }

    ToolStripMenuItem OpacityMenu() {
        var m = new ToolStripMenuItem("Opacity");
        foreach (double o in new[] { 1.0, 0.75, 0.5, 0.25 }) {
            var mi = new ToolStripMenuItem($"{o:P0}");
            mi.Click += (_, _) => { Opacity = _baseOpacity = o; Save(); };
            m.DropDownItems.Add(mi);
        }
        return m;
    }

    void RebuildScenesMenu(ToolStripMenuItem scenes) {
        scenes.DropDownItems.Clear();
        var save = new ToolStripMenuItem("Save current as scene…");
        save.Click += (_, _) => {
            string? name = Prompt("Scene name:", $"Scene {_settings.Scenes.Count + 1}");
            if (name is null) return;
            _settings.Scenes.Add(Snapshot(name)); Save();
        };
        scenes.DropDownItems.Add(save);
        scenes.DropDownItems.Add(new ToolStripSeparator());
        foreach (var sc in _settings.Scenes.ToList()) {
            var mi = new ToolStripMenuItem(sc.Name);
            mi.Click += (_, _) => ApplyScene(sc);
            var del = new ToolStripMenuItem("Delete scene");
            del.Click += (_, _) => { _settings.Scenes.Remove(sc); Save(); };
            mi.DropDownItems.Add(del);
            scenes.DropDownItems.Add(mi);
        }
    }

    // This form is always-on-top, so any dialog shown normally opens behind it and looks frozen.
    // Drop the clone to non-topmost for the duration of the dialog (restored in finally), and
    // make the dialog itself topmost + centered on screen so it can never be covered.
    DialogResult ShowDialogAboveClone(Form dialog) {
        bool wasTopMost = TopMost;
        TopMost = false;
        dialog.TopMost = true;
        dialog.StartPosition = FormStartPosition.CenterScreen;
        dialog.Shown += (_, _) => { dialog.Activate(); dialog.BringToFront(); };
        try { return dialog.ShowDialog(this); }
        finally { if (!IsDisposed) TopMost = wasTopMost; }
    }

    string? Prompt(string label, string def) {
        using var f = new Form { Text = "OnTopReplica", Width = 360, Height = 130, ShowInTaskbar = true };
        var tb = new TextBox { Text = def, Dock = DockStyle.Top };
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Dock = DockStyle.Bottom };
        f.Controls.Add(ok); f.Controls.Add(new Label { Text = label, Dock = DockStyle.Top }); f.Controls.Add(tb);
        Theme.StyleButtons(f, ok); Theme.Darken(f);
        return ShowDialogAboveClone(f) == DialogResult.OK ? tb.Text.Trim() : null;
    }

    // ---------- source selection ----------
    void PickWindow() {
        using var p = new WindowPickerForm { OwnerHwnd = Handle };
        if (ShowDialogAboveClone(p) == DialogResult.OK && p.Selected is { } w) SetSource(w);
    }
    void CloneForeground() {
        var h = WindowApi.GetForegroundWindow();
        if (h == Handle || h == IntPtr.Zero) { MessageBox.Show(this, "No foreground window to clone. Click the target window first, then use the hotkey.", "OnTopReplica"); return; }
        SetSource(new WindowInfo(h.ToInt64(), WindowApi.Text(h), WindowApi.Class(h), WindowApi.IsIconic(h), WindowApi.RectOf(h)));
    }
    void SetSource(WindowInfo w) {
        try {
            _thumb.Register(Handle, w.Handle);
            _source = w.Handle; _sourceTitle = w.Title; _sourceClass = w.ClassName;
            _empty.Visible = false; Text = $"OnTopReplica — {w.Title}";
            _log.Write($"Cloning '{w.Title}' ({w.ClassName})");
            // Persist immediately, so the last cloned window is remembered even on crash/kill.
            _settings.LastScene = SnapshotForPersist();
            UpdateThumbnail(); RefreshAspectRatio(); Save();
        } catch (ThumbnailException ex) {
            _source = IntPtr.Zero;
            MessageBox.Show(this, ex.Message, "OnTopReplica", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
    void ClearSource() {
        _source = IntPtr.Zero; _thumb.Dispose();
        _empty.Visible = true; Text = "OnTopReplica";
    }
    void TryRestoreLast() {
        if (!_settings.RememberLastWindow) return;
        var s = _settings.LastScene;
        IntPtr h = (IntPtr)s.SourceHwnd;
        if (h != IntPtr.Zero && WindowApi.IsWindow(h)) { SetSource(new WindowInfo(s.SourceHwnd, s.SourceTitle, s.SourceClass, WindowApi.IsIconic(h), WindowApi.RectOf(h))); return; }
        if (!string.IsNullOrEmpty(s.SourceTitle)) {
            var w = WindowApi.ByTitleAndClass(s.SourceTitle, s.SourceClass);
            if (w is not null) SetSource(w);
        }
    }

    // ---------- thumbnail rendering ----------
    string _lastThumbLog = "";
    void UpdateThumbnail() {
        if (_source == IntPtr.Zero || !_thumb.IsRegistered || ClientSize.Width < 2) return;
        try {
            var (sw0, sh0) = _thumb.SourceSize;
            if (sw0 <= 0) { var cr = WindowApi.ClientRectOf(_source); sw0 = cr.Width; sh0 = cr.Height; }
            if (sw0 <= 0) return;
            (int X, int Y, int W, int H) crop = _crop is { } c ? Geometry.ClampCrop(c.X, c.Y, c.W, c.H, sw0, sh0) : (X: 0, Y: 0, W: sw0, H: sh0);
            _fitted = Geometry.Fit(crop.W, crop.H, ClientSize.Width, ClientSize.Height);
            // destination rect is relative to this (destination) window's client area
            var dst = new RectNative { Left = _fitted.X, Top = _fitted.Y, Right = _fitted.X + _fitted.W, Bottom = _fitted.Y + _fitted.H };
            var src = new RectNative { Left = crop.X, Top = crop.Y, Right = crop.X + crop.W, Bottom = crop.Y + crop.H };
            _thumb.Update(dst, src, _cropMode ? (byte)160 : (byte)255);
            string sig = $"src={sw0}x{sh0} dst={dst.Left},{dst.Top},{dst.Right},{dst.Bottom} client={ClientSize.Width}x{ClientSize.Height} dpi={DeviceDpi}";
            if (sig != _lastThumbLog) { _lastThumbLog = sig; _log.Write("thumb " + sig); }
        } catch (ThumbnailException ex) { _log.WriteException("UpdateThumbnail", ex); }
    }

    protected override void OnResize(EventArgs e) { base.OnResize(e); ApplyPositionLock(); UpdateThumbnail(); }
    protected override void OnMove(EventArgs e) { base.OnMove(e); UpdateThumbnail(); }

    // ---------- crop drawing + borderless drag move/resize ----------
    void HostMouseDown(object? s, MouseEventArgs e) {
        if (_miClickForwarding.Checked && !_cropMode && _source != IntPtr.Zero && e.Button is MouseButtons.Left or MouseButtons.Middle) {
            ForwardClick(e); return;
        }
        if (e.Button != MouseButtons.Left) return;
        if (_cropMode) { _drawing = true; _drawStart = _drawNow = e.Location; Invalidate(); return; }
        // Borderless has no title bar: drag anywhere to move, bottom-right corner to resize.
        // Coordinates are physical pixels throughout (Cursor.Position + window rect), DPI-safe.
        if (_settings.Borderless && !_fullscreen && _source != IntPtr.Zero) {
            _dragStartCursor = Cursor.Position;
            _dragStartRect = WindowApi.RectOf(Handle);
            bool corner = e.Location.X >= ClientSize.Width - 14 && e.Location.Y >= ClientSize.Height - 14;
            _dragMode = corner ? DragMode.Resize : DragMode.Move;
        }
    }
    void HostMouseMove(object? s, MouseEventArgs e) {
        if (_drawing) { _drawNow = e.Location; Invalidate(); }
        else if (_dragMode == DragMode.Move) {
            var d = new Size(Cursor.Position.X - _dragStartCursor.X, Cursor.Position.Y - _dragStartCursor.Y);
            WindowApi.SetWindowPosPhysical(Handle, _dragStartRect.X + d.Width, _dragStartRect.Y + d.Height);
        } else if (_dragMode == DragMode.Resize) {
            var d = new Size(Cursor.Position.X - _dragStartCursor.X, Cursor.Position.Y - _dragStartCursor.Y);
            WindowApi.SetWindowPos(Handle, new IntPtr(-1), _dragStartRect.X, _dragStartRect.Y,
                Math.Max(120, _dragStartRect.Width + d.Width), Math.Max(80, _dragStartRect.Height + d.Height),
                WindowApi.SWP_NOACTIVATE);
            UpdateThumbnail();
        }
    }
    void HostMouseUp(object? s, MouseEventArgs e) {
        if (_dragMode != DragMode.None && e.Button == MouseButtons.Left) {
            _dragMode = DragMode.None; UpdateThumbnail(); Save(); return;
        }
        if (!_drawing || e.Button != MouseButtons.Left) return;
        _drawing = false; _cropMode = false; Cursor = Cursors.Default;
        var (sw, sh) = _thumb.SourceSize; if (sw <= 0) return;
        var a = Geometry.ClientToSource(_drawStart.X, _drawStart.Y, _fitted, sw, sh);
        var b = Geometry.ClientToSource(_drawNow.X, _drawNow.Y, _fitted, sw, sh);
        int x = Math.Min(a.X, b.X), y = Math.Min(a.Y, b.Y);
        _crop = Geometry.ClampCrop(x, y, Math.Max(1, Math.Abs(b.X - a.X)), Math.Max(1, Math.Abs(b.Y - a.Y)), sw, sh);
        Invalidate(); UpdateThumbnail(); RefreshAspectRatio(); Save();
    }
    void HostPaint(object? s, PaintEventArgs e) {
        if (_drawing) {
            var r = Rectangle.FromLTRB(Math.Min(_drawStart.X, _drawNow.X), Math.Min(_drawStart.Y, _drawNow.Y),
                Math.Max(_drawStart.X, _drawNow.X), Math.Max(_drawStart.Y, _drawNow.Y));
            using var pen = new Pen(Color.Red, 2); e.Graphics.DrawRectangle(pen, r);
        }
    }

    // ---------- behaviour ----------
    void ApplyClickThrough(bool on, bool silent = false) {
        int ex = (int)GetWindowLongWrapper(Handle, GWL_EXSTYLE2);
        // Only toggle TRANSPARENT here: WS_EX_LAYERED is owned by WinForms' Opacity machinery;
        // stripping it externally makes the next Opacity= throw Win32Exception(87) in UpdateLayered.
        int want = on ? ex | 0x80000 | 0x20 : ex & ~0x20;
        SetWindowLongWrapper(Handle, GWL_EXSTYLE2, want);
        _miClickThrough.Checked = on;
        if (on && !silent) _log.Write("Click-through on (use tray or hotkey to turn off)");
        Save();
    }
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] static extern IntPtr GetWindowLongWrapper(IntPtr h, int i);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] static extern IntPtr SetWindowLongWrapper(IntPtr h, int i, int v);

    static Rectangle AllScreensBounds() {
        var all = Screen.AllScreens;
        int x1 = all.Min(s => s.Bounds.Left), y1 = all.Min(s => s.Bounds.Top);
        int x2 = all.Max(s => s.Bounds.Right), y2 = all.Max(s => s.Bounds.Bottom);
        return Rectangle.FromLTRB(x1, y1, x2, y2);
    }

    FormWindowState _prevState; Size _prevSize; Point _prevLoc; FormBorderStyle _prevBorder;
    void ToggleFullscreen() {
        if (!_fullscreen) {
            _prevState = WindowState; _prevSize = Size; _prevLoc = Location; _prevBorder = FormBorderStyle;
            FormBorderStyle = FormBorderStyle.None;
            Bounds = _settings.FullscreenMode switch {
                "Fullscreen" => Screen.FromPoint(Location).Bounds,
                "AllScreens" => AllScreensBounds(),
                _ => Screen.FromPoint(Location).WorkingArea,
            };
            _fullscreen = true; _miFullscreen.Checked = true;
        } else {
            FormBorderStyle = _settings.Borderless ? FormBorderStyle.None : _prevBorder;
            WindowState = _prevState; Location = _prevLoc; Size = _prevSize;
            _fullscreen = false; _miFullscreen.Checked = false;
        }
        UpdateThumbnail();
    }

    void ToggleVisible() { if (Visible) Hide(); else ShowFromTray(); }
    void ShowFromTray() { Show(); WindowState = FormWindowState.Normal; Activate(); }

    protected override void OnFormClosing(FormClosingEventArgs e) {
        _log.Write($"FormClosing reason={e.CloseReason} exit={_exit} closeToTray={_settings.CloseToTray}");
        if (!_exit && _settings.CloseToTray && e.CloseReason != CloseReason.WindowsShutDown) {
            e.Cancel = true; Hide(); return;
        }
        _thumb.Dispose();
        _settings.LastScene = SnapshotForPersist();
        Save();
        base.OnFormClosing(e);
    }
    Scene Snapshot(string name) => Scene.Snapshot(name, Location.X, Location.Y, Size.Width, Size.Height, Opacity,
        _miClickThrough.Checked, _sourceTitle, _sourceClass, _source.ToInt64(), _crop, _settings.Borderless, _settings.KeepAspectRatio);

    /// <summary>Last-session snapshot; the source identity is dropped when "remember last window" is off.</summary>
    Scene SnapshotForPersist() {
        var s = Snapshot("Last session");
        s.ClickForwarding = _miClickForwarding.Checked;
        s.PositionLock = _positionLock?.ToString();
        if (!_settings.RememberLastWindow) { s.SourceTitle = ""; s.SourceClass = ""; s.SourceHwnd = 0; }
        return s;
    }
    void ApplyScene(Scene sc) {
        Location = new Point(sc.WindowX, sc.WindowY); Size = new Size(sc.WindowWidth, sc.WindowHeight);
        Opacity = Math.Clamp(sc.Opacity, 0.1, 1.0);
        _crop = sc.HasCrop ? (sc.CropX!.Value, sc.CropY!.Value, sc.CropWidth!.Value, sc.CropHeight!.Value) : null;
        IntPtr h = (IntPtr)sc.SourceHwnd;
        if (h != IntPtr.Zero && WindowApi.IsWindow(h)) SetSource(new WindowInfo(sc.SourceHwnd, sc.SourceTitle, sc.SourceClass, WindowApi.IsIconic(h), WindowApi.RectOf(h)));
        else if (!string.IsNullOrEmpty(sc.SourceTitle) && WindowApi.ByTitleAndClass(sc.SourceTitle, sc.SourceClass) is { } w) SetSource(w);
        ApplyClickThrough(sc.ClickThrough, silent: true);
        _miClickForwarding.Checked = sc.ClickForwarding;
        _settings.KeepAspectRatio = sc.KeepAspectRatio; _miAspect.Checked = sc.KeepAspectRatio;
        _positionLock = Enum.TryParse<SnapCorner>(sc.PositionLock, out var lp) ? lp : null;
        if (sc.Borderless != _settings.Borderless) ApplyBorderless(sc.Borderless);
        if (_positionLock is { } pl2) QuickPosition(pl2);
        UpdateThumbnail(); Save();
    }
    void Save() {
        try {
            // Keep LastScene current on every save, so state (borderless, lock, opacity…)
            // survives even a force-kill/crash, not only a clean exit.
            if (_miClickForwarding is not null) _settings.LastScene = SnapshotForPersist();
            _store.Save(_settings);
        } catch (Exception ex) { _log.WriteException("Save settings", ex); }
    }
    void ExitApp() { _exit = true; Close(); }

    // ---------- hotkeys ----------
    void RegisterHotKeys() {
        Reg(HK_TOGGLE, _settings.HotkeyToggleVisible); Reg(HK_CLONE, _settings.HotkeyCloneForeground); Reg(HK_CLICK, _settings.HotkeyToggleClickThrough);
    }
    void Reg(int id, string s) {
        if (HotKeyParser.TryParse(s, out var m, out var vk) && !RegisterHotKey(Handle, id, m, vk))
            _log.Write($"RegisterHotKey ' {s}' failed (already in use?)");
    }
    const int WM_SIZING = 0x0214;
    /// <summary>While dragging a border, keep the client aspect == source aspect (no black bars).</summary>
    void HandleSizing(ref Message m) {
        if (!_settings.KeepAspectRatio || _fullscreen || _source == IntPtr.Zero) return;
        double aspect = EffectiveAspect();
        if (aspect <= 0) return;
        var rc = Marshal.PtrToStructure<RectNative>(m.LParam);
        var win = WindowApi.RectOf(Handle); var cl = WindowApi.ClientRectOf(Handle);
        int frameW = Math.Max(0, win.Width - cl.Width), frameH = Math.Max(0, win.Height - cl.Height);
        int clientW = (rc.Right - rc.Left) - frameW, clientH = (rc.Bottom - rc.Top) - frameH;
        if (clientW <= 0 || clientH <= 0) return;
        switch (m.WParam.ToInt32()) {
            case 1: case 2: { // LEFT/RIGHT: fit height to width, centered
                int targetH = Geometry.HeightForWidth(clientW, aspect);
                int cy = (rc.Top + rc.Bottom) / 2;
                rc.Top = cy - (targetH + frameH) / 2; rc.Bottom = rc.Top + targetH + frameH;
                break; }
            case 3: case 6: { // TOP/BOTTOM: fit width to height, centered
                int targetW = Geometry.WidthForHeight(clientH, aspect);
                int cx = (rc.Left + rc.Right) / 2;
                rc.Left = cx - (targetW + frameW) / 2; rc.Right = rc.Left + targetW + frameW;
                break; }
            case 7: case 8: // BL/BR corners: adjust bottom from width
                rc.Bottom = rc.Top + Geometry.HeightForWidth(clientW, aspect) + frameH;
                break;
            case 4: case 5: // TL/TR corners: adjust top from width
                rc.Top = rc.Bottom - Geometry.HeightForWidth(clientW, aspect) - frameH;
                break;
            default: return;
        }
        Marshal.StructureToPtr(rc, m.LParam, false);
    }

    protected override void OnMouseWheel(MouseEventArgs e) {
        base.OnMouseWheel(e);
        if (_fullscreen || _source == IntPtr.Zero) return;
        double aspect = EffectiveAspect();
        var win = WindowApi.RectOf(Handle); var cl = WindowApi.ClientRectOf(Handle);
        if (win.Width <= 0 || cl.Width <= 0) return;
        int frameW = win.Width - cl.Width, frameH = win.Height - cl.Height;
        double factor = e.Delta > 0 ? 1.1 : 1.0 / 1.1;
        int newClientW = Math.Clamp((int)Math.Round(cl.Width * factor), 80, 10000);
        int newClientH = _settings.KeepAspectRatio && aspect > 0
            ? Geometry.HeightForWidth(newClientW, aspect)
            : Math.Clamp((int)Math.Round(cl.Height * factor), 50, 10000);
        int cx = win.X + win.Width / 2, cy = win.Y + win.Height / 2;
        var mon = WindowApi.MonitorRectForWindow(Handle);
        int newWinW = newClientW + frameW, newWinH = newClientH + frameH;
        if (mon.Width > 0) { newWinW = Math.Min(newWinW, mon.Width); newWinH = Math.Min(newWinH, mon.Height); }
        int nx = cx - newWinW / 2, ny = cy - newWinH / 2;
        if (mon.Width > 0) {
            nx = Math.Clamp(nx, mon.X, mon.X + Math.Max(0, mon.Width - newWinW));
            ny = Math.Clamp(ny, mon.Y, mon.Y + Math.Max(0, mon.Height - newWinH));
        }
        WindowApi.SetWindowPos(Handle, new IntPtr(-1), nx, ny, newWinW, newWinH, WindowApi.SWP_NOACTIVATE);
        ApplyPositionLock();
        UpdateThumbnail();
    }

    // Keep WS_EX_TOOLWINDOW even in borderless (FormBorderStyle.None) mode, so browsers'
    // occlusion trackers ignore this window as an occluder (see ctor comment).
    protected override CreateParams CreateParams {
        get { var cp = base.CreateParams; cp.ExStyle |= 0x80 /*WS_EX_TOOLWINDOW*/; return cp; }
    }

    protected override void WndProc(ref Message m) {
        if (m.Msg == WM_SIZING) HandleSizing(ref m);
        if (m.Msg == WM_HOTKEY) {
            switch (m.WParam.ToInt32()) {
                case HK_TOGGLE: ToggleVisible(); break;
                case HK_CLONE: CloneForeground(); break;
                case HK_CLICK: ApplyClickThrough(!_miClickThrough.Checked); break;
            }
            return;
        }
        base.WndProc(ref m);
    }

    protected override void Dispose(bool disposing) {
        if (disposing) {
            UnregisterHotKey(Handle, HK_TOGGLE); UnregisterHotKey(Handle, HK_CLONE); UnregisterHotKey(Handle, HK_CLICK);
            _tray.Visible = false; _tray.Dispose(); _trayMenu.Dispose(); _thumbTimer.Dispose(); _thumb.Dispose();
            var c = _components; c?.Dispose();
        }
        base.Dispose(disposing);
    }
    readonly Container? _components;
}
