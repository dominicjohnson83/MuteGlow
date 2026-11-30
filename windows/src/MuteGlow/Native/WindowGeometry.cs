using System;
using MuteGlow.Core;

namespace MuteGlow.App.Native;

/// <summary>Window geometry helpers shared by the Teams reader, the display metrics and the demo window.</summary>
internal static class WindowGeometry
{
    /// <summary>
    /// The window's visible frame in physical pixels. The DWM extended bounds exclude the invisible
    /// resize border Windows 10/11 adds around top-level windows, so the glow hugs what the user sees.
    /// </summary>
    public static RectI? FrameOf(IntPtr hwnd)
    {
        if (NativeMethods.DwmGetWindowAttribute(hwnd, NativeMethods.DWMWA_EXTENDED_FRAME_BOUNDS, out RECT r,
                System.Runtime.InteropServices.Marshal.SizeOf<RECT>()) == 0)
        {
            return ToRect(r);
        }
        return NativeMethods.GetWindowRect(hwnd, out r) ? ToRect(r) : null;
    }

    public static bool IsCloaked(IntPtr hwnd) =>
        NativeMethods.DwmGetWindowAttribute(hwnd, NativeMethods.DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0;

    public static RectI ToRect(RECT r) => new(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);

    public static RECT ToNative(RectI r) => new() { Left = r.X, Top = r.Y, Right = r.Right, Bottom = r.Bottom };
}

/// <summary>Display bounds, work area and DPI for the monitor that holds a window.</summary>
internal sealed class WindowsDisplayMetrics : IDisplayMetrics
{
    public DisplayInfo DisplayFor(RectI frame)
    {
        var rect = WindowGeometry.ToNative(frame);
        var monitor = NativeMethods.MonitorFromRect(ref rect, NativeMethods.MONITOR_DEFAULTTONEAREST);
        var info = new MONITORINFO { CbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
        if (monitor == IntPtr.Zero || !NativeMethods.GetMonitorInfo(monitor, ref info))
        {
            return new DisplayInfo(frame, frame, DisplayInfo.BaseDpi);
        }

        uint dpi = DisplayInfo.BaseDpi;
        if (NativeMethods.GetDpiForMonitor(monitor, NativeMethods.MDT_EFFECTIVE_DPI, out var x, out _) == 0 && x > 0)
        {
            dpi = x;
        }
        return new DisplayInfo(WindowGeometry.ToRect(info.RcMonitor), WindowGeometry.ToRect(info.RcWork), dpi);
    }
}
