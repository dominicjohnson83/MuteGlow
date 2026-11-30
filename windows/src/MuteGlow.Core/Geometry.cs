namespace MuteGlow.Core;

/// <summary>An integer rectangle in physical (device) pixels in virtual-screen coordinates.</summary>
public readonly record struct RectI(int X, int Y, int Width, int Height)
{
    public int Right => (int)Math.Min((long)X + Width, int.MaxValue);
    public int Bottom => (int)Math.Min((long)Y + Height, int.MaxValue);

    public RectI Inflate(int amount) => new(
        (int)Math.Clamp((long)X - amount, int.MinValue, int.MaxValue),
        (int)Math.Clamp((long)Y - amount, int.MinValue, int.MaxValue),
        (int)Math.Clamp(Width + 2L * amount, 0, int.MaxValue),
        (int)Math.Clamp(Height + 2L * amount, 0, int.MaxValue));

    public bool Contains(RectI other) =>
        other.X >= X && other.Y >= Y && other.Right <= Right && other.Bottom <= Bottom;
}

/// <summary>One physical display: its full bounds, its work area (bounds minus taskbar) and its DPI.</summary>
public readonly record struct DisplayInfo(RectI Bounds, RectI WorkArea, uint Dpi)
{
    public const uint BaseDpi = 96;
}

/// <summary>Where a glow is drawn relative to the window it frames.</summary>
public enum GlowPlacement
{
    /// <summary>The ring and halo sit just outside the window's edge.</summary>
    Outside,

    /// <summary>The window fills its display, so the ring and halo are drawn inside its edge.</summary>
    Inside,
}

/// <summary>Where and how a glow should be drawn. <see cref="Frame"/> is the framed window's bounds.</summary>
public sealed record GlowTarget(string Id, RectI Frame, string? Badge = null);

/// <summary>Everything a surface needs to draw one glow.</summary>
public readonly record struct GlowLayout(RectI Bounds, GlowPlacement Placement, uint Dpi, string? Badge);

public interface IDisplayMetrics
{
    /// <summary>The display that mostly contains <paramref name="frame"/>.</summary>
    DisplayInfo DisplayFor(RectI frame);
}

public static class GlowGeometry
{
    /// <summary>The largest glow side and area MuteGlow will allocate a bitmap for (a few ultrawide 4K screens).</summary>
    public const int MaxSide = 16384;
    public const long MaxArea = 40_000_000;

    /// <summary>
    /// Ignores degenerate frames: hidden, zero-size or placeholder windows, and absurdly large or
    /// far-off ones that a misbehaving window could report (which would otherwise size a huge bitmap).
    /// </summary>
    public static bool IsUsable(RectI frame, int minimumSide = 120) =>
        frame.Width >= minimumSide && frame.Height >= minimumSide
        && frame.Width <= MaxSide && frame.Height <= MaxSide
        && (long)frame.Width * frame.Height <= MaxArea
        && Math.Abs((long)frame.X) <= 1_000_000 && Math.Abs((long)frame.Y) <= 1_000_000;

    public static int Scale(int baseValue, uint dpi) =>
        (int)Math.Round(baseValue * (double)dpi / DisplayInfo.BaseDpi, MidpointRounding.AwayFromZero);

    /// <summary>
    /// A window that (almost) fills its display has no room outside for a halo, and a glow outside it
    /// would be clipped off-screen, so the glow is drawn inside its edge instead.
    /// </summary>
    public static GlowPlacement PlacementFor(RectI frame, DisplayInfo display)
    {
        var slack = Scale(GlowStyle.FillsDisplaySlack, display.Dpi);
        var fillsWidth = frame.Width >= display.WorkArea.Width - slack;
        var fillsHeight = frame.Height >= display.WorkArea.Height - slack;
        return fillsWidth && fillsHeight ? GlowPlacement.Inside : GlowPlacement.Outside;
    }

    public static GlowLayout Layout(RectI frame, DisplayInfo display, string? badge = null)
    {
        var placement = PlacementFor(frame, display);
        var bounds = placement == GlowPlacement.Outside
            ? frame.Inflate(Scale(GlowStyle.Margin, display.Dpi))
            : frame;
        return new GlowLayout(bounds, placement, display.Dpi, badge);
    }
}

/// <summary>Visual constants, all in device-independent pixels at 96 DPI.</summary>
public static class GlowStyle
{
    public const int Margin = 40;
    public const int LineWidth = 4;
    public const int CornerRadius = 10;
    public const int FillsDisplaySlack = 16;

    // Strong, unmistakable red.
    public const byte Red = 255;
    public const byte Green = 31;
    public const byte Blue = 36;
}
