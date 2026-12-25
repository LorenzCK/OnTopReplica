namespace OnTopReplica.Core.Models;

/// <summary>Full persisted scene state: geometry, appearance, source identity and crop (PR #195 idea).</summary>
public sealed class Scene {
    public string Name { get; set; } = "";
    public int WindowX { get; set; } public int WindowY { get; set; }
    public int WindowWidth { get; set; } = 640; public int WindowHeight { get; set; } = 400;
    public double Opacity { get; set; } = 1.0;
    public bool ClickThrough { get; set; }
    public bool Borderless { get; set; }
    public bool ClickForwarding { get; set; }
    public bool KeepAspectRatio { get; set; } = true;
    public string? PositionLock { get; set; }
    public string SourceTitle { get; set; } = "";
    public string SourceClass { get; set; } = "";
    public long SourceHwnd { get; set; }
    public int? CropX { get; set; } public int? CropY { get; set; }
    public int? CropWidth { get; set; } public int? CropHeight { get; set; }
    public bool HasCrop => CropX is not null && CropWidth is { } w && w > 0;

    public static Scene Snapshot(string name, int x, int y, int w, int h, double opacity, bool clickThrough,
        string title, string cls, long hwnd, (int X, int Y, int W, int H)? crop, bool borderless = false, bool keepAspect = true) => new() {
        Name = name, WindowX = x, WindowY = y, WindowWidth = w, WindowHeight = h,
        Opacity = opacity, ClickThrough = clickThrough, Borderless = borderless, KeepAspectRatio = keepAspect,
        SourceTitle = title, SourceClass = cls, SourceHwnd = hwnd,
        CropX = crop?.X, CropY = crop?.Y, CropWidth = crop?.W, CropHeight = crop?.H,
    };
}

/// <summary>Named crop region (original app's SavedRegions).</summary>
public sealed class StoredRegion {
    public string Name { get; set; } = "";
    public int X { get; set; } public int Y { get; set; }
    public int Width { get; set; } public int Height { get; set; }
    public override string ToString() => Name;
}

public sealed class AppSettings {
    public Scene LastScene { get; set; } = new() { Name = "Last session" };
    public List<Scene> Scenes { get; set; } = new();
    public bool CloseToTray { get; set; } = true;
    public bool RememberLastWindow { get; set; } = true;
    public bool RestoreSizeAndPosition { get; set; } = true;
    public string FullscreenMode { get; set; } = "Standard"; // Standard | Fullscreen | AllScreens
    public List<StoredRegion> SavedRegions { get; set; } = new();
    public bool Borderless { get; set; }
    public bool KeepAspectRatio { get; set; } = true;
    public bool KeepSourceAliveWhenMinimized { get; set; } = true;
    public bool StartWithWindows { get; set; }
    public string HotkeyToggleVisible { get; set; } = "Ctrl+Alt+T";
    public string HotkeyCloneForeground { get; set; } = "Ctrl+Alt+C";
    public string HotkeyToggleClickThrough { get; set; } = "Ctrl+Alt+H";
    public string Language { get; set; } = ""; // empty = system culture
}
