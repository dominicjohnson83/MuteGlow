using System;
using System.Drawing;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using MuteGlow.Core;

namespace MuteGlow.App;

/// <summary>Marshals engine callbacks onto the UI thread that owns the overlay windows.</summary>
internal sealed class UiDispatcher(SynchronizationContext context) : IUiDispatcher
{
    public void Post(Action action) => context.Post(_ =>
    {
        try
        {
            action();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or ObjectDisposedException)
        {
            // A glow that cannot be drawn must not take the whole tray app down; the next scan retries.
        }
    }, null);
}

/// <summary>The notification-area icon and its menu: status, enable/disable, demo, diagnostics, quit.</summary>
internal sealed class TrayApp : ApplicationContext
{
    private readonly MuteGlowEngine _engine;
    private readonly GlowSurfaceFactory _surfaces;
    private readonly NotifyIcon _tray;
    private readonly ContextMenuStrip _menu = new();
    private readonly ToolStripMenuItem _headline = new() { Enabled = false };
    private readonly ToolStripMenuItem _detail = new() { Enabled = false, Visible = false };
    private readonly ToolStripMenuItem _enabled = new("Glow Enabled") { CheckOnClick = true };
    private readonly ToolStripMenuItem _hideFromShare = new("Hide glow from screen sharing") { CheckOnClick = true };
    private readonly ToolStripMenuItem _launch = new("Launch at sign-in") { CheckOnClick = true };
    private readonly string _version;
    private DemoForm? _demo;
    private Icon? _currentIcon;
    private StatusIcon? _currentKind;
    private int _copyBusy;

