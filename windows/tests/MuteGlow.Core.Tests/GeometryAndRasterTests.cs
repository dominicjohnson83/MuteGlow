using MuteGlow.Core;

namespace MuteGlow.Core.Tests;

internal sealed class FakeDisplays(params DisplayInfo[] displays) : IDisplayMetrics
{
    public static readonly DisplayInfo Primary = new(new RectI(0, 0, 1920, 1080), new RectI(0, 0, 1920, 1040), 96);
    public static readonly DisplayInfo SecondaryHiDpi = new(new RectI(1920, 0, 3840, 2160), new RectI(1920, 0, 3840, 2120), 192);

    public FakeDisplays() : this(Primary, SecondaryHiDpi) { }

    public DisplayInfo DisplayFor(RectI frame)
    {
        var cx = frame.X + frame.Width / 2;
        var cy = frame.Y + frame.Height / 2;
        foreach (var d in displays)
            if (cx >= d.Bounds.X && cx < d.Bounds.Right && cy >= d.Bounds.Y && cy < d.Bounds.Bottom) return d;
        return displays[0];
    }
}

public class GeometryTests
{
    private static readonly FakeDisplays Displays = new();

    [Fact]
    public void ScaleFollowsDpi()
    {
        Assert.Equal(40, GlowGeometry.Scale(40, 96));
        Assert.Equal(50, GlowGeometry.Scale(40, 120));
        Assert.Equal(60, GlowGeometry.Scale(40, 144));
        Assert.Equal(80, GlowGeometry.Scale(40, 192));
    }

    [Theory]
    [InlineData(800, 600, true)]
    [InlineData(120, 120, true)]
    [InlineData(119, 600, false)]
    [InlineData(800, 0, false)]
    [InlineData(0, 0, false)]
    [InlineData(16384, 2000, true)]
    [InlineData(16385, 2000, false)]
    [InlineData(int.MaxValue, 600, false)]
    [InlineData(10000, 10000, false)]
    public void UsableFrames(int w, int h, bool expected) =>
        Assert.Equal(expected, GlowGeometry.IsUsable(new RectI(10, 10, w, h)));

    [Theory]
    [InlineData(int.MaxValue - 5, 0)]
    [InlineData(0, int.MinValue)]
    [InlineData(2_000_000, 0)]
    [InlineData(-2_000_000, 0)]
    public void AbsurdOriginsAreNotUsableAndNeverOverflow(int x, int y)
    {
        var frame = new RectI(x, y, 800, 600);
        Assert.False(GlowGeometry.IsUsable(frame));
        _ = frame.Right;
        _ = frame.Bottom;
        _ = frame.Inflate(int.MaxValue);
    }

    [Fact]
    public void OutsideGlowIsTheFrameGrownByTheScaledMargin()
    {
        var frame = new RectI(200, 150, 800, 600);
        var layout = GlowGeometry.Layout(frame, FakeDisplays.Primary);
        Assert.Equal(GlowPlacement.Outside, layout.Placement);
        Assert.Equal(new RectI(160, 110, 880, 680), layout.Bounds);
    }

    [Fact]
    public void MarginScalesOnAHighDpiDisplay()
    {
        var frame = new RectI(2200, 200, 1600, 1200);
        var layout = GlowGeometry.Layout(frame, Displays.DisplayFor(frame));
        Assert.Equal(192u, layout.Dpi);
        Assert.Equal(frame.Inflate(80), layout.Bounds);
    }

    [Fact]
    public void AMaximisedWindowGetsAnInsideGlow()
    {
        var frame = new RectI(0, 0, 1920, 1040);
        var layout = GlowGeometry.Layout(frame, FakeDisplays.Primary);
        Assert.Equal(GlowPlacement.Inside, layout.Placement);
        Assert.Equal(frame, layout.Bounds);
    }

    [Fact]
    public void AWindowFillingOnlyOneAxisStaysOutside()
    {
        var frame = new RectI(0, 100, 1920, 600);
        Assert.Equal(GlowPlacement.Outside, GlowGeometry.PlacementFor(frame, FakeDisplays.Primary));
    }

    [Fact]
    public void WindowsWithinTheFillSlackCountAsFilling()
    {
        var frame = new RectI(-8, -8, 1920 + 16, 1040 + 8);
        Assert.Equal(GlowPlacement.Inside, GlowGeometry.PlacementFor(frame, FakeDisplays.Primary));
    }

    [Fact]
    public void DisplayIsChosenByWhereTheWindowIs()
    {
        Assert.Equal(96u, Displays.DisplayFor(new RectI(100, 100, 800, 600)).Dpi);
        Assert.Equal(192u, Displays.DisplayFor(new RectI(3000, 100, 800, 600)).Dpi);
    }

