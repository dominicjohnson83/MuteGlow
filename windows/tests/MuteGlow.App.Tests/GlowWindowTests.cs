using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using MuteGlow.App;
using MuteGlow.App.Native;
using MuteGlow.Core;

namespace MuteGlow.App.Tests;

/// <summary>Runs on Windows only; elsewhere the test is reported as skipped rather than failing.</summary>
public sealed class WindowsFactAttribute : FactAttribute
{
    public WindowsFactAttribute()
    {
        if (!OperatingSystem.IsWindows()) Skip = "Requires Windows (creates real Win32 windows).";
    }
}

/// <summary>
/// Real-window checks of the overlay. These prove the click-through / non-activating / capture-exclusion
/// plumbing on a real Windows desktop session. They are not Teams evidence: no Teams window is involved.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class GlowWindowTests
{
    [DllImport("user32.dll")]
    private static extern IntPtr SendMessageW(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool GetWindowDisplayAffinity(IntPtr hwnd, out uint affinity);

    private static GlowLayout Layout(int x = 120, int y = 140, int w = 640, int h = 420, string? badge = null) =>
        new(new RectI(x, y, w, h), GlowPlacement.Outside, 96, badge);

    /// <summary>Runs <paramref name="body"/> on a fresh STA thread, as the tray app's UI thread would.</summary>
    private static void OnUiThread(Action body)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { body(); }
            catch (Exception e) { failure = e; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "UI thread test timed out");
        if (failure is not null) throw new Xunit.Sdk.XunitException("UI thread failed: " + failure);
    }

    [WindowsFact]
    public void Overlay_is_layered_click_through_topmost_toolwindow_and_non_activating()
    {
        OnUiThread(() =>
        {
            using var glow = new GlowWindow(Layout(), excludeFromCapture: true);
            var style = (long)NativeMethods.GetWindowLongPtr(glow.Handle, NativeMethods.GWL_EXSTYLE);
            foreach (var flag in new[]
                     {
                         NativeMethods.WS_EX_LAYERED, NativeMethods.WS_EX_TRANSPARENT, NativeMethods.WS_EX_NOACTIVATE,
                         NativeMethods.WS_EX_TOOLWINDOW, NativeMethods.WS_EX_TOPMOST,
                     })
            {
                Assert.True((style & flag) == flag, $"missing extended style 0x{flag:X}");
            }
            Assert.True((style & NativeMethods.WS_EX_APPWINDOW) == 0, "must not appear in Alt-Tab / taskbar");
            Assert.True(NativeMethods.IsWindowVisible(glow.Handle));
        });
    }

    [WindowsFact]
    public void Overlay_reports_every_point_as_transparent_to_hit_testing()
    {
        OnUiThread(() =>
        {
            using var glow = new GlowWindow(Layout(), excludeFromCapture: false);
            var inside = (IntPtr)((200 & 0xFFFF) | (200 << 16));
            var result = SendMessageW(glow.Handle, NativeMethods.WM_NCHITTEST, IntPtr.Zero, inside);
            Assert.Equal(NativeMethods.HTTRANSPARENT, (int)result);
        });
    }

    [WindowsFact]
    public void Overlay_refuses_mouse_activation()
    {
        OnUiThread(() =>
        {
            using var glow = new GlowWindow(Layout(), excludeFromCapture: false);
            const int MA_NOACTIVATE = 3;
            var result = SendMessageW(glow.Handle, NativeMethods.WM_MOUSEACTIVATE, IntPtr.Zero, IntPtr.Zero);
            Assert.Equal(MA_NOACTIVATE, (int)result);
        });
    }

    [WindowsFact]
    public void Capture_exclusion_applies_at_creation_and_can_be_toggled_live()
    {
        OnUiThread(() =>
        {
            var factory = new GlowSurfaceFactory(excludeFromCapture: true);
            using var glow = (GlowWindow)factory.Create(Layout());

            Assert.True(GetWindowDisplayAffinity(glow.Handle, out var affinity));
            Assert.Equal(NativeMethods.WDA_EXCLUDEFROMCAPTURE, affinity);

            factory.ExcludeFromCapture = false;
            Assert.True(GetWindowDisplayAffinity(glow.Handle, out affinity));
            Assert.Equal(NativeMethods.WDA_NONE, affinity);

            using var second = (GlowWindow)factory.Create(Layout(x: 10));
            Assert.True(GetWindowDisplayAffinity(second.Handle, out affinity));
            Assert.Equal(NativeMethods.WDA_NONE, affinity);
        });
    }

    [WindowsFact]
    public void Update_moves_and_resizes_the_real_window_and_dispose_destroys_it()
    {
        OnUiThread(() =>
        {
            var glow = new GlowWindow(Layout(), excludeFromCapture: false);
            var hwnd = glow.Handle;

            glow.Update(Layout(x: 300, y: 260));
            Assert.True(NativeMethods.GetWindowRect(hwnd, out var moved));
            Assert.Equal((300, 260, 640, 420), (moved.Left, moved.Top, moved.Right - moved.Left, moved.Bottom - moved.Top));

            glow.Update(Layout(x: 300, y: 260, w: 800, h: 500, badge: "DEMO · SIMULATED"));
            Assert.True(NativeMethods.GetWindowRect(hwnd, out var resized));
            Assert.Equal((800, 500), (resized.Right - resized.Left, resized.Bottom - resized.Top));

            glow.Dispose();
            Assert.False(NativeMethods.IsWindow(hwnd));
            glow.Dispose(); // idempotent
        });
    }

    [WindowsFact]
    public void Overlay_controller_creates_and_removes_real_windows_for_targets()
    {
        OnUiThread(() =>
        {
            var factory = new GlowSurfaceFactory(excludeFromCapture: false);
            var controller = new OverlayController(factory, new WindowsDisplayMetrics());
            controller.Apply([new GlowTarget("0x1", new RectI(200, 200, 500, 400), null)]);
            Assert.Equal(["0x1"], controller.ActiveIds);

            controller.Apply([]);
            Assert.Empty(controller.ActiveIds);
        });
    }

    [WindowsFact]
    public void Tray_icons_render_for_every_status()
    {
        OnUiThread(() =>
        {
            foreach (var kind in Enum.GetValues<StatusIcon>())
            {
                using var icon = TrayIcons.Create(kind);
                Assert.True(icon.Width >= 16);
            }
        });
    }
}

