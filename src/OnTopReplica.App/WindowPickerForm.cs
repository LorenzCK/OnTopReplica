using OnTopReplica.Core.Native;

namespace OnTopReplica.App;

sealed class WindowPickerForm : Form {
    readonly ListBox _list = new() { Dock = DockStyle.Fill };
    readonly TextBox _filter = new() { Dock = DockStyle.Top, PlaceholderText = "Filter by title…" };
    List<WindowInfo> _all = new();
    sealed class Item(WindowInfo w) { public WindowInfo W = w; public override string ToString() => W.IsMinimized ? W.Title + "  (minimized)" : W.Title; }
    public WindowInfo? Selected => (_list.SelectedItem as Item)?.W;
    public IntPtr OwnerHwnd;

    public WindowPickerForm() {
        Text = "Select a window to clone"; Width = 520; Height = 380;
        // The clone window is always-on-top; a normal dialog would open (and stay) behind it.
        TopMost = true; ShowInTaskbar = true;
        StartPosition = FormStartPosition.CenterScreen;
        var host = new Panel { Dock = DockStyle.Fill };
        var btns = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 40, Padding = new Padding(6) };
        var ok = new Button { Text = "Clone", DialogResult = DialogResult.OK, Width = 90 };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Width = 90 };
        btns.Controls.Add(cancel); btns.Controls.Add(ok);
        host.Controls.Add(_list); host.Controls.Add(_filter); host.Controls.Add(btns);
        Controls.Add(host);
        AcceptButton = ok; CancelButton = cancel;
        _filter.TextChanged += (_, _) => RefreshList();
        _list.DoubleClick += (_, _) => { if (Selected is not null) { DialogResult = DialogResult.OK; Close(); } };
        RefreshWindows();
        Theme.StyleButtons(this, ok); Theme.Darken(this);
    }

    public void RefreshWindows() {
        _all = WindowApi.TopLevelWindows().Where(w => w.Handle != OwnerHwnd).ToList();
        RefreshList();
    }
    void RefreshList() {
        string f = _filter.Text.Trim();
        _list.Items.Clear();
        foreach (var w in _all.Where(w => f.Length == 0 || w.Title.Contains(f, StringComparison.OrdinalIgnoreCase)))
            _list.Items.Add(new Item(w));
        if (_list.Items.Count > 0) _list.SelectedIndex = 0;
    }
}
