using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using MuteGlow.App.Native;
using MuteGlow.Core;

namespace MuteGlow.App;

/// <summary>
/// One glow: a borderless, layered, click-through, non-activating, always-on-top window that is
/// hidden from Alt-Tab and the taskbar. It never takes focus and never receives mouse input.
/// Must be created, updated and disposed on the thread that pumps messages (the UI thread).
/// </summary>
internal sealed class GlowWindow : IGlowSurface
{
    private const string ClassName = "MuteGlow.GlowOverlay";
    private const uint StyleEx = NativeMethods.WS_EX_LAYERED | NativeMethods.WS_EX_TRANSPARENT
        | NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_TOPMOST;

    // Kept alive for the process lifetime: the window class holds a raw pointer to it.
    private static readonly WndProc WindowProcedure = HandleMessage;
    private static bool s_classRegistered;

    // The largest layer we will allocate (about 190 MB): comfortably above one 8K display with its margin.
    private const long MaxPixels = 50_000_000;

    private readonly IntPtr _memoryDc;
    private IntPtr _originalBitmap;
    private IntPtr _hwnd;
    private IntPtr _dib;
    private IntPtr _bits;
    private GlowLayout _layout;
    private int _drawnWidth;
    private int _drawnHeight;

    public GlowWindow(GlowLayout layout, bool excludeFromCapture)
    {
        try
        {
            RegisterClass();
            _hwnd = NativeMethods.CreateWindowEx(
                StyleEx, ClassName, "MuteGlow overlay", NativeMethods.WS_POPUP,
                layout.Bounds.X, layout.Bounds.Y, layout.Bounds.Width, layout.Bounds.Height,
                IntPtr.Zero, IntPtr.Zero, NativeMethods.GetModuleHandle(null), IntPtr.Zero);
            if (_hwnd == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());

            _memoryDc = NativeMethods.CreateCompatibleDC(IntPtr.Zero);
            if (_memoryDc == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());

            SetExcludeFromCapture(excludeFromCapture);

            _layout = layout;
            Redraw();
            NativeMethods.ShowWindow(_hwnd, NativeMethods.SW_SHOWNOACTIVATE);
            NativeMethods.SetWindowPos(_hwnd, NativeMethods.HWND_TOPMOST, 0, 0, 0, 0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
        }
        catch
        {
            // A half-built glow must not leak its window, device context or bitmap.
            Dispose();
            throw;
        }
    }

    public IntPtr Handle => _hwnd;

    public event Action? Disposed;

    /// <summary>
    /// Keeps the glow out of screen shares and recordings (Windows 10 2004+). The glow is a personal
    /// reminder, not something the audience should see. Not fatal if the OS refuses.
    /// </summary>
    public void SetExcludeFromCapture(bool exclude)
    {
        if (_hwnd == IntPtr.Zero) return;
        NativeMethods.SetWindowDisplayAffinity(_hwnd, exclude ? NativeMethods.WDA_EXCLUDEFROMCAPTURE : NativeMethods.WDA_NONE);
    }

    public void Update(GlowLayout layout)
    {
        if (_hwnd == IntPtr.Zero) return;
        var previous = _layout;
        _layout = layout;

        var needsRedraw = previous.Bounds.Width != layout.Bounds.Width
                          || previous.Bounds.Height != layout.Bounds.Height
                          || previous.Placement != layout.Placement
                          || previous.Dpi != layout.Dpi
                          || previous.Badge != layout.Badge;
        if (needsRedraw)
        {
            Redraw();
        }
        else
        {
            NativeMethods.SetWindowPos(_hwnd, NativeMethods.HWND_TOPMOST, layout.Bounds.X, layout.Bounds.Y, 0, 0,
                NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
        }
    }

    public void Dispose()
    {
        Disposed?.Invoke();
        Disposed = null;
        if (_hwnd != IntPtr.Zero)
        {
            NativeMethods.DestroyWindow(_hwnd);
            _hwnd = IntPtr.Zero;
        }
        if (_memoryDc != IntPtr.Zero)
        {
            if (_originalBitmap != IntPtr.Zero) NativeMethods.SelectObject(_memoryDc, _originalBitmap);
            NativeMethods.DeleteDC(_memoryDc);
        }
        if (_dib != IntPtr.Zero)
        {
            NativeMethods.DeleteObject(_dib);
            _dib = IntPtr.Zero;
        }
    }

    private unsafe void Redraw()
    {
        var bounds = _layout.Bounds;
        var width = bounds.Width;
        var height = bounds.Height;
        if (width <= 0 || height <= 0 || (long)width * height > MaxPixels)
        {
            throw new ArgumentOutOfRangeException(nameof(bounds), "Glow size is outside the supported range.");
        }

        if (_dib == IntPtr.Zero || width != _drawnWidth || height != _drawnHeight)
        {
            var header = new BITMAPINFOHEADER
            {
                BiSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                BiWidth = width,
                BiHeight = -height, // top-down
                BiPlanes = 1,
                BiBitCount = 32,
            };
            var newDib = NativeMethods.CreateDIBSection(_memoryDc, ref header, 0, out var bits, IntPtr.Zero, 0);
            if (newDib == IntPtr.Zero || bits == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());

            var previous = NativeMethods.SelectObject(_memoryDc, newDib);
            if (_originalBitmap == IntPtr.Zero) _originalBitmap = previous;
            if (_dib != IntPtr.Zero) NativeMethods.DeleteObject(_dib);
            _dib = newDib;
            _drawnWidth = width;
            _drawnHeight = height;
            _bits = bits;
        }

        var span = new Span<byte>((void*)_bits, checked(width * height * GlowRaster.BytesPerPixel));
        GlowRaster.Render(span, width, height, _layout.Placement, _layout.Dpi);

        if (_layout.Badge is { Length: > 0 } badge)
        {
            using var bitmap = new Bitmap(width, height, width * 4, PixelFormat.Format32bppPArgb, _bits);
            using var g = Graphics.FromImage(bitmap);
            DrawBadge(g, badge, width, _layout);
        }

        var origin = new POINT { X = bounds.X, Y = bounds.Y };
        var size = new SIZE { Cx = width, Cy = height };
        var source = new POINT();
        var blend = new BLENDFUNCTION
        {
            BlendOp = NativeMethods.AC_SRC_OVER,
            SourceConstantAlpha = 255,
            AlphaFormat = NativeMethods.AC_SRC_ALPHA,
        };
        // A layered window that never receives its bitmap is invisible: fail loudly so the app reports it.
        if (!NativeMethods.UpdateLayeredWindow(_hwnd, IntPtr.Zero, ref origin, ref size, _memoryDc, ref source, 0, ref blend,
                NativeMethods.ULW_ALPHA))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }
    }

    private static void DrawBadge(Graphics g, string text, int width, GlowLayout layout)
    {
        var scale = layout.Dpi / (float)DisplayInfo.BaseDpi;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;

        using var font = new Font("Segoe UI Semibold", 12f * scale, FontStyle.Regular, GraphicsUnit.Pixel);
        var textSize = g.MeasureString(text, font);
        var padX = 12f * scale;
        var padY = 4f * scale;
        var pillWidth = textSize.Width + 2 * padX;
        var pillHeight = textSize.Height + 2 * padY;

        var margin = GlowStyle.Margin * scale;
        var line = GlowStyle.LineWidth * scale;
        var top = layout.Placement == GlowPlacement.Outside
            ? Math.Max(2f * scale, (margin - line - pillHeight) / 2f)
            : line + 8f * scale;
        var rect = new RectangleF((width - pillWidth) / 2f, top, pillWidth, pillHeight);

        using var path = RoundedRectangle(rect, pillHeight / 2f);
        using var fill = new SolidBrush(Color.FromArgb(235, 26, 26, 30));
        using var outline = new Pen(Color.FromArgb(220, 255, 255, 255), Math.Max(1f, scale));
        g.FillPath(fill, path);
        g.DrawPath(outline, path);

        using var textBrush = new SolidBrush(Color.White);
        g.DrawString(text, font, textBrush, rect.X + padX, rect.Y + padY);
    }

    private static GraphicsPath RoundedRectangle(RectangleF r, float radius)
    {
        var d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static void RegisterClass()
    {
        if (s_classRegistered) return;
        var windowClass = new WNDCLASSEX
        {
            CbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
            LpfnWndProc = Marshal.GetFunctionPointerForDelegate(WindowProcedure),
            HInstance = NativeMethods.GetModuleHandle(null),
            LpszClassName = ClassName,
        };
        if (NativeMethods.RegisterClassEx(ref windowClass) == 0)
        {
            var error = Marshal.GetLastWin32Error();
            if (error != 1410) throw new Win32Exception(error); // 1410 = class already exists
        }
        s_classRegistered = true;
    }

    private static IntPtr HandleMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case NativeMethods.WM_NCHITTEST:
                return new IntPtr(NativeMethods.HTTRANSPARENT);
            case NativeMethods.WM_MOUSEACTIVATE:
                return new IntPtr(NativeMethods.MA_NOACTIVATE);
            case NativeMethods.WM_ERASEBKGND:
                return new IntPtr(1);
            default:
                return NativeMethods.DefWindowProc(hwnd, msg, wParam, lParam);
        }
    }
}

internal sealed class GlowSurfaceFactory(bool excludeFromCapture) : IGlowSurfaceFactory
{
    private readonly List<GlowWindow> _windows = [];
    private bool _exclude = excludeFromCapture;

    /// <summary>Applies immediately to every glow on screen and to glows created later.</summary>
    public bool ExcludeFromCapture
    {
        get => _exclude;
        set
        {
            _exclude = value;
            foreach (var window in _windows) window.SetExcludeFromCapture(value);
        }
    }

    public IGlowSurface Create(GlowLayout layout)
    {
        var window = new GlowWindow(layout, _exclude);
        _windows.Add(window);
        window.Disposed += () => _windows.Remove(window);
        return window;
    }
}