    [Fact]
    public void RectOperations()
    {
        var outer = new RectI(0, 0, 100, 100);
        Assert.True(outer.Contains(new RectI(10, 10, 80, 80)));
        Assert.False(outer.Contains(new RectI(10, 10, 100, 80)));
        Assert.Equal(new RectI(-5, -5, 110, 110), outer.Inflate(5));
    }
}

public class GlowRasterTests
{
    private static (byte B, byte G, byte R, byte A) Pixel(byte[] px, int width, int x, int y)
    {
        var o = (y * width + x) * 4;
        return (px[o], px[o + 1], px[o + 2], px[o + 3]);
    }

    [Fact]
    public void OutsideGlowLeavesTheWindowInteriorFullyTransparent()
    {
        const int w = 400, h = 300, m = 40;
        var px = GlowRaster.Render(w, h, GlowPlacement.Outside, 96);
        for (var y = m + 12; y < h - m - 12; y += 7)
            for (var x = m + 12; x < w - m - 12; x += 7)
                Assert.Equal(0, Pixel(px, w, x, y).A);
    }

    [Fact]
    public void RingHugsTheWindowEdgeInStrongRed()
    {
        const int w = 400, h = 300, m = 40;
        var px = GlowRaster.Render(w, h, GlowPlacement.Outside, 96);
        var (b, g, r, a) = Pixel(px, w, w / 2, m - 2);
        Assert.Equal(255, a);
        Assert.Equal(255, r);
        Assert.Equal(GlowStyle.Green, g);
        Assert.Equal(GlowStyle.Blue, b);
    }

    [Fact]
    public void HaloFadesAwayFromTheRing()
    {
        const int w = 400, h = 300, m = 40;
        var px = GlowRaster.Render(w, h, GlowPlacement.Outside, 96);
        var nearHalo = Pixel(px, w, w / 2, m - GlowStyle.LineWidth - 3).A;
        var farHalo = Pixel(px, w, w / 2, 8).A;
        Assert.InRange(nearHalo, 40, 255);
        Assert.True(farHalo < nearHalo);
        Assert.Equal(0, Pixel(px, w, w / 2, 0).A);
    }

    [Fact]
    public void PixelsArePremultiplied()
    {
        var px = GlowRaster.Render(300, 240, GlowPlacement.Outside, 96);
        for (var i = 0; i < px.Length; i += 4)
        {
            Assert.True(px[i] <= px[i + 3]);
            Assert.True(px[i + 1] <= px[i + 3]);
            Assert.True(px[i + 2] <= px[i + 3]);
        }
    }

    [Fact]
    public void InsideGlowDrawsFromTheEdgeInward()
    {
        const int w = 400, h = 300;
        var px = GlowRaster.Render(w, h, GlowPlacement.Inside, 96);
        Assert.Equal(255, Pixel(px, w, w / 2, 1).A);
        Assert.Equal(255, Pixel(px, w, 1, h / 2).A);
        Assert.Equal(255, Pixel(px, w, w / 2, h - 2).A);
        Assert.Equal(0, Pixel(px, w, w / 2, h / 2).A);
        Assert.Equal(0, Pixel(px, w, w / 2, 60).A);
    }

    [Fact]
    public void RingThicknessScalesWithDpi()
    {
        static int OpaqueRows(uint dpi)
        {
            var margin = GlowGeometry.Scale(GlowStyle.Margin, dpi);
            const int w = 400;
            var h = 300 + 2 * margin;
            var px = GlowRaster.Render(w, h, GlowPlacement.Outside, dpi);
            var count = 0;
            for (var y = 0; y < margin; y++)
                if (Pixel(px, w, w / 2, y).A == 255) count++;
            return count;
        }
        Assert.True(OpaqueRows(192) > OpaqueRows(96));
    }

    [Fact]
    public void ZeroSizeIsANoOp() => Assert.Empty(GlowRaster.Render(0, 0, GlowPlacement.Outside, 96));

    [Fact]
    public void TooSmallABufferIsRejected() =>
        Assert.Throws<ArgumentException>(() => GlowRaster.Render(new byte[10], 100, 100, GlowPlacement.Outside, 96));

    [Fact]
    public void RoundedCornerFillsTheCornerOutsideTheWindowShape()
    {
        const int w = 300, h = 240, m = 40;
        var px = GlowRaster.Render(w, h, GlowPlacement.Outside, 96);
        // Just outside the window's rounded top-left corner: the rounded shape leaves a gap that the ring fills.
        Assert.True(Pixel(px, w, m + 1, m + 1).A > 0);
        // Window interior just past the corner radius is transparent.
        Assert.Equal(0, Pixel(px, w, m + 14, m + 14).A);
    }
}
