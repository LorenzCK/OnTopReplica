namespace OnTopReplica.Core.Services;

/// <summary>Command-line options, compatible with the original OnTopReplica CLI (StartupOptions.Factory).</summary>
public sealed class CliOptions {
    public long? WindowId { get; private set; }
    public string? WindowTitle { get; private set; }
    public string? WindowClass { get; private set; }
    public bool MustBeVisible { get; private set; }
    public (int W, int H)? Size { get; private set; }
    public int? Width { get; private set; }
    public int? Height { get; private set; }
    public (int X, int Y)? Position { get; private set; }
    public SnapCorner? ScreenPosition { get; private set; }
    public (int X, int Y, int W, int H)? Region { get; private set; }
    public (int L, int T, int R, int B)? Padding { get; private set; }
    public byte Opacity { get; private set; } = 255;
    public bool OpacitySet { get; private set; }
    public bool ClickForwarding { get; private set; }
    public bool ClickThrough { get; private set; }
    public bool ChromeOff { get; private set; }
    public bool Fullscreen { get; private set; }
    public bool ShowHelp { get; private set; }
    public string? Error { get; private set; }

    public static CliOptions Parse(string[] args) {
        var o = new CliOptions();
        for (int i = 0; i < args.Length; i++) {
            var a = args[i];
            string? Val() => i + 1 < args.Length ? args[++i] : null;
            // support --opt=value and --opt value, single/double dash
            string name = a.TrimStart('-');
            string? inline = null;
            int eq = name.IndexOf('=');
            if (eq >= 0) { inline = name[(eq + 1)..]; name = name[..eq]; }
            string? V() => inline ?? Val();
            try {
                switch (name.ToLowerInvariant()) {
                    case "h": case "help": case "?": o.ShowHelp = true; break;
                    case "windowid": if (long.TryParse(V(), out var id)) { o.WindowId = id; o.WindowTitle = o.WindowClass = null; } else o.Error = $"Invalid windowId value (arg {i})"; break;
                    case "windowtitle": o.WindowTitle = V(); o.WindowId = null; o.WindowClass = null; break;
                    case "windowclass": o.WindowClass = V(); o.WindowId = null; o.WindowTitle = null; break;
                    case "v": case "visible": o.MustBeVisible = true; break;
                    case "size": o.Size = ParsePair(V()); break;
                    case "width": o.Width = int.TryParse(V(), out var w) ? w : null; break;
                    case "height": o.Height = int.TryParse(V(), out var h) ? h : null; break;
                    case "position": o.Position = ParsePair(V()); o.ScreenPosition = null; break;
                    case "screenposition": o.ScreenPosition = ParseSnap(V()); o.Position = null; break;
                    case "r": case "region": o.Region = ParseQuad(V()); break;
                    case "p": case "padding": var p = ParseQuad(V()); if (p is { } q) o.Padding = (q.X, q.Y, q.W, q.H); break;
                    case "o": case "opacity": if (byte.TryParse(V(), out var op)) { o.Opacity = op; o.OpacitySet = true; } break;
                    case "clickforwarding": o.ClickForwarding = true; break;
                    case "clickthrough": o.ClickThrough = true; break;
                    case "chromeoff": case "borderless": o.ChromeOff = true; break;
                    case "fs": case "fullscreen": o.Fullscreen = true; break;
                    default: o.Error ??= $"Unknown option '{a}'"; break;
                }
            } catch (Exception ex) { o.Error ??= ex.Message; }
        }
        return o;
    }

    static (int, int)? ParsePair(string? s) {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var parts = s.Split(['x', ',', 'X'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 2 && int.TryParse(parts[0], out var a) && int.TryParse(parts[1], out var b) ? (a, b) : null;
    }
    static (int X, int Y, int W, int H)? ParseQuad(string? s) {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var parts = s.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 4 && parts.All(p => int.TryParse(p, out _))
            ? (int.Parse(parts[0]), int.Parse(parts[1]), int.Parse(parts[2]), int.Parse(parts[3])) : null;
    }
    public static SnapCorner? ParseSnap(string? s) => s?.Trim().ToUpperInvariant() switch {
        "TL" => SnapCorner.TopLeft, "TR" => SnapCorner.TopRight,
        "BL" => SnapCorner.BottomLeft, "BR" => SnapCorner.BottomRight,
        "C" => SnapCorner.Center, _ => null,
    };

    public static string HelpText => """
        OnTopReplica 4.0 command line options:
          --windowId=<HWND>        Window handle (decimal) to clone
          --windowTitle=<TITLE>    Partial title of window to clone
          --windowClass=<CLASS>    Class name of window to clone
          -v, --visible            Only clone visible windows
          --size=<W,H>             Clone window size (also --size=WxH)
          --width=<W> / --height=<H>
          --position=<X,Y>         Clone window position
          --screenPosition=<TL|TR|C|BL|BR>  Locked screen position
          --region=<X,Y,W,H>       Crop region of source (-r)
          --padding=<L,T,R,B>      Crop by padding inside source (-p)
          --opacity=<0-255>        Opacity (-o)
          --clickForwarding        Forward clicks to the source window
          --clickThrough           Clone window is click-through
          --chromeOff, --borderless  Hide title bar/border
          --fs, --fullscreen       Start fullscreen
          -h, --help               Show this help
        """;
}
