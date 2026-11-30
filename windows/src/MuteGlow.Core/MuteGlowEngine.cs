namespace MuteGlow.Core;

/// <summary>Marshals work onto the UI thread that owns the overlay windows.</summary>
public interface IUiDispatcher
{
    void Post(Action action);
}

/// <summary>Simulated state for the explicit demo/test mode. Never derived from Teams.</summary>
public sealed record DemoState(bool Muted, RectI WindowFrame, bool IsVisible = true);

/// <summary>Joins settings, the Teams monitor, the overlay and demo mode into one observable status.</summary>
public sealed class MuteGlowEngine
{
    public const string DemoBadge = "DEMO · SIMULATED";
    public const string DemoTargetId = "demo";

    private readonly SettingsStore _settings;
    private readonly ITeamsMonitor _monitor;
    private readonly OverlayController _overlay;
    private readonly IUiDispatcher _ui;
    private bool _started;
    private bool _monitorRunning;
    private int _epoch;
    private MuteStatus _status = MuteStatus.TeamsNotRunning;
    private (MuteStatus Status, bool Minimized, bool DemoActive) _published = (MuteStatus.TeamsNotRunning, false, false);

    public MuteGlowEngine(SettingsStore settings, ITeamsMonitor monitor, OverlayController overlay, IUiDispatcher ui)
    {
        _settings = settings;
        _monitor = monitor;
        _overlay = overlay;
        _ui = ui;
        _monitor.Matcher = settings.Current.CreateMatcher();

        // Results are tagged with the monitoring session they came from, so one queued behind a
        // disable/enable or a demo can never be applied to the next session.
        _monitor.Evaluated += (stable, scan) =>
        {
            var epoch = Volatile.Read(ref _epoch);
            _ui.Post(() => Handle(epoch, stable, scan));
        };
        _monitor.FramesUpdated += updates =>
        {
            var epoch = Volatile.Read(ref _epoch);
            _ui.Post(() => Handle(epoch, updates));
        };
    }

    public event Action? Changed;

    public MuteStatus Status
    {
        get => _status;
        private set
        {
            _status = value;
            PublishIfChanged();
        }
    }

    public TeamsScan? LastScan { get; private set; }
    public Evaluation? LastEvaluation { get; private set; }
    public DemoState? Demo { get; private set; }
    public OverlayController Overlay => _overlay;
    public SettingsStore Settings => _settings;

    /// <summary>True when the status is muted but there is no visible window to frame (minimized).</summary>
    public bool MinimizedWhileMuted =>
        Status.Kind == StatusKind.Muted && _overlay.ActiveIds.Count == 0 && Demo is null;

    public StatusPresentation Presentation =>
        Demo is not null && Status is { Kind: StatusKind.Unknown, Reason: UnknownReason.GlowUnavailable }
            ? new StatusPresentation(StatusIcon.Unknown, "DEMO: couldn't draw the glow", StatusPresentation.DemoDetail)
            : StatusPresentation.For(Status, MinimizedWhileMuted);

    public bool IsEnabled
    {
        get => _settings.Current.GlowEnabled;
        set
        {
            _settings.Current.GlowEnabled = value;
            _settings.Save();
            if (_started) Reconcile();
        }
    }

    public void Start()
    {
        _started = true;
        Reconcile();
    }

    public void Stop()
    {
        _started = false;
        StopMonitor();
        _overlay.RemoveAll();
    }

    /// <summary>One-shot scan for diagnostics. Blocks briefly; call it off the UI thread.</summary>
    public TeamsScan DiagnosticScan() => _monitor.ScanOnce();

    // Demo mode

    public void StartDemo(DemoState state)
    {
        Demo = state;
        Reconcile();
    }

    public void UpdateDemo(DemoState state)
    {
        if (Demo is null) return;
        Demo = state;
        Status = DemoStatus(state);
    }

    public void StopDemo()
    {
        Demo = null;
        _overlay.RemoveAll();
        Reconcile();
    }

