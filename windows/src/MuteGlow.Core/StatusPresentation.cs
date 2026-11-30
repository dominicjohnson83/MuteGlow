namespace MuteGlow.Core;

public enum StatusIcon
{
    Live,
    Muted,
    Unknown,
    Off,
    Demo,
}

/// <summary>The words and icon the tray menu shows for a status. Kept separate so the wording is testable.</summary>
public sealed record StatusPresentation(StatusIcon Icon, string Headline, string? Detail = null)
{
    public const string DemoDetail = "Demo mode is simulated. It is not reading Teams.";

    public static StatusPresentation For(MuteStatus status, bool minimizedWhileMuted = false) => status.Kind switch
    {
        StatusKind.Disabled => new(StatusIcon.Off, "Glow is turned off"),
        StatusKind.TeamsNotRunning => new(StatusIcon.Off, "Teams isn't running"),
        StatusKind.NoCall => new(StatusIcon.Live, "No Teams call detected"),
        StatusKind.Unmuted => new(StatusIcon.Live, "Mic is live in Teams"),
        StatusKind.Muted => new(
            StatusIcon.Muted,
            "You're on mute in Teams",
            minimizedWhileMuted ? "The call window isn't visible (minimized or on another desktop), so there is no window to frame." : null),
        StatusKind.Unknown => new(StatusIcon.Unknown, "Mic state unknown", Explain(status.Reason)),
        StatusKind.Demo => new(
            StatusIcon.Demo,
            status.DemoMuted ? "DEMO: simulated mute" : "DEMO: simulated unmuted",
            DemoDetail),
        _ => new(StatusIcon.Unknown, "Mic state unknown"),
    };

    public static string? Explain(UnknownReason? reason) => reason switch
    {
        UnknownReason.TeamsTreeUnavailable => "Teams isn't exposing its window contents to UI Automation yet.",
        UnknownReason.MicControlNotFound => "A Teams call seems active, but its Mute/Unmute mic button couldn't be read.",
        UnknownReason.ActiveCallUnconfirmed => "A mic control is visible, but no Leave or Hang up control confirms an active call.",
        UnknownReason.ConflictingSignals => "Teams windows disagree about whether your mic is muted.",
        UnknownReason.ScanIncomplete => "MuteGlow couldn't read every Teams window completely, so it can't be sure.",
        UnknownReason.GlowUnavailable => "MuteGlow couldn't draw the glow. Check your mic in Teams.",
        UnknownReason.TeamsNotResponding => "Teams isn't answering UI Automation. Restarting Teams may clear it; if not, restart MuteGlow.",
        UnknownReason.Starting => "Checking Teams…",
        _ => null,
    };
}
