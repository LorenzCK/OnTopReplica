using System.Diagnostics;
using System.Net.Http.Json;
using OnTopReplica.Core.Models;
using OnTopReplica.Core.Native;

namespace OnTopReplica.App;

/// <summary>Region (crop) editor: drag on the clone, type numbers, or use named saved regions.</summary>
sealed class RegionDialog : Form {
    readonly NumericUpDown _x = Num(), _y = Num(), _w = Num(), _h = Num();
    readonly ComboBox _saved = new() { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList };
    readonly Label _cur = new() { Dock = DockStyle.Top, AutoSize = true };
    static NumericUpDown Num() => new() { Minimum = 0, Maximum = 100000, Width = 70 };
    public (int X, int Y, int W, int H)? Region { get; private set; }
    public bool ResetRequested { get; private set; }
    public List<StoredRegion> SavedRegions { get; }

    public RegionDialog((int X, int Y, int W, int H)? current, List<StoredRegion> saved) {
        SavedRegions = saved;
        Text = "Select region"; Width = 340; Height = 300; ShowInTaskbar = true;
        var nums = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 34, Padding = new Padding(6) };
        void Add(string label, NumericUpDown n) { nums.Controls.Add(new Label { Text = label, AutoSize = true }); nums.Controls.Add(n); }
        Add("X", _x); Add("Y", _y); Add("W", _w); Add("H", _h);
        if (current is { } c) { _x.Value = c.X; _y.Value = c.Y; _w.Value = c.W; _h.Value = c.H; }
        foreach (var r in saved) _saved.Items.Add(r);
        _saved.SelectedIndexChanged += (_, _) => {
            if (_saved.SelectedItem is StoredRegion r) { _x.Value = r.X; _y.Value = r.Y; _w.Value = r.Width; _h.Value = r.Height; }
        };
        var btns = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 40, Padding = new Padding(6) };
        var done = new Button { Text = "Done", DialogResult = DialogResult.OK, Width = 90 };
        var reset = new Button { Text = "Reset (full window)", Width = 130 };
        reset.Click += (_, _) => { ResetRequested = true; DialogResult = DialogResult.OK; Close(); };
        var save = new Button { Text = "Save region", Width = 100 };
        save.Click += (_, _) => {
            string name = PromptText("Region name:", $"Region {SavedRegions.Count + 1}");
            if (name is null) return;
            var r = new StoredRegion { Name = name, X = (int)_x.Value, Y = (int)_y.Value, Width = (int)_w.Value, Height = (int)_h.Value };
            SavedRegions.Add(r); _saved.Items.Add(r); _saved.SelectedItem = r;
        };
        var del = new Button { Text = "Delete", Width = 70 };
        del.Click += (_, _) => {
            if (_saved.SelectedItem is StoredRegion r) { SavedRegions.Remove(r); _saved.Items.Remove(r); }
        };
        btns.Controls.Add(done); btns.Controls.Add(reset); btns.Controls.Add(save); btns.Controls.Add(del);
        _cur.Text = current is { } cc ? $"Current region: X={cc.X} Y={cc.Y} W={cc.W} H={cc.H}" : "Current region: full window";
        Controls.Add(btns); Controls.Add(nums);
        Controls.Add(new Label { Text = "Saved regions:", Dock = DockStyle.Top, AutoSize = true });
        Controls.Add(_saved); Controls.Add(_cur);
        Controls.Add(new Label { Text = "Tip: drag on the clone window to draw a region.", Dock = DockStyle.Top, AutoSize = true });
        done.Click += (_, _) => Region = ((int)_x.Value, (int)_y.Value, Math.Max(1, (int)_w.Value), Math.Max(1, (int)_h.Value));
        AcceptButton = done;
        Theme.StyleButtons(this, done); Theme.Darken(this);
    }
    string? PromptText(string label, string def) {
        using var f = new Form { Text = "OnTopReplica", Width = 340, Height = 125, StartPosition = FormStartPosition.CenterParent, TopMost = true };
        var tb = new TextBox { Text = def, Dock = DockStyle.Top };
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Dock = DockStyle.Bottom };
        f.Controls.Add(ok); f.Controls.Add(new Label { Text = label, Dock = DockStyle.Top }); f.Controls.Add(tb);
        Theme.StyleButtons(f, ok); Theme.Darken(f);
        return f.ShowDialog(this) == DialogResult.OK ? tb.Text.Trim() : null;
    }
}

