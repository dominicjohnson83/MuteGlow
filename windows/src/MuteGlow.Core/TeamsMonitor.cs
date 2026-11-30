namespace MuteGlow.Core;

/// <summary>Tuning for the monitor's cadence. Defaults balance responsiveness against load on Teams.</summary>
public sealed record MonitorTiming
{
    /// <summary>Base tick; also the cadence of cheap re-reads of an already-found mic button.</summary>
    public TimeSpan Tick { get; init; } = TimeSpan.FromMilliseconds(500);

    /// <summary>How often a window with no mic control is fully re-scanned (looking for a call starting).</summary>
    public TimeSpan IdleFullScan { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>How often a window with a mic control is fully re-scanned (guarding against a re-rendered toolbar).</summary>
    public TimeSpan TrackedFullScan { get; init; } = TimeSpan.FromSeconds(6);

    /// <summary>Poll interval for glow-window frames while a glow is shown.</summary>
    public TimeSpan FramePoll { get; init; } = TimeSpan.FromMilliseconds(50);
}

/// <summary>A tracked window's current frame. A null frame means it vanished or is not usable.</summary>
public sealed record FrameUpdate(string Id, RectI? Frame, bool IsMinimized);

/// <summary>Thrown by a source when Teams did not answer in time. The monitor reports it as an unknown mic state.</summary>
public sealed class TeamsNotRespondingException(string message) : Exception(message);

/// <summary>Reads Teams. The real implementation uses UI Automation and Win32; tests use a fake. Read-only.</summary>
public interface ITeamsSource
{
    /// <summary>One pass over Teams, with the source's own caching of expensive reads.</summary>
    TeamsScan Scan(MicLabelMatcher matcher);

    /// <summary>Cheap, UI-Automation-free read of window frames; used to keep a glow glued to its window.</summary>
    IReadOnlyList<FrameUpdate> ReadFrames(IReadOnlyCollection<string> windowIds);

    /// <summary>Forgets cached elements, e.g. when monitoring stops.</summary>
    void Reset();
}

public interface ITeamsMonitor
{
    /// <summary>Raised on a background thread with the debounced evaluation and the raw scan behind it.</summary>
    event Action<Evaluation, TeamsScan>? Evaluated;

    /// <summary>Raised on a background thread with fresh frames for the windows currently glowing.</summary>
    event Action<IReadOnlyList<FrameUpdate>>? FramesUpdated;

    MicLabelMatcher Matcher { get; set; }

    void Start();
    void Stop();

    /// <summary>Synchronous one-shot scan (no debouncing) for diagnostics.</summary>
    TeamsScan ScanOnce();
}

/// <summary>
/// Drives an <see cref="ITeamsSource"/>: scans, evaluates, debounces and publishes, and polls frames
/// while a glow is up. <see cref="Tick"/> and <see cref="PollFrames"/> are public so tests can run
/// the loop deterministically without timers.
/// </summary>
public sealed class TeamsMonitor : ITeamsMonitor
{
    private readonly ITeamsSource _source;
    private readonly MonitorTiming _timing;
    private readonly Func<DateTimeOffset> _clock;
    private readonly object _gate = new();
    private readonly object _scanGate = new();
    private static readonly Evaluation StartingEvaluation = new(MuteStatus.Unknown(UnknownReason.Starting));
    private readonly StatusStabilizer _stabilizer = new(StartingEvaluation);

    private Timer? _scanTimer;
    private Timer? _frameTimer;
    private string[] _glowIds = [];
    private int _generation;
    private volatile MicLabelMatcher _matcher = new();
    private volatile bool _needsReset;
    private readonly bool _useTimers;
    private bool _running;

    /// <param name="useTimers">False lets tests drive <see cref="Tick"/> and <see cref="PollFrames"/> by hand.</param>
    public TeamsMonitor(ITeamsSource source, MonitorTiming? timing = null, Func<DateTimeOffset>? clock = null, bool useTimers = true)
    {
        _source = source;
        _timing = timing ?? new MonitorTiming();
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _useTimers = useTimers;
    }

