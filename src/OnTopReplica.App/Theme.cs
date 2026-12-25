using System.Windows.Forms;
using System.Drawing;
using System.Windows.Forms.Design;

namespace OnTopReplica.App;

/// <summary>Modern dark theme for menus and dialog buttons (replaces default grey WinForms chrome).</summary>
static class Theme {
    public static readonly Color Bg = Color.FromArgb(32, 33, 36);
    public static readonly Color Panel = Color.FromArgb(43, 44, 48);
    public static readonly Color Text = Color.FromArgb(242, 242, 242);
    public static readonly Color Muted = Color.FromArgb(180, 180, 185);
    public static readonly Color Accent = Color.FromArgb(15, 108, 189);      // primary buttons / hover
    public static readonly Color AccentHover = Color.FromArgb(23, 131, 221);
    public static readonly Color Border = Color.FromArgb(70, 71, 76);

    public static ToolStripRenderer MenuRenderer => new ModernMenuRenderer();

    sealed class ModernMenuRenderer : ToolStripProfessionalRenderer {
        public ModernMenuRenderer() : base(new ModernColors()) { }
        // Manual painting: the OS-themed menu surface ignores ProfessionalColorTable on Win11,
        // so draw background/selection ourselves for a consistent dark look.
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) {
            using var b = new SolidBrush(Bg);
            e.Graphics.FillRectangle(b, e.AffectedBounds);
        }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) {
            e.TextColor = !e.Item.Enabled ? Muted : Color.White;
            base.OnRenderItemText(e);
        }
        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e) {
            var r = new Rectangle(4, (e.Item.Height - 14) / 2, 14, 14);
            using (var b = new SolidBrush(Accent)) e.Graphics.FillRectangle(b, r);
            using var pen = new Pen(Color.White, 2f);
            e.Graphics.DrawLines(pen, new[] { new Point(r.X + 3, r.Y + 7), new Point(r.X + 6, r.Y + 10), new Point(r.X + 11, r.Y + 3) });
        }
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) {
            using var p = new Pen(Border);
            e.Graphics.DrawRectangle(p, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        }
        sealed class ModernColors : ProfessionalColorTable {
            public override Color MenuStripGradientBegin => Bg;
            public override Color MenuStripGradientEnd => Bg;
            public override Color ToolStripDropDownBackground => Bg;
            public override Color MenuItemBorder => Accent;
            public override Color MenuItemSelected => Accent;
            public override Color MenuItemSelectedGradientBegin => AccentHover;
            public override Color MenuItemSelectedGradientEnd => Accent;
            public override Color MenuBorder => Border;
            public override Color SeparatorDark => Border;
            public override Color SeparatorLight => Color.FromArgb(55, 56, 60);
            public override Color ImageMarginGradientBegin => Bg;
            public override Color ImageMarginGradientMiddle => Bg;
            public override Color ImageMarginGradientEnd => Bg;
        }
    }

    /// <summary>Flat modern button; primary = filled accent, secondary = dark with border.</summary>
    public static Button FlatButton(string text, bool primary = false, EventHandler? click = null) {
        var b = new Button {
            Text = text, FlatStyle = FlatStyle.Flat, AutoSize = false, Height = 30,
            Font = new Font("Segoe UI", 9.5f),
            BackColor = primary ? Accent : Panel,
            ForeColor = Color.White,
            UseVisualStyleBackColor = false,
        };
        b.FlatAppearance.BorderColor = primary ? Accent : Border;
        b.FlatAppearance.MouseOverBackColor = primary ? AccentHover : Color.FromArgb(55, 56, 62);
        b.FlatAppearance.MouseDownBackColor = primary ? Color.FromArgb(10, 84, 148) : Color.FromArgb(35, 36, 40);
        if (click is not null) b.Click += click;
        return b;
    }

    /// <summary>Restyle existing buttons flat; ones passed as <paramref name="primary"/> get the accent fill.</summary>
    public static void StyleButtons(Control root, params Button[] primary) {
        foreach (Control c in root.Controls) {
            if (c is Button b) {
                bool isPrimary = primary.Contains(b);
                b.FlatStyle = FlatStyle.Flat;
                b.Font = new Font("Segoe UI", 9.5f);
                b.BackColor = isPrimary ? Accent : Panel;
                b.ForeColor = Color.White;
                b.UseVisualStyleBackColor = false;
                b.FlatAppearance.BorderColor = isPrimary ? Accent : Border;
                b.FlatAppearance.MouseOverBackColor = isPrimary ? AccentHover : Color.FromArgb(55, 56, 62);
                b.FlatAppearance.MouseDownBackColor = isPrimary ? Color.FromArgb(10, 84, 148) : Color.FromArgb(35, 36, 40);
                if (b.Height < 28) b.Height = 30;
            }
            if (c.HasChildren) StyleButtons(c, primary);
        }
    }

    /// <summary>Apply dark theme to a dialog's controls recursively.</summary>
    public static void Darken(Control root) {
        root.BackColor = Bg; root.ForeColor = Text;
        root.Font = new Font("Segoe UI", 9.5f);
        foreach (Control c in root.Controls) {
            switch (c) {
                case Button b when b.FlatStyle != FlatStyle.Flat: break; // already styled via FlatButton
                case Button: break;
                case TextBox tb: tb.BackColor = Panel; tb.ForeColor = Text; tb.BorderStyle = BorderStyle.FixedSingle; break;
                case ComboBox cb: cb.BackColor = Panel; cb.ForeColor = Text; break;
                case CheckedListBox cl: cl.BackColor = Panel; cl.ForeColor = Text; cl.BorderStyle = BorderStyle.FixedSingle; break;
                case ListBox lb: lb.BackColor = Panel; lb.ForeColor = Text; lb.BorderStyle = BorderStyle.FixedSingle; break;
                case NumericUpDown nud: nud.BackColor = Panel; nud.ForeColor = Text; break;
                case CheckBox chk: chk.ForeColor = Text; chk.BackColor = Bg; break;
                case Label: c.ForeColor = Text; c.BackColor = Color.Transparent; break;
                case System.Windows.Forms.Panel or FlowLayoutPanel: c.BackColor = Bg; break;
            }
            if (c.HasChildren) Darken(c);
        }
    }
}