/// <summary>Group-switch picker: clone automatically follows the least-recently-used window in the group.</summary>
sealed class GroupSwitchDialog : Form {
    readonly CheckedListBox _list = new() { Dock = DockStyle.Fill, CheckOnClick = true };
    public List<WindowInfo> SelectedWindows { get; } = new();
    sealed class TitleItem(WindowInfo w) { public WindowInfo W = w; public override string ToString() => W.Title; }

    public GroupSwitchDialog(List<WindowInfo> windows, HashSet<long> preselected) {
        Text = "Group switch mode"; Width = 480; Height = 360; ShowInTaskbar = true;
        foreach (var w in windows) {
            int i = _list.Items.Add(new TitleItem(w));
            if (preselected.Contains(w.Hwnd)) _list.SetItemChecked(i, true);
        }
        var btns = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 40, Padding = new Padding(6) };
        var enable = new Button { Text = "Enable", Width = 90 };
        enable.Click += (_, _) => {
            foreach (var o in _list.CheckedItems) if (o is TitleItem t) SelectedWindows.Add(t.W);
            DialogResult = DialogResult.OK; Close();
        };
        var disable = new Button { Text = "Disable", Width = 90 };
        disable.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        btns.Controls.Add(disable); btns.Controls.Add(enable);
        Controls.Add(new Label { Text = "Select windows to track. When you activate one, the clone switches to the least recently used one.", Dock = DockStyle.Top, AutoSize = true });
        Controls.Add(_list); Controls.Add(btns);
        Theme.StyleButtons(this, enable); Theme.Darken(this);
    }
}

/// <summary>TextBox that captures a key combination (like the original HotKeyTextBox) instead of typing it.</summary>
sealed class HotKeyTextBox : TextBox {
    protected override void OnKeyDown(KeyEventArgs e) {
        e.SuppressKeyPress = true;
        if (e.KeyCode is Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LWin or Keys.RWin) return;
        uint mods = 0;
        if (e.Control) mods |= OnTopReplica.Core.Services.HotKeyParser.MOD_CONTROL;
        if (e.Alt) mods |= OnTopReplica.Core.Services.HotKeyParser.MOD_ALT;
        if (e.Shift) mods |= OnTopReplica.Core.Services.HotKeyParser.MOD_SHIFT;
        Text = OnTopReplica.Core.Services.HotKeyParser.Format(mods, (uint)e.KeyCode);
    }
}

