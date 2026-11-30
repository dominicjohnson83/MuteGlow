namespace MuteGlow.Core;

/// <summary>One Teams top-level window as seen by a scan.</summary>
public sealed record WindowScan(string Id, RectI? Frame, bool IsMinimized, WindowInspection Inspection);

/// <summary>Everything one pass over Microsoft Teams found.</summary>
public sealed record TeamsScan(bool TeamsRunning, IReadOnlyList<WindowScan> Windows)
{
    public static readonly TeamsScan NotRunning = new(false, []);

    public TeamsScan(bool teamsRunning) : this(teamsRunning, []) { }

    /// <summary>
    /// True when the source could not cover everything it found: a window it failed to read, or more
    /// windows than its cap. Such a scan never yields a definite muted/unmuted/no-call answer.
    /// </summary>
    public bool Incomplete { get; init; }

    /// <summary>A scan that failed outright: Teams is running but nothing could be read.</summary>
    public static TeamsScan Failed() => new(true, []) { Incomplete = true };
}

public enum UnknownReason
{
    /// <summary>Teams' web UI is not exposed to UI Automation (no Document element in any window).</summary>
    TeamsTreeUnavailable,

    /// <summary>A window looks like a call (Leave / Hang up) but no microphone control could be read.</summary>
    MicControlNotFound,

    /// <summary>A mic control is visible but nothing confirms an active call (e.g. the pre-join screen).</summary>
    ActiveCallUnconfirmed,

    /// <summary>Controls in one or more windows disagree about the mic state.</summary>
    ConflictingSignals,

    /// <summary>The scan could not read every Teams window (or hit its limits), so nothing definite can be said.</summary>
    ScanIncomplete,

    /// <summary>The mic state may be known, but the glow could not be drawn.</summary>
    GlowUnavailable,

    /// <summary>Teams did not answer UI Automation in time (or earlier requests are still stuck).</summary>
    TeamsNotResponding,

    /// <summary>Monitoring has just (re)started and the first scan hasn't landed yet.</summary>
    Starting,
}

public enum StatusKind
{
    Disabled,
    TeamsNotRunning,
    NoCall,
    Unmuted,
    Muted,
    Unknown,
    Demo,
}

/// <summary>The user-facing mic status. Muted, unmuted and unknown are deliberately distinct.</summary>
public sealed record MuteStatus(StatusKind Kind, UnknownReason? Reason = null, bool DemoMuted = false)
{
    public static readonly MuteStatus Disabled = new(StatusKind.Disabled);
    public static readonly MuteStatus TeamsNotRunning = new(StatusKind.TeamsNotRunning);
    public static readonly MuteStatus NoCall = new(StatusKind.NoCall);
    public static readonly MuteStatus Unmuted = new(StatusKind.Unmuted);
    public static readonly MuteStatus Muted = new(StatusKind.Muted);

    public static MuteStatus Unknown(UnknownReason reason) => new(StatusKind.Unknown, reason);

    /// <summary>Demo/test mode: simulated, never derived from Teams.</summary>
    public static MuteStatus Demo(bool muted) => new(StatusKind.Demo, DemoMuted: muted);
}

/// <summary>A scan reduced to a status plus the windows that should glow.</summary>
public sealed record Evaluation(
    MuteStatus Status,
    IReadOnlyList<WindowScan> GlowWindows,
    IReadOnlyList<WindowScan> CallWindows)
{
    public Evaluation(MuteStatus status) : this(status, [], []) { }
}

public static class StatusEvaluator
{
    public static Evaluation Evaluate(TeamsScan scan)
    {
        if (!scan.TeamsRunning) return new Evaluation(MuteStatus.TeamsNotRunning);

        // Anything the source could not fully read (a failed or skipped window, a truncated tree) means
        // controls may be hidden from us, so no definite answer is given.
        var incomplete = scan.Incomplete || scan.Windows.Any(w => w.Inspection.Truncated);

        var micWindows = scan.Windows.Where(w => w.Inspection.MicState != WindowMicState.NoMicControl).ToList();
        var callWindows = micWindows.Where(w => w.Inspection.CallHintLabels.Count > 0).ToList();

        if (callWindows.Count == 0)
        {
            if (micWindows.Count > 0) return new Evaluation(MuteStatus.Unknown(UnknownReason.ActiveCallUnconfirmed));
            if (scan.Windows.Any(w => w.Inspection.CallHintLabels.Count > 0))
                return new Evaluation(MuteStatus.Unknown(UnknownReason.MicControlNotFound));
            if (scan.Windows.Count > 0 && !scan.Windows.Any(w => w.Inspection.HasWebContent))
                return new Evaluation(MuteStatus.Unknown(UnknownReason.TeamsTreeUnavailable));
            if (incomplete)
                return new Evaluation(MuteStatus.Unknown(UnknownReason.ScanIncomplete));
            return new Evaluation(MuteStatus.NoCall);
        }

        var states = callWindows.Select(w => w.Inspection.MicState).ToHashSet();
        if (states.Contains(WindowMicState.Conflicting)
            || (states.Contains(WindowMicState.Muted) && states.Contains(WindowMicState.Unmuted)))
        {
            return new Evaluation(MuteStatus.Unknown(UnknownReason.ConflictingSignals), [], callWindows);
        }

        // Another window that looks like a call but whose mic control could not be read might be the one
        // that disagrees, so the readable window alone is not enough to claim a definite state.
        if (scan.Windows.Any(w => w.Inspection.MicState == WindowMicState.NoMicControl && w.Inspection.CallHintLabels.Count > 0))
            return new Evaluation(MuteStatus.Unknown(UnknownReason.MicControlNotFound), [], callWindows);

        if (incomplete)
            return new Evaluation(MuteStatus.Unknown(UnknownReason.ScanIncomplete), [], callWindows);

        if (states.Count == 1 && states.Contains(WindowMicState.Muted))
        {
            var shown = callWindows.Where(w => !w.IsMinimized).ToList();
            var visible = shown.Where(w => w.Frame is not null).ToList();
            // A window that should be on screen but has no readable position can't be framed: say so
            // instead of claiming muted while one of them has no glow.
            if (visible.Count < shown.Count)
                return new Evaluation(MuteStatus.Unknown(UnknownReason.GlowUnavailable), [], callWindows);
            return new Evaluation(MuteStatus.Muted, visible, callWindows);
        }

        return new Evaluation(MuteStatus.Unmuted, [], callWindows);
    }

