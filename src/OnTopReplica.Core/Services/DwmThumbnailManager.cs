using OnTopReplica.Core.Native;

namespace OnTopReplica.Core.Services;

public sealed class ThumbnailException(string message, int hr) : Exception(message) { public int HResultCode => hr; }

/// <summary>Single owner of the DWM thumbnail P/Invoke lifecycle (register / update / unregister).</summary>
public interface IThumbnailService : IDisposable {
    bool IsRegistered { get; }
    (int W, int H) SourceSize { get; }
    void Register(IntPtr destination, IntPtr source);
    void Update(RectNative destination, RectNative source, byte opacity, bool visible = true);
}

public sealed class DwmThumbnailManager : IThumbnailService {
    IntPtr _thumb;
    public bool IsRegistered => _thumb != IntPtr.Zero;

    public (int W, int H) SourceSize {
        get {
            if (!IsRegistered || DwmApi.DwmQueryThumbnailSourceSize(_thumb, out var s) != 0) return (0, 0);
            return (s.Cx, s.Cy);
        }
    }

    public void Register(IntPtr destination, IntPtr source) {
        Unregister();
        int hr = DwmApi.DwmRegisterThumbnail(destination, source, out _thumb);
        if (hr != 0) { _thumb = IntPtr.Zero; throw new ThumbnailException($"DwmRegisterThumbnail failed (0x{hr:X8}). The window may be elevated or already closed.", hr); }
    }

    public void Update(RectNative destination, RectNative source, byte opacity, bool visible = true) {
        if (!IsRegistered) return;
        // Match the original app (WindowsFormsAero Thumbnail.Update(dest, source, opacity,
        // visible: true, onlyClientArea: true)): client-area-only source, visible, full opacity.
        // This is the parameter set proven to keep the source compositing after Alt-Tab.
        var p = new DwmThumbnailProperties {
            Flags = DwmThumbnailFlags.Destination | DwmThumbnailFlags.Source | DwmThumbnailFlags.Opacity | DwmThumbnailFlags.Visible | DwmThumbnailFlags.SourceClientAreaOnly,
            Destination = destination, Source = source, Opacity = opacity, FVisible = visible, FSourceClientAreaOnly = true,
        };
        int hr = DwmApi.DwmUpdateThumbnailProperties(_thumb, ref p);
        if (hr != 0) throw new ThumbnailException($"DwmUpdateThumbnailProperties failed (0x{hr:X8}).", hr);
    }

    void Unregister() { if (IsRegistered) { DwmApi.DwmUnregisterThumbnail(_thumb); _thumb = IntPtr.Zero; } }
    public void Dispose() => Unregister();
}

public enum SnapCorner { TopLeft, TopRight, BottomLeft, BottomRight, Center }

public static class Geometry {
    /// <summary>Fit <paramref name="source"/> inside <paramref name="dest"/> preserving aspect; returns dest-relative rect.</summary>
    public static (int X, int Y, int W, int H) Fit(int sw, int sh, int dw, int dh) {
        if (sw <= 0 || sh <= 0 || dw <= 0 || dh <= 0) return (0, 0, dw, dh);
        double scale = Math.Min((double)dw / sw, (double)dh / sh);
        int w = Math.Max(1, (int)Math.Round(sw * scale)), h = Math.Max(1, (int)Math.Round(sh * scale));
        return ((dw - w) / 2, (dh - h) / 2, w, h);
    }

    /// <summary>Map a point on the (already aspect-fitted) thumbnail surface back to source-window pixels.</summary>
    public static (int X, int Y) ClientToSource(int px, int py, (int X, int Y, int W, int H) fitted, int sw, int sh) {
        if (fitted.W <= 0 || fitted.H <= 0 || sw <= 0 || sh <= 0) return (0, 0);
        double fx = Math.Clamp((px - fitted.X) / (double)fitted.W, 0, 1);
        double fy = Math.Clamp((py - fitted.Y) / (double)fitted.H, 0, 1);
        return ((int)Math.Round(fx * sw), (int)Math.Round(fy * sh));
    }

