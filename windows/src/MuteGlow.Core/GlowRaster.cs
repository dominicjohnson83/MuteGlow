namespace MuteGlow.Core;

/// <summary>
/// Pure managed renderer for the glow: a crisp red ring hugging the window edge plus a soft halo that
/// fades away from it. Output is premultiplied BGRA, the format Win32 layered windows expect, so it can
/// be unit-tested without any graphics stack. The framed window's interior is left fully transparent.
/// </summary>
public static class GlowRaster
{
    public const int BytesPerPixel = 4;

    /// <summary>Peak opacity of the halo right next to the ring.</summary>
    public const double HaloPeak = 0.55;

    public static byte[] Render(int width, int height, GlowPlacement placement, uint dpi)
    {
        var pixels = new byte[checked(width * height * BytesPerPixel)];
        Render(pixels, width, height, placement, dpi);
        return pixels;
    }

    public static void Render(Span<byte> pixels, int width, int height, GlowPlacement placement, uint dpi)
    {
        if (width <= 0 || height <= 0) return;
        if (pixels.Length < width * height * BytesPerPixel)
            throw new ArgumentException("Pixel buffer is too small.", nameof(pixels));

        pixels.Slice(0, width * height * BytesPerPixel).Clear();

        var scale = dpi / (double)DisplayInfo.BaseDpi;
        var line = GlowStyle.LineWidth * scale;
        var margin = GlowStyle.Margin * scale;
        var radius = GlowStyle.CornerRadius * scale;

        // The framed window's rectangle inside this surface.
        var inset = placement == GlowPlacement.Outside ? margin : 0.0;
        var left = inset;
        var top = inset;
        var right = width - inset;
        var bottom = height - inset;
        var halfW = (right - left) / 2;
        var halfH = (bottom - top) / 2;
        var centerX = (left + right) / 2;
        var centerY = (top + bottom) / 2;
        var r = Math.Min(radius, Math.Min(halfW, halfH));

        // Pixels in this box are guaranteed to have no glow, so they are skipped.
        var skipLeft = placement == GlowPlacement.Outside ? (int)Math.Ceiling(left + r) : (int)Math.Ceiling(margin + 1);
        var skipRight = placement == GlowPlacement.Outside ? (int)Math.Floor(right - r) : (int)Math.Floor(width - margin - 1);
        var skipTop = placement == GlowPlacement.Outside ? (int)Math.Ceiling(top + r) : (int)Math.Ceiling(margin + 1);
        var skipBottom = placement == GlowPlacement.Outside ? (int)Math.Floor(bottom - r) : (int)Math.Floor(height - margin - 1);

        for (var y = 0; y < height; y++)
        {
            var rowInSkip = y >= skipTop && y < skipBottom;
            var py = y + 0.5 - centerY;
            var row = pixels.Slice(y * width * BytesPerPixel, width * BytesPerPixel);

            for (var x = 0; x < width; x++)
            {
                if (rowInSkip && x >= skipLeft && x < skipRight)
                {
                    x = skipRight - 1;
                    continue;
                }

                var sdf = RoundedRectDistance(x + 0.5 - centerX, py, halfW, halfH, r);
                var d = placement == GlowPlacement.Outside ? sdf : -sdf;
                var alpha = Alpha(d, line, margin);
                if (alpha <= 0) continue;

                var o = x * BytesPerPixel;
                row[o + 0] = (byte)Math.Round(GlowStyle.Blue * alpha);
                row[o + 1] = (byte)Math.Round(GlowStyle.Green * alpha);
                row[o + 2] = (byte)Math.Round(GlowStyle.Red * alpha);
                row[o + 3] = (byte)Math.Round(255 * alpha);
            }
        }
    }

    /// <summary>
    /// Opacity (0..1) at <paramref name="d"/> pixels away from the window edge, measured away from the
    /// window. Negative or zero is the window's own side and stays transparent.
    /// </summary>
    public static double Alpha(double d, double line, double margin)
    {
        var edge = Saturate(d + 0.5);
        if (edge <= 0) return 0;

        var ring = edge * Saturate(line + 0.5 - d);

        var halo = 0.0;
        if (d < margin)
        {
            var t = d <= line ? 0.0 : (d - line) / (margin - line);
            var fall = 1 - t;
            halo = HaloPeak * fall * fall * edge;
        }
        return Math.Max(ring, halo);
    }

    /// <summary>Signed distance from a point to a rounded rectangle centred on the origin; positive is outside.</summary>
    public static double RoundedRectDistance(double px, double py, double halfW, double halfH, double radius)
    {
        var qx = Math.Abs(px) - (halfW - radius);
        var qy = Math.Abs(py) - (halfH - radius);
        var outside = Math.Sqrt(Math.Max(qx, 0) * Math.Max(qx, 0) + Math.Max(qy, 0) * Math.Max(qy, 0));
        return outside + Math.Min(Math.Max(qx, qy), 0) - radius;
    }

    private static double Saturate(double v) => v < 0 ? 0 : v > 1 ? 1 : v;
}