    // Internals

    private void Reconcile()
    {
        if (Demo is { } demo)
        {
            StopMonitor();
            Status = DemoStatus(demo);
            return;
        }
        if (!_settings.Current.GlowEnabled)
        {
            StopMonitor();
            _overlay.RemoveAll();
            Status = MuteStatus.Disabled;
            return;
        }
        if (!_monitorRunning)
        {
            _monitorRunning = true;
            // Nothing has looked at Teams yet: don't claim it isn't running, and drop any stale demo or
            // "can't draw" wording left over from before.
            Status = MuteStatus.Unknown(UnknownReason.Starting);
            _monitor.Start();
        }
    }

    private void StopMonitor()
    {
        if (!_monitorRunning) return;
        _monitorRunning = false;
        _monitor.Stop();
        // After Stop() returns the monitor delivers nothing more; anything already queued is from the old epoch.
        Interlocked.Increment(ref _epoch);
    }

    /// <summary>
    /// Fail-safe for an unexpected error on the UI thread: take every glow down and say the state is
    /// unknown rather than leave a stale (or missing) glow behind a confident status. The next scan retries.
    /// </summary>
    public void ReportFault()
    {
        if (Demo is not null) return;
        ClearGlowsAfterFault();
    }

    private void ClearGlowsAfterFault()
    {
        try
        {
            _overlay.RemoveAll();
        }
        catch (Exception)
        {
            // Nothing more can be done; the status below still stops claiming a glow exists.
        }
        Status = MuteStatus.Unknown(UnknownReason.GlowUnavailable);
    }

    private void PublishIfChanged()
    {
        var now = (_status, MinimizedWhileMuted, DemoActive: Demo is not null);
        if (_published == now) return;
        _published = now;
        Changed?.Invoke();
    }

    // The demo status is only claimed when its glow could actually be drawn.
    private MuteStatus DemoStatus(DemoState demo)
    {
        try
        {
            if (demo is { Muted: true, IsVisible: true })
            {
                _overlay.Apply([new GlowTarget(DemoTargetId, demo.WindowFrame, DemoBadge)]);
            }
            else
            {
                _overlay.RemoveAll();
            }
            return MuteStatus.Demo(demo.Muted);
        }
        catch (Exception)
        {
            try
            {
                _overlay.RemoveAll();
            }
            catch (Exception)
            {
                // Nothing more can be done.
            }
            return MuteStatus.Unknown(UnknownReason.GlowUnavailable);
        }
    }

    private void Handle(int epoch, Evaluation stable, TeamsScan scan)
    {
        if (epoch != Volatile.Read(ref _epoch) || Demo is not null || !_monitorRunning) return;
        LastScan = scan;
        LastEvaluation = stable;
        var targets = stable.GlowWindows
            .Where(w => w.Frame is { } f && GlowGeometry.IsUsable(f))
            .Select(w => new GlowTarget(w.Id, w.Frame!.Value))
            .ToList();
        try
        {
            _overlay.Apply(targets);
        }
        catch (Exception)
        {
            ClearGlowsAfterFault();
            return;
        }
        // Muted with a window to frame, but none of its frames could be used: the glow is missing, say so.
        var glowLost = stable.Status.Kind == StatusKind.Muted && stable.GlowWindows.Count > 0 && targets.Count == 0;
        Status = glowLost ? MuteStatus.Unknown(UnknownReason.GlowUnavailable) : stable.Status;
    }

    private void Handle(int epoch, IReadOnlyList<FrameUpdate> updates)
    {
        if (epoch != Volatile.Read(ref _epoch) || Demo is not null || !_monitorRunning) return;
        var frames = new Dictionary<string, RectI?>();
        foreach (var update in updates) frames[update.Id] = update.IsMinimized ? null : update.Frame;
        try
        {
            _overlay.UpdateFrames(frames);
        }
        catch (Exception)
        {
            ClearGlowsAfterFault();
            return;
        }
        PublishIfChanged();
    }
}
