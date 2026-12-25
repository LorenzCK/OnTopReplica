using OnTopReplica.Core.Models;
using OnTopReplica.Core.Native;
using OnTopReplica.Core.Services;
using Xunit;

public class DwmFlagTests {
    // Regression: wrong constants made clones silently black (S_OK but rect/visible ignored).
    [Fact] public void Flag_values_match_dwmapi_h() {
        Assert.Equal(0x01u, (uint)DwmThumbnailFlags.Destination);
        Assert.Equal(0x02u, (uint)DwmThumbnailFlags.Source);
        Assert.Equal(0x04u, (uint)DwmThumbnailFlags.Opacity);
        Assert.Equal(0x08u, (uint)DwmThumbnailFlags.Visible);
        Assert.Equal(0x10u, (uint)DwmThumbnailFlags.SourceClientAreaOnly);
    }
}

public class GeometryTests {
    [Fact] public void Fit_preserves_aspect_and_centers() {
        var f = Geometry.Fit(1920, 1080, 640, 480);
        Assert.Equal(640, f.W); Assert.Equal(360, f.H); Assert.Equal(0, f.X); Assert.Equal(60, f.Y);
    }
    [Fact] public void ClientToSource_maps_and_clamps() {
        var fit = Geometry.Fit(1000, 500, 500, 500); // 500x250 at y=125
        Assert.Equal((500, 250), Geometry.ClientToSource(250, 250, fit, 1000, 500));
        Assert.Equal((0, 0), Geometry.ClientToSource(-50, -50, fit, 1000, 500));
        Assert.Equal((1000, 500), Geometry.ClientToSource(9999, 9999, fit, 1000, 500));
    }
    [Fact] public void ParkingSliver_is_inside_given_area() {
        // Regression: sliver was parked at the full monitor's bottom-right, under the taskbar,
        // so browsers kept the parked window occluded and the clone froze after Alt-Tab.
        var work = new WindowRect(0, 0, 1920, 1040); // 1080p monitor minus 40px taskbar
        var (x, y) = Geometry.ParkingSliver(work);
        Assert.Equal((1904, 1024), (x, y));
        Assert.Equal((-32000, -32000), Geometry.ParkingSliver(new WindowRect(0, 0, 0, 0)));
    }
    [Fact] public void ParkingRect_avoids_clone_rect() {
        var work = new WindowRect(0, 0, 1920, 1040);
        var cloneTopRight = new WindowRect(1280, 0, 640, 400);
        Assert.Equal((0, 770), Geometry.ParkingRect(work, 480, 270, cloneTopRight)); // bottom-left preferred
        var cloneBottom = new WindowRect(0, 640, 1920, 400); // both bottom corners covered
        Assert.Equal((0, 0), Geometry.ParkingRect(work, 480, 270, cloneBottom)); // top-left free
    }
    [Fact] public void ParkingSliver_avoids_clone_rect() {
        var work = new WindowRect(0, 0, 1920, 1040);
        var cloneBottomRight = new WindowRect(1280, 640, 640, 400); // covers bottom-right corner
        var (x, y) = Geometry.ParkingSliver(work, cloneBottomRight);
        Assert.Equal((1904, 0), (x, y)); // falls back to top-right corner
    }
    [Fact] public void ClampCrop_stays_in_bounds() {
        var c = Geometry.ClampCrop(900, 400, 500, 500, 1000, 500);
        Assert.Equal(100, c.W); Assert.Equal(100, c.H);
    }
}

public class SnapCornerTests {
    [Fact] public void Corners_are_flush_with_area_edges() {
        // area 0,0 1920x1080 (physical), window 640x400
        Assert.Equal((0, 0), Geometry.SnapToCorner(0, 0, 1920, 1080, 640, 400, SnapCorner.TopLeft));
        Assert.Equal((1280, 0), Geometry.SnapToCorner(0, 0, 1920, 1080, 640, 400, SnapCorner.TopRight));
        Assert.Equal((0, 680), Geometry.SnapToCorner(0, 0, 1920, 1080, 640, 400, SnapCorner.BottomLeft));
        Assert.Equal((1280, 680), Geometry.SnapToCorner(0, 0, 1920, 1080, 640, 400, SnapCorner.BottomRight));
        Assert.Equal((640, 340), Geometry.SnapToCorner(0, 0, 1920, 1080, 640, 400, SnapCorner.Center));
    }
    [Fact] public void Offset_monitor_and_oversized_window() {
        Assert.Equal((1920, 0), Geometry.SnapToCorner(1920, 0, 1920, 1080, 640, 400, SnapCorner.TopLeft));
        Assert.Equal((0, 0), Geometry.SnapToCorner(0, 0, 800, 600, 1920, 1080, SnapCorner.BottomRight));
    }
}

