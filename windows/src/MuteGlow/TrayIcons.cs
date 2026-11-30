using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using MuteGlow.App.Native;
using MuteGlow.Core;

namespace MuteGlow.App;

/// <summary>Draws the tray icon for each status with GDI+, so no image assets are needed at run time.</summary>
internal static class TrayIcons
{
    public static Icon Create(StatusIcon kind)
    {
        var size = Math.Max(16, System.Windows.Forms.SystemInformation.SmallIconSize.Width);
        using var bitmap = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bitmap))
        {
            Draw(g, size, kind);
        }

        // Icon.FromHandle does not own the HICON; clone it, then free the original.
        var handle = bitmap.GetHicon();
        try
        {
            using var wrapper = Icon.FromHandle(handle);
            return (Icon)wrapper.Clone();
        }
        finally
        {
            NativeMethods.DestroyIcon(handle);
        }
    }

    internal static void Draw(Graphics g, int size, StatusIcon kind)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);
        var (fill, ring) = kind switch
        {
            StatusIcon.Muted => (Color.FromArgb(255, 31, 36), Color.FromArgb(150, 0, 8)),
            StatusIcon.Live => (Color.FromArgb(36, 180, 84), Color.FromArgb(10, 100, 46)),
            StatusIcon.Unknown => (Color.FromArgb(245, 166, 35), Color.FromArgb(160, 100, 0)),
            StatusIcon.Demo => (Color.FromArgb(120, 90, 220), Color.FromArgb(60, 40, 140)),
            _ => (Color.FromArgb(140, 140, 146), Color.FromArgb(80, 80, 86)),
        };

        var pad = size * 0.06f;
        var disc = new RectangleF(pad, pad, size - 2 * pad, size - 2 * pad);
        using (var brush = new SolidBrush(fill)) g.FillEllipse(brush, disc);
        using (var pen = new Pen(ring, Math.Max(1f, size / 16f))) g.DrawEllipse(pen, disc);

        var stroke = Math.Max(1.2f, size / 12f);
        using var white = new Pen(Color.White, stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var whiteBrush = new SolidBrush(Color.White);

        // Microphone glyph: capsule, cradle, stem.
        var cx = size / 2f;
        var capW = size * 0.22f;
        var capTop = size * 0.2f;
        var capBottom = size * 0.55f;
        g.FillRectangle(whiteBrush, cx - capW / 2, capTop + capW / 2, capW, capBottom - capTop - capW / 2);
        g.FillEllipse(whiteBrush, cx - capW / 2, capTop, capW, capW);
        g.FillEllipse(whiteBrush, cx - capW / 2, capBottom - capW, capW, capW);
        var cradle = new RectangleF(cx - size * 0.19f, size * 0.36f, size * 0.38f, size * 0.30f);
        g.DrawArc(white, cradle, 20, 140);
        g.DrawLine(white, cx, size * 0.66f, cx, size * 0.78f);

        if (kind is StatusIcon.Muted or StatusIcon.Demo)
        {
            // Slash through the mic: this is the "on mute" look. Demo is purple so it can't be mistaken for real.
            using var slash = new Pen(Color.White, stroke * 1.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            using var slashShadow = new Pen(ring, stroke * 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(slashShadow, size * 0.24f, size * 0.22f, size * 0.76f, size * 0.78f);
            g.DrawLine(slash, size * 0.24f, size * 0.22f, size * 0.76f, size * 0.78f);
        }
        else if (kind == StatusIcon.Unknown)
        {
            using var font = new Font("Segoe UI", size * 0.34f, FontStyle.Bold, GraphicsUnit.Pixel);
            g.DrawString("?", font, whiteBrush, size * 0.62f, size * 0.52f);
        }
    }
}
