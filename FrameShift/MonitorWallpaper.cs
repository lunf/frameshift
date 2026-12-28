using System.Runtime.InteropServices;
using FrameShift.Core;

namespace FrameShift;

/// <summary>Gives each monitor its own wallpaper through the Windows IDesktopWallpaper interface.</summary>
internal static class MonitorWallpaper
{
    private const int PositionFill = 4;
    private const int PositionSpan = 5;

    /// <summary>Connected monitors from left to right, or none if Windows cannot list them.</summary>
    public static IReadOnlyList<Display> GetDisplays()
    {
        try
        {
            return WithDesktop(desktop =>
            {
                var found = new List<(Rect Bounds, Display Display)>();
                Marshal.ThrowExceptionForHR(desktop.GetMonitorDevicePathCount(out var count));
                for (uint i = 0; i < count; i++)
                {
                    // Windows also lists monitors that are no longer connected; those have no usable bounds.
                    if (desktop.GetMonitorDevicePathAt(i, out var id) != 0 || string.IsNullOrEmpty(id) ||
                        desktop.GetMonitorRECT(id, out var bounds) != 0) continue;
                    var (width, height) = (bounds.Right - bounds.Left, bounds.Bottom - bounds.Top);
                    if (width > 0 && height > 0) found.Add((bounds, new(id, width, height)));
                }
                return found.OrderBy(m => m.Bounds.Left).ThenBy(m => m.Bounds.Top).Select(m => m.Display).ToList();
            });
        }
        catch (Exception ex) when (IsUnavailable(ex)) { return []; }
    }

    /// <summary>Shows one picture on every monitor, replacing any separate ones.</summary>
    public static bool TrySetAll(string imagePath)
    {
        try { return WithDesktop(desktop => desktop.SetWallpaper(null, imagePath)) >= 0; }
        catch (Exception ex) when (IsUnavailable(ex)) { return false; }
    }

    /// <summary>Sets each image on its monitor and returns the error codes of those that failed.</summary>
    public static IReadOnlyList<int> Set(IReadOnlyList<WallpaperImage> images) => WithDesktop(desktop =>
    {
        // "Span" stretches one picture across all monitors, which would defeat separate pictures.
        if (desktop.GetPosition(out var position) == 0 && position == PositionSpan) desktop.SetPosition(PositionFill);
        return images.Select(image => desktop.SetWallpaper(image.Display.Id, image.Path)).Where(result => result < 0).ToList();
    });

    private static bool IsUnavailable(Exception error) =>
        error is COMException or InvalidCastException or UnauthorizedAccessException or NotImplementedException;

    private static T WithDesktop<T>(Func<IDesktopWallpaper, T> work)
    {
        var desktop = (IDesktopWallpaper)new DesktopWallpaperClass();
        try { return work(desktop); }
        finally { Marshal.ReleaseComObject(desktop); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [ComImport, Guid("C2CF3110-460E-4FC1-B9D0-8A1C0C9CC4BD")]
    private class DesktopWallpaperClass;

    // Methods must stay in the order Windows declares them. Later ones that the app does not use are left out.
    [ComImport, Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDesktopWallpaper
    {
        [PreserveSig] int SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string? monitorId, [MarshalAs(UnmanagedType.LPWStr)] string wallpaper);
        [PreserveSig] int GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string? monitorId, [MarshalAs(UnmanagedType.LPWStr)] out string wallpaper);
        [PreserveSig] int GetMonitorDevicePathAt(uint index, [MarshalAs(UnmanagedType.LPWStr)] out string monitorId);
        [PreserveSig] int GetMonitorDevicePathCount(out uint count);
        [PreserveSig] int GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string monitorId, out Rect bounds);
        [PreserveSig] int SetBackgroundColor(uint color);
        [PreserveSig] int GetBackgroundColor(out uint color);
        [PreserveSig] int SetPosition(int position);
        [PreserveSig] int GetPosition(out int position);
    }
}
