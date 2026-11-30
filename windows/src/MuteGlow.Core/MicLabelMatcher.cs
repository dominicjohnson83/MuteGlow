using System.Text.RegularExpressions;

namespace MuteGlow.Core;

/// <summary>What the user's microphone is doing, as stated by an explicit Teams control.</summary>
public enum MicReading
{
    Muted,
    Unmuted,
}

/// <summary>
/// Maps the accessible name of a Teams call control to a microphone state.
/// <para>
/// The call toolbar's mic button names the <i>action</i> it will perform: "Mute mic" while the mic is
/// live and "Unmute mic" while it is muted. Only names that mention the microphone are accepted, so
/// chat-notification mute ("Mute notifications", the "Unmuted" chat filter), "Mute all", roster
/// entries for other people and speaker controls never match.
/// </para>
/// </summary>
public sealed class MicLabelMatcher
{
    /// <summary>The UI Automation AutomationId Teams gives its in-call microphone button.</summary>
    public const string MicAutomationId = "microphone-button";

    /// <summary>The UI Automation AutomationId Teams gives its in-call Leave / Hang up button.</summary>
    public const string HangUpAutomationId = "hangup-button";

    public static readonly IReadOnlySet<string> BuiltInMutedLabels = new HashSet<string>
    {
        "unmute mic", "unmute microphone", "unmute my mic", "unmute my microphone",
    };

    public static readonly IReadOnlySet<string> BuiltInUnmutedLabels = new HashSet<string>
    {
        "mute mic", "mute microphone", "mute my mic", "mute my microphone",
    };

    /// <summary>Labels of the in-call "end the call" button; weak evidence that a window is a call.</summary>
    public static readonly IReadOnlySet<string> CallEndLabels = new HashSet<string>
    {
        "hang up", "leave", "leave call", "leave meeting", "end call",
    };

    private static readonly HashSet<string> ReportableLabels = new(
        BuiltInMutedLabels.Concat(BuiltInUnmutedLabels).Concat(CallEndLabels)
            .Concat(new[] { "turn camera on", "turn camera off", "share content", "raise your hand" }));

    private static readonly HashSet<string> ReportableAutomationIds = new(StringComparer.Ordinal)
    {
        MicAutomationId, HangUpAutomationId, "video-button", "camera-button", "share-button", "raisehands-button",
    };

    private static readonly Regex TrailingParenthetical = new(@"\s*\([^)]*\)\s*$", RegexOptions.Compiled);
    private static readonly Regex ShortcutSuffix = new(
        @"\s*[,;:–—-]\s*(keyboard\s+)?shortcut\b.*$", RegexOptions.Compiled);
    private static readonly Regex KeyComboSuffix = new(
        @"\s*[,;]\s*(ctrl|control|alt|shift|win|windows|cmd|command)\s*\+.*$", RegexOptions.Compiled);
    private static readonly Regex Whitespace = new(@"\s+", RegexOptions.Compiled);

    /// <summary>Control names longer than this are never mic buttons and are not normalised (bounds regex work).</summary>
    public const int MaxNameLength = 256;

    /// <summary>At most this many custom labels per list are used, so a hand-edited settings file cannot bloat matching.</summary>
    public const int MaxCustomLabels = 32;

    /// <summary>Custom labels longer than this are ignored.</summary>
    public const int MaxCustomLabelLength = 64;

    private readonly HashSet<string> _muted;
    private readonly HashSet<string> _unmuted;

    /// <param name="extraMutedLabels">User-supplied names (non-English Teams) shown while muted.</param>
    /// <param name="extraUnmutedLabels">User-supplied names (non-English Teams) shown while live.</param>
    public MicLabelMatcher(IEnumerable<string?>? extraMutedLabels = null, IEnumerable<string?>? extraUnmutedLabels = null)
    {
        _muted = new HashSet<string>(BuiltInMutedLabels);
        _unmuted = new HashSet<string>(BuiltInUnmutedLabels);
        AddCustom(_muted, extraMutedLabels);
        AddCustom(_unmuted, extraUnmutedLabels);
    }

    private static void AddCustom(HashSet<string> set, IEnumerable<string?>? labels)
    {
        if (labels is null) return;
        var added = 0;
        foreach (var label in labels)
        {
            if (added >= MaxCustomLabels) break;
            if (string.IsNullOrWhiteSpace(label) || label.Length > MaxCustomLabelLength) continue;
            var normalized = Normalize(label);
            if (normalized.Length > 0 && set.Add(normalized)) added++;
        }
    }

    /// <summary>
    /// Returns null for anything that is not an explicit microphone mute/unmute control.
    /// A label present in both lists is ambiguous and also returns null.
    /// </summary>
    /// <param name="name">The control's UI Automation Name.</param>
    /// <param name="automationId">
    /// The control's AutomationId. The one extra rule it enables: the in-call
    /// <c>microphone-button</c> whose name is exactly "Mute"/"Unmute", which some Teams builds use.
    /// A bare "Mute"/"Unmute" on any other control never matches.
    /// </param>
    public MicReading? Reading(string? name, string? automationId = null)
    {
        if (name is null) return null;
        var label = Normalize(name);
        if (label.Length == 0) return null;

        var isMuted = _muted.Contains(label);
        var isUnmuted = _unmuted.Contains(label);
        if (!isMuted && !isUnmuted && string.Equals(automationId, MicAutomationId, StringComparison.Ordinal))
        {
            isMuted = label == "unmute";
            isUnmuted = label == "mute";
        }
        if (isMuted == isUnmuted) return null;
        return isMuted ? MicReading.Muted : MicReading.Unmuted;
    }

    /// <summary>
    /// Lower-cases, collapses whitespace and removes trailing keyboard-shortcut hints,
    /// e.g. "Mute mic (Ctrl+Shift+M)" becomes "mute mic".
    /// </summary>
    public static string Normalize(string raw)
    {
        if (raw.Length > MaxNameLength) return string.Empty;
        var s = raw.ToLowerInvariant().Replace('\u00A0', ' ').Trim();
        s = TrailingParenthetical.Replace(s, "");
        s = ShortcutSuffix.Replace(s, "");
        s = KeyComboSuffix.Replace(s, "");
        s = Whitespace.Replace(s, " ");
        return s.TrimEnd('.', ':', ' ');
    }

    public static bool IsCallEndLabel(string? name) => name is not null && CallEndLabels.Contains(Normalize(name));

    /// <summary>
    /// True for control names that belong to the call/meeting vocabulary. Diagnostics only ever
    /// reports names that pass this filter, so chat titles and message text are never exported.
    /// </summary>
    public static bool IsMeetingVocabulary(string name) => ReportableLabels.Contains(Normalize(name));

    public static bool IsReportableAutomationId(string? id) => id is not null && ReportableAutomationIds.Contains(id);
}