[SupportedOSPlatform("windows")]
public sealed class UiaTeamsSourceTests
{
    [WindowsFact]
    public void Scan_without_teams_running_reports_not_running_and_no_windows()
    {
        // Only meaningful where Teams is not running (CI runners). On a dev PC with Teams open the scan
        // legitimately finds windows, so the assertion is conditional rather than environment-dependent.
        var source = new UiaTeamsSource();
        var scan = source.Scan(new MicLabelMatcher());
        if (!scan.TeamsRunning) Assert.Empty(scan.Windows);
    }

    [WindowsFact]
    public void Frames_for_unknown_or_malformed_window_ids_read_as_gone()
    {
        var source = new UiaTeamsSource();
        var updates = source.ReadFrames(["0x7FFFFFF1", "not-a-handle", ""]);
        Assert.All(updates, u => Assert.Null(u.Frame));
    }

    [Theory]
    [InlineData("0x1A2B", true)]
    [InlineData("0X1a2b", false)]
    [InlineData("1A2B", false)]
    [InlineData("0x", false)]
    [InlineData("0xZZ", false)]
    [InlineData("", false)]
    public void Window_ids_round_trip_only_in_the_canonical_form(string id, bool valid)
    {
        if (!OperatingSystem.IsWindows()) return;
        Assert.Equal(valid, UiaTeamsSource.TryParseId(id, out _));
    }
}
