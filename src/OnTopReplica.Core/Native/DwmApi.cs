using System.Runtime.InteropServices;

namespace OnTopReplica.Core.Native;

[StructLayout(LayoutKind.Sequential)]
public struct RectNative { public int Left, Top, Right, Bottom; }

// DWM_TNP_* values from dwmapi.h. (Getting these wrong is silent: DwmUpdateThumbnailProperties
// still returns S_OK, it just ignores the rect/visibility you meant to set — black clone window.)
[Flags]
public enum DwmThumbnailFlags : uint {
    Destination = 0x00000001,
    Source = 0x00000002,
    Opacity = 0x00000004,
    Visible = 0x00000008,
    SourceClientAreaOnly = 0x00000010,
}

[StructLayout(LayoutKind.Sequential)]
public struct DwmThumbnailProperties {
    public DwmThumbnailFlags Flags;
    public RectNative Destination;
    public RectNative Source;
    public byte Opacity;
    [MarshalAs(UnmanagedType.Bool)] public bool FVisible;
    [MarshalAs(UnmanagedType.Bool)] public bool FSourceClientAreaOnly;
}

[StructLayout(LayoutKind.Sequential)]
public struct SizeNative { public int Cx, Cy; }

public static class DwmApi {
    [DllImport("dwmapi.dll")] public static extern int DwmRegisterThumbnail(IntPtr dest, IntPtr src, out IntPtr thumb);
    [DllImport("dwmapi.dll")] public static extern int DwmUnregisterThumbnail(IntPtr thumb);
    [DllImport("dwmapi.dll")] public static extern int DwmUpdateThumbnailProperties(IntPtr thumb, ref DwmThumbnailProperties props);
    [DllImport("dwmapi.dll")] public static extern int DwmQueryThumbnailSourceSize(IntPtr thumb, out SizeNative size);
}