    /// <summary>
    /// A debounced state may be held for a moment while a fresh read disagrees (for example an unknown
    /// reading during the grace period). The held state is kept, but where to glow is never stale:
    /// a window that is gone or minimized in the fresh scan loses its glow immediately, and a window
    /// that moved is framed at its new position. If the scan itself was incomplete, a window it did not
    /// report is kept (it may simply not have been read) and the cheap frame poll decides.
    /// </summary>
    public static Evaluation RefreshGlowTargets(Evaluation held, TeamsScan scan)
    {
        if (held.GlowWindows.Count == 0) return held;

        var fresh = new Dictionary<string, WindowScan>(StringComparer.Ordinal);
        foreach (var window in scan.Windows) fresh.TryAdd(window.Id, window);

        var kept = new List<WindowScan>();
        foreach (var previous in held.GlowWindows)
        {
            if (fresh.TryGetValue(previous.Id, out var now))
            {
                if (!now.IsMinimized && now.Frame is not null) kept.Add(previous with { Frame = now.Frame, IsMinimized = false });
            }
            else if (scan.Incomplete)
            {
                kept.Add(previous);
            }
        }
        return kept.Count == held.GlowWindows.Count && kept.SequenceEqual(held.GlowWindows) ? held : held with { GlowWindows = kept };
    }
}

/// <summary>
/// Debounces raw evaluations so a single misread never flashes or clears the glow.
/// <list type="bullet">
/// <item>A change to a different definite state needs <see cref="ConfirmSamples"/> consecutive agreeing samples.</item>
/// <item>While muted or unmuted, an unknown reading is tolerated for <see cref="UnknownGrace"/> (the Teams toolbar re-renders).</item>
/// <item>Teams quitting is reported immediately.</item>
/// </list>
/// </summary>
public sealed class StatusStabilizer
{
    private StatusKind? _pendingKind;
    private int _pendingCount;
    private DateTimeOffset? _unknownSince;

    public StatusStabilizer(Evaluation? initial = null, int confirmSamples = 2, TimeSpan? unknownGrace = null)
    {
        Stable = initial ?? new Evaluation(MuteStatus.TeamsNotRunning);
        ConfirmSamples = confirmSamples;
        UnknownGrace = unknownGrace ?? TimeSpan.FromSeconds(2);
    }

    public int ConfirmSamples { get; }
    public TimeSpan UnknownGrace { get; }
    public Evaluation Stable { get; private set; }

    public void Reset(Evaluation? to = null)
    {
        Stable = to ?? new Evaluation(MuteStatus.TeamsNotRunning);
        ClearPending();
    }

    public Evaluation Ingest(Evaluation raw, DateTimeOffset now)
    {
        var rawKind = raw.Status.Kind;

        if (rawKind == Stable.Status.Kind)
        {
            ClearPending();
            Stable = raw;
            return Stable;
        }

        if (rawKind == StatusKind.TeamsNotRunning)
        {
            Reset(raw);
            return Stable;
        }

        if (rawKind == StatusKind.Unknown && Stable.Status.Kind is StatusKind.Muted or StatusKind.Unmuted)
        {
            _pendingKind = null;
            _pendingCount = 0;
            var since = _unknownSince ?? now;
            _unknownSince = since;
            if (now - since >= UnknownGrace) Adopt(raw);
            return Stable;
        }

        _unknownSince = null;
        if (_pendingKind == rawKind)
        {
            _pendingCount++;
        }
        else
        {
            _pendingKind = rawKind;
            _pendingCount = 1;
        }
        if (_pendingCount >= ConfirmSamples) Adopt(raw);
        return Stable;
    }

    private void Adopt(Evaluation raw)
    {
        Stable = raw;
        ClearPending();
    }

    private void ClearPending()
    {
        _pendingKind = null;
        _pendingCount = 0;
        _unknownSince = null;
    }
}