public class CliOptionsTests {
    [Fact] public void Parses_original_style_args() {
        var o = CliOptions.Parse(new[] { "--windowTitle=Note", "--size=640x400", "--screenPosition=BR", "-o", "128", "--chromeOff", "--clickForwarding" });
        Assert.Equal("Note", o.WindowTitle);
        Assert.Equal((640, 400), o.Size);
        Assert.Equal(SnapCorner.BottomRight, o.ScreenPosition);
        Assert.Equal(128, (int)o.Opacity); Assert.True(o.OpacitySet);
        Assert.True(o.ChromeOff); Assert.True(o.ClickForwarding);
    }
    [Fact] public void Parses_region_padding_and_position() {
        var o = CliOptions.Parse(new[] { "--region=1,2,300,200", "--position=10,20", "--padding=5,5,5,5", "--fs" });
        Assert.Equal((1, 2, 300, 200), o.Region);
        Assert.Equal((10, 20), o.Position);
        Assert.Equal((5, 5, 5, 5), o.Padding);
        Assert.True(o.Fullscreen);
    }
    [Fact] public void Help_and_errors() {
        Assert.True(CliOptions.Parse(new[] { "--help" }).ShowHelp);
        Assert.NotNull(CliOptions.Parse(new[] { "--bogus" }).Error);
    }
}

public class AspectTests {
    [Fact] public void HeightForWidth_matches_169() => Assert.Equal(1080, Geometry.HeightForWidth(1920, 1920.0 / 1080));
    [Fact] public void WidthForHeight_matches_169() => Assert.Equal(1920, Geometry.WidthForHeight(1080, 1920.0 / 1080));
    [Fact] public void Nonpositive_aspect_is_safe() { Assert.Equal(100, Geometry.HeightForWidth(100, 0)); Assert.Equal(100, Geometry.WidthForHeight(100, -1)); }
}

public class HotKeyTests {
    [Theory]
    [InlineData("Ctrl+Alt+T", 0x0003u, (uint)'T')]
    [InlineData("ctrl+shift+F5", 0x0006u, (uint)0x74u)]
    [InlineData("Alt+1", 0x0001u, (uint)'1')]
    public void Parse_ok(string s, uint mods, uint vk) {
        Assert.True(HotKeyParser.TryParse(s, out var m, out var v));
        Assert.Equal(mods, m); Assert.Equal(vk, v);
    }
    [Theory] [InlineData("")] [InlineData("Ctrl+")] [InlineData("Bogus+Alt")] [InlineData("Ctrl")]
    public void Parse_bad(string s) => Assert.False(HotKeyParser.TryParse(s, out _, out _));
    [Fact] public void Roundtrip() {
        Assert.True(HotKeyParser.TryParse("Ctrl+Alt+T", out var m, out var v));
        Assert.Equal("Ctrl+Alt+T", HotKeyParser.Format(m, v));
    }
}

public class StoreTests : IDisposable {
    readonly string _dir = Path.Combine(Path.GetTempPath(), "otr-tests-" + Guid.NewGuid());
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    [Fact] public void Settings_roundtrip_preserves_scene_state() {
        var store = new SettingsStore(Path.Combine(_dir, "settings.json"));
        var s = store.Load();
        s.CloseToTray = false;
        s.Scenes.Add(Scene.Snapshot("Work", 10, 20, 800, 450, 0.5, true, "Notepad", "Notepad", 42, (5, 5, 100, 50)));
        store.Save(s);
        var back = store.Load();
        Assert.False(back.CloseToTray);
        var sc = Assert.Single(back.Scenes);
        Assert.Equal("Work", sc.Name); Assert.Equal(0.5, sc.Opacity); Assert.True(sc.ClickThrough);
        Assert.Equal("Notepad", sc.SourceTitle); Assert.Equal(42, sc.SourceHwnd);
        Assert.True(sc.HasCrop); Assert.Equal(100, sc.CropWidth);
    }

    [Fact] public void Corrupt_file_falls_back_and_backs_up() {
        Directory.CreateDirectory(_dir);
        var p = Path.Combine(_dir, "settings.json"); File.WriteAllText(p, "{not json!!");
        var s = new SettingsStore(p).Load();
        Assert.NotNull(s); Assert.True(File.Exists(p + ".corrupt"));
    }
}

