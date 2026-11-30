using System;
using System.Drawing;
using System.Windows.Forms;
using MuteGlow.App.Native;
using MuteGlow.Core;

namespace MuteGlow.App;

/// <summary>
/// A stand-in "call window" for demo / test mode. The glow it triggers is simulated: nothing here
/// reads Teams, and a glow shown for this window is not evidence that Teams detection works.
/// </summary>
internal sealed class DemoForm : Form
{
    private readonly MuteGlowEngine _engine;
    private readonly CheckBox _muted;
    private readonly System.Windows.Forms.Timer _timer;
    private bool _closing;

    public DemoForm(MuteGlowEngine engine)
    {
        _engine = engine;
        Text = "MuteGlow Demo — simulated, not Teams";
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(620, 360);
        MinimumSize = new Size(360, 240);
        Font = new Font("Segoe UI", 10f);
        ShowIcon = false;

        var banner = new Label
        {
            Dock = DockStyle.Top,
            Height = 56,
            Text = "DEMO / TEST MODE — SIMULATED",
            ForeColor = Color.White,
            BackColor = Color.FromArgb(90, 60, 190),
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font("Segoe UI Semibold", 13f),
        };

        var explanation = new Label
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(28, 24, 28, 8),
            Text = "This window pretends to be a Teams call so you can see the red glow without joining a meeting.\r\n\r\n"
                   + "Tick the box to simulate being on mute. Drag, resize or minimize this window to watch the glow follow it.\r\n\r\n"
                   + "Nothing here is read from Teams. Close this window to leave demo mode and return to real monitoring.",
        };

        _muted = new CheckBox
        {
            Dock = DockStyle.Bottom,
            Height = 52,
            Padding = new Padding(28, 0, 0, 0),
            Text = "Simulate being on mute",
            Checked = true,
        };
        _muted.CheckedChanged += (_, _) => Push();

        Controls.Add(explanation);
        Controls.Add(_muted);
        Controls.Add(banner);

        _timer = new System.Windows.Forms.Timer { Interval = 50 };
        _timer.Tick += (_, _) => Push();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _engine.StartDemo(Current());
        _timer.Start();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _timer.Stop();
        _timer.Dispose();
        if (!_closing)
        {
            _closing = true;
            _engine.StopDemo();
        }
        base.OnFormClosed(e);
    }

    private void Push()
    {
        if (_closing || !IsHandleCreated) return;
        _engine.UpdateDemo(Current());
    }

    private DemoState Current()
    {
        var visible = Visible && WindowState != FormWindowState.Minimized;
        var frame = visible ? WindowGeometry.FrameOf(Handle) : null;
        return new DemoState(_muted.Checked, frame ?? new RectI(0, 0, 0, 0), visible && frame is not null);
    }
}