    public event Action<Evaluation, TeamsScan>? Evaluated;
    public event Action<IReadOnlyList<FrameUpdate>>? FramesUpdated;

    public MicLabelMatcher Matcher
    {
        get => _matcher;
        set => _matcher = value;
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_running) return;
            _running = true;
            if (_useTimers) _scanTimer = new Timer(_ => Guarded(Tick), null, TimeSpan.Zero, _timing.Tick);
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            _running = false;
            Interlocked.Increment(ref _generation);
            _scanTimer?.Dispose();
            _scanTimer = null;
            _frameTimer?.Dispose();
            _frameTimer = null;
            _glowIds = [];
        }
        _needsReset = true;
    }

    public TeamsScan ScanOnce()
    {
        lock (_scanGate) return _source.Scan(_matcher);
    }

    public void Tick()
    {
        if (!Monitor.TryEnter(_scanGate)) return;
        try
        {
            int generation;
            lock (_gate)
            {
                // A timer callback queued before Stop() can still arrive afterwards; it must neither scan
                // nor publish for a monitor that is not running, and its result belongs to this generation.
                if (!_running) return;
                generation = _generation;
            }

            if (_needsReset)
            {
                _needsReset = false;
                _stabilizer.Reset(StartingEvaluation);
                _source.Reset();
            }

            TeamsScan scan;
            Evaluation raw;
            try
            {
                scan = _source.Scan(_matcher);
                raw = StatusEvaluator.Evaluate(scan);
            }
            catch (Exception ex)
            {
                // A failed read is "unknown", never "unmuted": the stabilizer keeps the previous
                // state through a brief hiccup and reports unknown if it persists.
                scan = TeamsScan.Failed();
                raw = new Evaluation(MuteStatus.Unknown(
                    ex is TeamsNotRespondingException ? UnknownReason.TeamsNotResponding : UnknownReason.ScanIncomplete));
            }

            lock (_gate)
            {
                if (generation != _generation) return;
            }

            var stable = StatusEvaluator.RefreshGlowTargets(_stabilizer.Ingest(raw, _clock()), scan);
            lock (_gate)
            {
                if (generation != Volatile.Read(ref _generation)) return;
                _glowIds = stable.GlowWindows.Select(w => w.Id).ToArray();
                UpdateFrameTimer();
                // Raised under the gate, so once Stop() returns nothing more is delivered. Handlers only
                // marshal to the UI thread; they must not block.
                Evaluated?.Invoke(stable, scan);
            }
        }
        finally
        {
            Monitor.Exit(_scanGate);
        }
    }

    public void PollFrames()
    {
        string[] ids;
        int generation;
        lock (_gate)
        {
            ids = _glowIds;
            generation = _generation;
        }
        if (ids.Length == 0) return;

        IReadOnlyList<FrameUpdate> updates;
        try
        {
            updates = _source.ReadFrames(ids);
        }
        catch (Exception)
        {
            return;
        }
        if (updates.Count == 0) return;
        lock (_gate)
        {
            if (generation != _generation) return;
            FramesUpdated?.Invoke(updates);
        }
    }

    // A timer callback that throws would take the whole process down; a failed pass is simply skipped.
    private static void Guarded(Action action)
    {
        try
        {
            action();
        }
        catch (Exception)
        {
            // The next tick retries.
        }
    }

    // Called with _gate held. Timers exist only between Start() and Stop().
    private void UpdateFrameTimer()
    {
        if (!_running || !_useTimers) return;
        if (_glowIds.Length == 0)
        {
            _frameTimer?.Dispose();
            _frameTimer = null;
        }
        else if (_frameTimer is null)
        {
            _frameTimer = new Timer(_ => Guarded(PollFrames), null, TimeSpan.Zero, _timing.FramePoll);
        }
    }
}