    /// <summary>Top-left corner that places a window flush in a corner/center of <paramref name="area"/> (physical px).</summary>
    public static (int X, int Y) SnapToCorner(int areaX, int areaY, int areaW, int areaH, int winW, int winH, SnapCorner corner) {
        int x = corner is SnapCorner.TopRight or SnapCorner.BottomRight ? areaX + Math.Max(0, areaW - winW) : areaX;
        int y = corner is SnapCorner.BottomLeft or SnapCorner.BottomRight ? areaY + Math.Max(0, areaH - winH) : areaY;
        if (corner == SnapCorner.Center) {
            x = areaX + Math.Max(0, (areaW - winW) / 2);
            y = areaY + Math.Max(0, (areaH - winH) / 2);
        }
        return (x, y);
    }

    /// <summary>Client height matching <paramref name="clientW"/> at the given aspect (w/h); avoids letterbox bars.</summary>
    public static int HeightForWidth(int clientW, double aspect) =>
        aspect <= 0 ? clientW : Math.Max(1, (int)Math.Round(clientW / aspect));

    public static int WidthForHeight(int clientH, double aspect) =>
        aspect <= 0 ? clientH : Math.Max(1, (int)Math.Round(clientH * aspect));

    /// <summary>Top-left parking the window so only a 16x16 sliver shows at the area's bottom-right
    /// (area must be a taskbar-free work rect, or the sliver ends up clipped under the taskbar).</summary>
    public static (int X, int Y) ParkingSliver(WindowRect area) => ParkingSliver(area, default);

    /// <summary>Like <see cref="ParkingSliver(WindowRect)"/>, but picks the first corner whose sliver
    /// does not intersect <paramref name="avoid"/> (the clone window — a sliver parked underneath the
    /// topmost clone is occluded again and the browser still throttles).</summary>
    public static (int X, int Y) ParkingSliver(WindowRect area, WindowRect avoid) {
        if (area.Width <= 0) return (-32000, -32000);
        (int X, int Y)[] corners = [
            (area.X + area.Width - 16, area.Y + area.Height - 16),
            (area.X + area.Width - 16, area.Y),
            (area.X, area.Y + area.Height - 16),
            (area.X, area.Y),
        ];
        foreach (var c in corners) {
            bool hits = avoid.Width > 0 && avoid.Height > 0
                && c.X < avoid.Right && c.X + 16 > avoid.X && c.Y < avoid.Bottom && c.Y + 16 > avoid.Y;
            if (!hits) return c;
        }
        return corners[0];
    }

    /// <summary>Rect of size <paramref name="w"/>x<paramref name="h"/> in the first work-area corner
    /// (BR, BL, TR, TL) that does not intersect <paramref name="avoid"/> (the clone window).</summary>
    public static (int X, int Y) ParkingRect(WindowRect area, int w, int h, WindowRect avoid) {
        if (area.Width <= 0) return (-32000, -32000);
        w = Math.Min(w, area.Width); h = Math.Min(h, area.Height);
        // Bottom-left first: empirically the corner where a parked (small topmost) browser
        // resumes rendering; bottom edge aligns with the work-area bottom (above taskbar).
        (int X, int Y)[] corners = [
            (area.X, area.Y + area.Height - h),
            (area.X + area.Width - w, area.Y + area.Height - h),
            (area.X, area.Y),
            (area.X + area.Width - w, area.Y),
        ];
        foreach (var c in corners) {
            bool hits = avoid.Width > 0 && avoid.Height > 0
                && c.X < avoid.Right && c.X + w > avoid.X && c.Y < avoid.Bottom && c.Y + h > avoid.Y;
            if (!hits) return c;
        }
        return corners[0];
    }

    public static (int X, int Y, int W, int H) ClampCrop(int x, int y, int w, int h, int sw, int sh) {
        x = Math.Clamp(x, 0, Math.Max(0, sw - 1)); y = Math.Clamp(y, 0, Math.Max(0, sh - 1));
        w = Math.Clamp(w, 1, sw - x); h = Math.Clamp(h, 1, sh - y);
        return (x, y, w, h);
    }
}