/// <summary>Options: hotkeys, restore behaviour, tray/keeper/borderless defaults.</summary>
sealed class OptionsDialog : Form {
    public TextBox TxtShowHide = new HotKeyTextBox() { Width = 170 };
    public TextBox TxtClone = new HotKeyTextBox() { Width = 170 };
    public TextBox TxtClickThrough = new HotKeyTextBox() { Width = 170 };
    public CheckBox ChkRestoreWindow = new() { Text = "Remember last cloned window" };
    public CheckBox ChkRestoreSize = new() { Text = "Remember window position and size" };
    public CheckBox ChkCloseToTray = new() { Text = "Close button hides to tray" };
    public CheckBox ChkBorderless = new() { Text = "Borderless clone window" };
    public ComboBox CmbLanguage = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170 };

    public OptionsDialog(AppSettings s) {
        Text = "Options"; Width = 380; Height = 380; ShowInTaskbar = true;
        TxtShowHide.Text = s.HotkeyToggleVisible; TxtClone.Text = s.HotkeyCloneForeground; TxtClickThrough.Text = s.HotkeyToggleClickThrough;
        ChkRestoreWindow.Checked = s.RememberLastWindow; ChkRestoreSize.Checked = s.RestoreSizeAndPosition;
        ChkCloseToTray.Checked = s.CloseToTray; ChkBorderless.Checked = s.Borderless;
        foreach (var c in new[] { "", "en-US", "de-DE", "fr-FR", "es-ES", "it-IT", "pt-BR", "pl-PL", "ja-JP", "zh-CN" })
            CmbLanguage.Items.Add(c.Length == 0 ? "(system default)" : c);
        CmbLanguage.SelectedIndex = Math.Max(0, CmbLanguage.FindStringExact(s.Language.Length == 0 ? "(system default)" : s.Language));
        var panel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10) };
        int y = 10;
        void AddRow(string label, Control c) {
            var l = new Label { Text = label, Location = new Point(10, y + 3), AutoSize = true, Width = 170 };
            c.Location = new Point(185, y);
            panel.Controls.Add(l); panel.Controls.Add(c); y += 30;
        }
        AddRow("Show/hide hotkey:", TxtShowHide);
        AddRow("Clone foreground:", TxtClone);
        AddRow("Toggle click-through:", TxtClickThrough);
        AddRow("Language (restart):", CmbLanguage);
        y += 6;
        foreach (var chk in new[] { ChkRestoreWindow, ChkRestoreSize, ChkCloseToTray, ChkBorderless }) {
            chk.Location = new Point(10, y); chk.AutoSize = true; panel.Controls.Add(chk); y += 26;
        }
        var btns = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 40, Padding = new Padding(6) };
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Width = 90 };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Width = 90 };
        btns.Controls.Add(cancel); btns.Controls.Add(ok);
        Controls.Add(panel); Controls.Add(btns);
        AcceptButton = ok; CancelButton = cancel;
        Theme.StyleButtons(this, ok); Theme.Darken(this);
    }
}

sealed class AboutDialog : Form {
    readonly Label _status = new() { AutoSize = true, Text = "" };
    public AboutDialog() {
        Text = "About OnTopReplica"; Width = 420; Height = 240; ShowInTaskbar = true;
        var txt = new Label {
            Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(10),
            Text = "OnTopReplica 4.0 (.NET 8 rebuild)\nClone any window on top of others using DWM thumbnails.\n\nOriginal author: Lorenz Cuno Klopfenstein\nhttps://github.com/LorenzCK/OnTopReplica\nThis rebuild: .NET 8, MIT license (see LICENSE.txt).",
        };
        var btns = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 42, Padding = new Padding(8) };
        var upd = new Button { Text = "Check for updates", Width = 140 };
        upd.Click += async (_, _) => { upd.Enabled = false; _status.Text = "Checking…"; _status.Text = await UpdateChecker.CheckAsync(); upd.Enabled = true; };
        var close = new Button { Text = "Close", DialogResult = DialogResult.OK, Width = 90 };
        btns.Controls.Add(upd); btns.Controls.Add(close); btns.Controls.Add(_status);
        Controls.Add(txt); Controls.Add(btns);
        Theme.StyleButtons(this, upd); Theme.Darken(this);
    }
}

static class UpdateChecker {
    public static async Task<string> CheckAsync() {
        try {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("OnTopReplica-Updater");
            var rel = await http.GetFromJsonAsync<GitHubRelease>("https://api.github.com/repos/LorenzCK/OnTopReplica/releases/latest");
            if (rel is null) return "No releases found.";
            return $"Latest release: {rel.TagName} ({rel.Name})\n{rel.HtmlUrl}";
        } catch (Exception ex) { return $"Update check failed: {ex.Message}"; }
    }
    sealed class GitHubRelease {
        public string? TagName { get; set; } public string? Name { get; set; } public string? HtmlUrl { get; set; }
    }
}