sealed class FakeManipulator : ISourceManipulator {
    public bool Minimized, Alive = true, Occluded, Foreground;
    public List<string> Calls = new();
    public bool IsMinimized(IntPtr h) => Minimized;
    public bool IsOccluded(IntPtr h) => Occluded;
    public bool IsForegroundActive(IntPtr h) => Foreground;
    public bool IsAlive(IntPtr h) => Alive;
    public WindowRect Rect = new(100, 100, 800, 600);
    public WindowRect GetRect(IntPtr h) => Rect;
    public void RestoreAndHideOffscreen(IntPtr h, WindowRect o) => Calls.Add("hide");
    public void RestoreOriginal(IntPtr h, WindowRect o) { Calls.Add("restore"); Assert.Equal(100, o.X); }
}

public class KeeperTests {
    [Fact] public void Minimized_source_is_kept_alive_once_then_restored() {
        var fake = new FakeManipulator { Minimized = true };
        IntPtr h = (IntPtr)1234;
        using var k = new SourceWindowKeeper(() => h, fake, poll: false) { Enabled = true };
        k.Poll(); k.Poll(); // second poll must not re-hide
        Assert.True(k.IsKeepingAlive); Assert.Equal(new[] { "hide" }, fake.Calls);
        k.Release();
        Assert.Equal(new[] { "hide", "restore" }, fake.Calls);
    }
    [Fact] public void Disabled_keeper_does_nothing() {
        var fake = new FakeManipulator { Minimized = true };
        using var k = new SourceWindowKeeper(() => (IntPtr)1, fake, poll: false) { Enabled = false };
        k.Poll(); Assert.False(k.IsKeepingAlive); Assert.Empty(fake.Calls);
    }
    [Fact] public void Occluded_source_is_kept_alive_and_foreground_releases() {
        var fake = new FakeManipulator();
        var h = (IntPtr)77;
        using var k = new SourceWindowKeeper(() => h, fake, poll: false) { Enabled = true };
        k.Poll(); // seen visible first
        fake.Occluded = true;
        k.Poll();
        Assert.True(k.IsKeepingAlive); Assert.Equal(new[] { "hide" }, fake.Calls);
        // immediate foreground = keep-time race, must not release yet
        fake.Foreground = true; fake.Occluded = false;
        k.Poll();
        Assert.True(k.IsKeepingAlive);
        Thread.Sleep(2100);
        k.Poll();
        Assert.False(k.IsKeepingAlive);
        Assert.Equal(new[] { "hide", "restore" }, fake.Calls);
    }
    [Fact] public void Occluded_before_ever_visible_does_not_park() {
        var fake = new FakeManipulator { Occluded = true };
        using var k = new SourceWindowKeeper(() => (IntPtr)5, fake, poll: false) { Enabled = true };
        k.Poll();
        Assert.False(k.IsKeepingAlive); Assert.Empty(fake.Calls);
    }
    [Fact] public void Merely_backgrounded_source_is_left_alone() {
        // Regression (original app worked by never touching the source): losing focus on Alt-Tab
        // while still visible must not park/move the window — a registered DWM thumbnail alone
        // keeps the browser rendering.
        var fake = new FakeManipulator { Foreground = false, Occluded = false, Minimized = false };
        using var k = new SourceWindowKeeper(() => (IntPtr)31, fake, poll: false) { Enabled = true };
        k.Poll(); k.Poll();
        Assert.False(k.IsKeepingAlive); Assert.Empty(fake.Calls);
    }
    [Fact] public void Iconic_rect_is_never_a_park_target() {
        // Regression from user log: parked with orig=(-32000,-32000,643,159) (the minimized rect),
        // which later "restored" the window off-screen.
        var fake = new FakeManipulator { Minimized = true, Rect = new WindowRect(-32000, -32000, 643, 159) };
        using var k = new SourceWindowKeeper(() => (IntPtr)41, fake, poll: false) { Enabled = true };
        k.Poll();
        Assert.False(k.IsKeepingAlive); Assert.Empty(fake.Calls);
    }
    [Fact] public void Dead_source_releases() {
        var fake = new FakeManipulator { Minimized = true };
        var h = (IntPtr)9;
        using var k = new SourceWindowKeeper(() => h, fake, poll: false) { Enabled = true };
        k.TryKeep(h); fake.Alive = false; k.Poll();
        Assert.False(k.IsKeepingAlive);
    }
}

public class LogTests : IDisposable {
    readonly string _p = Path.Combine(Path.GetTempPath(), "otr-log-" + Guid.NewGuid() + ".log");
    [Fact] public void Writes_and_never_throws() {
        var l = new SimpleLog(_p); l.Write("hello"); l.WriteException("x", new InvalidOperationException("boom"));
        var t = File.ReadAllText(_p); Assert.Contains("hello", t); Assert.Contains("boom", t);
    }
    public void Dispose() { try { File.Delete(_p); } catch { } }
}