    public TrayApp(MuteGlowEngine engine, GlowSurfaceFactory surfaces, string version, bool startDemo)
    {
        _engine = engine;
        _surfaces = surfaces;
        _version = version;

        _headline.Font = new Font(_headline.Font, FontStyle.Bold);
        _enabled.Checked = engine.IsEnabled;
        // Click (not CheckedChanged) so only a real user action changes settings; refreshing the menu's
        // check marks from state can never write them back.
        _enabled.Click += (_, _) => _engine.IsEnabled = _enabled.Checked;

        _hideFromShare.Checked = surfaces.ExcludeFromCapture;
        _hideFromShare.Click += (_, _) =>
        {
            surfaces.ExcludeFromCapture = _hideFromShare.Checked;
            _engine.Settings.Current.HideGlowFromScreenSharing = _hideFromShare.Checked;
            _engine.Settings.Save();
        };

        var demoItem = new ToolStripMenuItem("Demo / Test Mode (simulated)…");
        demoItem.Click += (_, _) => ShowDemo();

        var copyReport = new ToolStripMenuItem("Copy Teams Call-Control Report");
        copyReport.Click += (_, _) => CopyReport();
        var diagnostics = new ToolStripMenuItem("Diagnostics");
        diagnostics.DropDownItems.Add(copyReport);

        _launch.Click += (_, _) =>
        {
            if (!LaunchAtSignIn.TrySet(_launch.Checked)) _launch.Checked = LaunchAtSignIn.IsEnabled;
        };

        var about = new ToolStripMenuItem("About MuteGlow");
        about.Click += (_, _) => ShowAbout();
        var quit = new ToolStripMenuItem("Quit MuteGlow");
        quit.Click += (_, _) => Quit();

        _menu.Items.AddRange([
            _headline, _detail, new ToolStripSeparator(),
            _enabled, _hideFromShare, new ToolStripSeparator(),
            demoItem, diagnostics, new ToolStripSeparator(),
            _launch, about, quit,
        ]);
        _menu.Opening += (_, _) => _launch.Checked = LaunchAtSignIn.IsEnabled;

        _tray = new NotifyIcon { ContextMenuStrip = _menu, Visible = true };
        _tray.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) ShowMenu();
        };
        _engine.Changed += Refresh;
        Refresh();

        _engine.Start();
        if (startDemo) ShowDemo();
        else if (!_engine.Settings.Current.HasSeenWelcome) ShowWelcome();
    }

    private void Refresh()
    {
        var p = _engine.Presentation;
        _headline.Text = p.Headline;
        _detail.Text = p.Detail ?? string.Empty;
        _detail.Visible = !string.IsNullOrEmpty(p.Detail);
        _enabled.Checked = _engine.IsEnabled;

        var text = p.Detail is null ? p.Headline : p.Headline + " — " + p.Detail;
        _tray.Text = Truncate("MuteGlow: " + text, 127); // NotifyIcon.Text is capped at 127 characters

        if (_currentKind != p.Icon)
        {
            var next = TrayIcons.Create(p.Icon);
            _tray.Icon = next;
            _currentIcon?.Dispose();
            _currentIcon = next;
            _currentKind = p.Icon;
        }
    }

    private void ShowMenu()
    {
        // The documented way to pop the tray menu on left-click; falls back to a plain Show.
        var method = typeof(NotifyIcon).GetMethod("ShowContextMenu", BindingFlags.Instance | BindingFlags.NonPublic);
        if (method is not null)
        {
            try
            {
                method.Invoke(_tray, null);
                return;
            }
            catch (Exception e) when (e is TargetInvocationException or InvalidOperationException or MethodAccessException)
            {
                // Fall through to the plain menu.
            }
        }
        _menu.Show(Cursor.Position);
    }

    private void ShowDemo()
    {
        if (_demo is { IsDisposed: false })
        {
            _demo.WindowState = FormWindowState.Normal;
            _demo.Activate();
            return;
        }
        _demo = new DemoForm(_engine);
        _demo.FormClosed += (_, _) => _demo = null;
        _demo.Show();
    }

    private void ShowWelcome()
    {
        _engine.Settings.Current.HasSeenWelcome = true;
        _engine.Settings.Save();
        _tray.ShowBalloonTip(8000, "MuteGlow is running",
            "Look for the microphone icon in the notification area. On Windows 11 you may need to open the ^ overflow and drag it onto the taskbar. Use Demo / Test Mode to preview the glow.",
            ToolTipIcon.Info);
    }

    private void CopyReport()
    {
        if (Interlocked.Exchange(ref _copyBusy, 1) == 1) return;
        var context = SynchronizationContext.Current;
        Task.Run(() =>
        {
            string report;
            try
            {
                var scan = _engine.DiagnosticScan();
                report = DiagnosticsReport.Build(_version, Environment.OSVersion.VersionString,
                    System.Globalization.CultureInfo.CurrentUICulture.Name, _engine.Status, scan);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                report = DiagnosticsReport.Build(_version, Environment.OSVersion.VersionString,
                    System.Globalization.CultureInfo.CurrentUICulture.Name, _engine.Status, null)
                    + "\r\nThe scan could not complete (Teams did not answer UI Automation in time).";
            }

            context?.Post(_ =>
            {
                try
                {
                    Clipboard.SetText(report);
                    _tray.ShowBalloonTip(4000, "MuteGlow", "Report copied. It contains meeting-control names only.", ToolTipIcon.Info);
                }
                catch (Exception e) when (e is System.Runtime.InteropServices.ExternalException or ThreadStateException)
                {
                    _tray.ShowBalloonTip(4000, "MuteGlow", "Couldn't reach the clipboard. Try again.", ToolTipIcon.Warning);
                }
                finally
                {
                    Interlocked.Exchange(ref _copyBusy, 0);
                }
            }, null);
        });
    }

    private void ShowAbout()
    {
        MessageBox.Show(
            $"MuteGlow {_version}\r\n\r\n" +
            "Draws a red glow around your Microsoft Teams call window while your microphone is muted.\r\n\r\n" +
            "It reads Teams' mic button through Windows UI Automation. It never records audio, captures the screen, " +
            "clicks Teams controls or uses the network. No signal means \"unknown\", never \"unmuted\", and a glow is a " +
            "helpful reminder, not a guarantee.",
            "About MuteGlow", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void Quit()
    {
        _demo?.Close();
        _engine.Stop();
        _tray.Visible = false;
        ExitThread();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tray.Dispose();
            _menu.Dispose();
            _currentIcon?.Dispose();
        }
        base.Dispose(disposing);
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..(max - 1)] + "…";
}
