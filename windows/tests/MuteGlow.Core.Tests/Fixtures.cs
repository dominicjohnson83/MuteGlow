using MuteGlow.Core;

namespace MuteGlow.Core.Tests;

/// <summary>
/// Simulated UI Automation trees. These are fixtures written from community-documented Teams
/// structure; they are NOT captured from a live Teams call and are not evidence of live detection.
/// </summary>
internal static class Fixtures
{
    public static UiaNode Button(string? name, string? id = null, string type = UiaControlTypes.Button, bool enabled = true) =>
        new(type, name, id, enabled);

    /// <summary>Wraps <paramref name="inner"/> in <paramref name="depth"/> levels of generic groups, like Teams' web UI.</summary>
    public static UiaNode Nested(IReadOnlyList<UiaNode> inner, int depth = 20)
    {
        var node = new UiaNode("Group", Children: inner);
        for (var i = 0; i < depth; i++) node = new UiaNode("Group", Children: [node]);
        return node;
    }

    public static UiaNode Web(params UiaNode[] content) =>
        new(UiaControlTypes.Window, Children: [new UiaNode(UiaControlTypes.Document, Children: [Nested(content)])]);

    /// <summary>A call window: toolbar with the given mic button name, plus Hang up and friends.</summary>
    public static UiaNode CallWindow(string? mic, bool withHangUp = true, params UiaNode[] extra)
    {
        var controls = new List<UiaNode>
        {
            Button("Turn camera on"), Button("Share content"), Button("Raise your hand"),
        };
        if (withHangUp) controls.Add(Button("Hang up", MicLabelMatcher.HangUpAutomationId));
        if (mic is not null) controls.Insert(0, Button(mic, MicLabelMatcher.MicAutomationId));
        controls.AddRange(extra);
        return Web([.. controls]);
    }

    /// <summary>A chat window with notification-mute and "Unmuted" filter controls that must never look like the mic.</summary>
    public static UiaNode ChatWindow() => Web(
        Button("Unmuted", type: UiaControlTypes.CheckBox),
        Button("Mute notifications"),
        Button("Mute"),
        Button("Unmute"),
        Button("Mute all"),
        Button("Mute Alex Example"),
        Button("Mute speaker"),
        Button("Chat"),
        Button("Calendar"));

    public static WindowScan Scan(
        UiaNode tree,
        string id = "w1",
        RectI? frame = null,
        bool minimized = false,
        bool truncated = false) =>
        new(id, frame ?? new RectI(100, 100, 800, 600), minimized, TeamsInspector.Inspect(tree, truncated));

    public static Evaluation Eval(MuteStatus status, params WindowScan[] glow) => new(status, glow, glow);
}
