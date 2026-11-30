namespace MuteGlow.Core;

/// <summary>
/// A platform-neutral snapshot of one UI Automation element: only what MuteGlow reads.
/// Live scans produce flat lists of these (no children); tests build trees to simulate Teams.
/// </summary>
public sealed record UiaNode(
    string ControlType,
    string? Name = null,
    string? AutomationId = null,
    bool? IsEnabled = null,
    IReadOnlyList<UiaNode>? Children = null)
{
    public IReadOnlyList<UiaNode> Kids => Children ?? [];

    /// <summary>This node and every descendant, depth first.</summary>
    public IEnumerable<UiaNode> SelfAndDescendants()
    {
        var stack = new Stack<UiaNode>();
        stack.Push(this);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            yield return node;
            for (var i = node.Kids.Count - 1; i >= 0; i--) stack.Push(node.Kids[i]);
        }
    }
}

/// <summary>UI Automation control-type names MuteGlow cares about.</summary>
public static class UiaControlTypes
{
    public const string Window = "Window";
    public const string Document = "Document";
    public const string Button = "Button";
    public const string CheckBox = "CheckBox";
    public const string RadioButton = "RadioButton";
    public const string SplitButton = "SplitButton";

    /// <summary>Control types whose name may be read as a call control. Everything else is ignored.</summary>
    public static readonly IReadOnlySet<string> Controls = new HashSet<string>
    {
        Button, CheckBox, RadioButton, SplitButton,
    };
}

/// <summary>A microphone control found inside a Teams window.</summary>
public sealed record MicControl(string Name, string ControlType, MicReading Reading, bool? IsEnabled = null);

/// <summary>How one Teams window's controls agree about the microphone.</summary>
public enum WindowMicState
{
    NoMicControl,
    Muted,
    Unmuted,
    Conflicting,
}

/// <summary>The result of inspecting one Teams window's UI Automation elements.</summary>
public sealed record WindowInspection
{
    public IReadOnlyList<MicControl> MicControls { get; init; } = [];

    /// <summary>Names of Leave / Hang up controls: weak evidence the window is an active call.</summary>
    public IReadOnlyList<string> CallHintLabels { get; init; } = [];

    public int NodeCount { get; init; }

    /// <summary>True when the scan hit its budget before covering the whole tree.</summary>
    public bool Truncated { get; init; }

    /// <summary>True when a Document element was seen, i.e. Teams exposed its web UI to UI Automation.</summary>
    public bool HasWebContent { get; init; } = true;

    /// <summary>Control names from the meeting vocabulary (mute, camera, share...). For diagnostics only.</summary>
    public IReadOnlyList<string> RelatedLabels { get; init; } = [];

    /// <summary>Allow-listed AutomationIds that were present (e.g. microphone-button). For diagnostics only.</summary>
    public IReadOnlyList<string> RelatedIds { get; init; } = [];

    public WindowMicState MicState
    {
        get
        {
            var muted = MicControls.Any(c => c.Reading == MicReading.Muted);
            var unmuted = MicControls.Any(c => c.Reading == MicReading.Unmuted);
            return (muted, unmuted) switch
            {
                (false, false) => WindowMicState.NoMicControl,
                (true, false) => WindowMicState.Muted,
                (false, true) => WindowMicState.Unmuted,
                _ => WindowMicState.Conflicting,
            };
        }
    }
}

public static class TeamsInspector
{
    private const int MaxRelated = 60;

    /// <summary>Searches one window's element tree for microphone controls. Pure: works on fixtures and live scans alike.</summary>
    public static WindowInspection Inspect(UiaNode root, bool truncated = false, MicLabelMatcher? matcher = null) =>
        Inspect(root.SelfAndDescendants(), truncated, matcher);

    public static WindowInspection Inspect(IEnumerable<UiaNode> nodes, bool truncated = false, MicLabelMatcher? matcher = null)
    {
        matcher ??= new MicLabelMatcher();
        var controls = new List<MicControl>();
        var hints = new List<string>();
        var related = new List<string>();
        var relatedIds = new HashSet<string>(StringComparer.Ordinal);
        var count = 0;
        var sawDocument = false;

        foreach (var node in nodes)
        {
            count++;
            if (node.ControlType == UiaControlTypes.Document) sawDocument = true;
            if (!UiaControlTypes.Controls.Contains(node.ControlType)) continue;

            if (MicLabelMatcher.IsReportableAutomationId(node.AutomationId)) relatedIds.Add(node.AutomationId!);
            var name = node.Name;

            // Only the canonical (normalised) vocabulary label is kept, never the raw name, so a shortcut
            // hint or trailing text Teams appends to a control name cannot reach the report.
            if (name is not null && related.Count < MaxRelated && MicLabelMatcher.IsMeetingVocabulary(name))
                related.Add(MicLabelMatcher.Normalize(name));

            var reading = matcher.Reading(name, node.AutomationId);
            if (reading is { } r)
            {
                controls.Add(new MicControl(name!, node.ControlType, r, node.IsEnabled));
            }
            else if (MicLabelMatcher.IsCallEndLabel(name)
                     || string.Equals(node.AutomationId, MicLabelMatcher.HangUpAutomationId, StringComparison.Ordinal))
            {
                hints.Add(name ?? MicLabelMatcher.HangUpAutomationId);
            }
        }

        return new WindowInspection
        {
            MicControls = controls,
            CallHintLabels = hints,
            NodeCount = count,
            Truncated = truncated,
            HasWebContent = sawDocument,
            RelatedLabels = related,
            RelatedIds = relatedIds.Order(StringComparer.Ordinal).ToList(),
        };
    }
}
