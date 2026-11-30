using MuteGlow.Core;

namespace MuteGlow.Core.Tests;

public class MicLabelMatcherTests
{
    private readonly MicLabelMatcher _matcher = new();

    [Theory]
    [InlineData("Unmute mic", MicReading.Muted)]
    [InlineData("Mute mic", MicReading.Unmuted)]
    [InlineData("Unmute microphone", MicReading.Muted)]
    [InlineData("Mute microphone", MicReading.Unmuted)]
    [InlineData("Unmute my mic", MicReading.Muted)]
    public void ButtonLabelsDescribeTheActionNotTheState(string name, MicReading expected) =>
        Assert.Equal(expected, _matcher.Reading(name));

    [Theory]
    [InlineData("  UNMUTE   MIC ", MicReading.Muted)]
    [InlineData("Mute mic (Ctrl+Shift+M)", MicReading.Unmuted)]
    [InlineData("Mute mic, Ctrl+Shift+M", MicReading.Unmuted)]
    [InlineData("Unmute mic, keyboard shortcut Ctrl+Shift+M", MicReading.Muted)]
    [InlineData("Mute mic\u00A0", MicReading.Unmuted)]
    public void ToleratesCaseWhitespaceAndShortcutHints(string name, MicReading expected) =>
        Assert.Equal(expected, _matcher.Reading(name));

    [Theory]
    [InlineData("Mute")]
    [InlineData("Unmute")]
    [InlineData("Unmuted")]
    [InlineData("Muted")]
    [InlineData("Mute notifications")]
    [InlineData("Unmute notifications")]
    [InlineData("Mute all")]
    [InlineData("Mute Alex Example")]
    [InlineData("Mute speaker")]
    [InlineData("Mute chat")]
    [InlineData("Mute mic for everyone")]
    [InlineData("Microphone")]
    [InlineData("Mic")]
    [InlineData("Camera")]
    [InlineData("Turn camera on")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void NonMicMuteLabelsNeverMatch(string? name) => Assert.Null(_matcher.Reading(name));

    [Theory]
    [InlineData("Mute", MicReading.Unmuted)]
    [InlineData("Unmute", MicReading.Muted)]
    public void BareMuteIsOnlyAcceptedOnTheCallMicrophoneButton(string name, MicReading expected)
    {
        Assert.Equal(expected, _matcher.Reading(name, MicLabelMatcher.MicAutomationId));
        Assert.Null(_matcher.Reading(name, "some-other-button"));
        Assert.Null(_matcher.Reading(name, null));
    }

    [Fact]
    public void MicAutomationIdAloneNeverDecidesTheState()
    {
        Assert.Null(_matcher.Reading("Microphone", MicLabelMatcher.MicAutomationId));
        Assert.Null(_matcher.Reading(null, MicLabelMatcher.MicAutomationId));
        Assert.Null(_matcher.Reading("Mute all", MicLabelMatcher.MicAutomationId));
    }

    [Fact]
    public void CustomLabelsForOtherLanguages()
    {
        var french = new MicLabelMatcher(["Réactiver le micro"], ["Couper le micro"]);
        Assert.Equal(MicReading.Muted, french.Reading("réactiver le micro"));
        Assert.Equal(MicReading.Unmuted, french.Reading("Couper le micro"));
        Assert.Equal(MicReading.Muted, french.Reading("Unmute mic"));
        Assert.Null(new MicLabelMatcher().Reading("Couper le micro"));
    }

    [Fact]
    public void ALabelInBothListsIsAmbiguousAndIgnored()
    {
        var ambiguous = new MicLabelMatcher(["Toggle mic"], ["toggle mic"]);
        Assert.Null(ambiguous.Reading("Toggle mic"));
    }

    [Fact]
    public void BlankCustomLabelsAreIgnored()
    {
        var matcher = new MicLabelMatcher(["", "   "], [" "]);
        Assert.Null(matcher.Reading(""));
        Assert.Equal(MicReading.Muted, matcher.Reading("Unmute mic"));
    }

    [Theory]
    [InlineData("Hang up", true)]
    [InlineData("Leave", true)]
    [InlineData("LEAVE MEETING", true)]
    [InlineData("Leave a comment", false)]
    [InlineData("Leaves", false)]
    [InlineData(null, false)]
    public void CallEndLabels(string? name, bool expected) => Assert.Equal(expected, MicLabelMatcher.IsCallEndLabel(name));

    [Fact]
    public void MeetingVocabularyIsAnAllowList()
    {
        Assert.True(MicLabelMatcher.IsMeetingVocabulary("Mute mic (Ctrl+Shift+M)"));
        Assert.True(MicLabelMatcher.IsMeetingVocabulary("Turn camera on"));
        Assert.False(MicLabelMatcher.IsMeetingVocabulary("Chat with Alex Example"));
        Assert.False(MicLabelMatcher.IsMeetingVocabulary("Quarterly budget review"));
    }
}

public class TeamsInspectorTests
{
    [Fact]
    public void FindsTheMicButtonInADeeplyNestedTree()
    {
        var inspection = TeamsInspector.Inspect(Fixtures.CallWindow("Unmute mic"));
        Assert.Equal(WindowMicState.Muted, inspection.MicState);
        Assert.Single(inspection.MicControls);
        Assert.Single(inspection.CallHintLabels);
        Assert.True(inspection.HasWebContent);
        Assert.False(inspection.Truncated);
    }

    [Fact]
    public void LiveMicReadsAsUnmuted() =>
        Assert.Equal(WindowMicState.Unmuted, TeamsInspector.Inspect(Fixtures.CallWindow("Mute mic")).MicState);

    [Fact]
    public void ChatWindowControlsAreNeverTheMic()
    {
        var inspection = TeamsInspector.Inspect(Fixtures.ChatWindow());
        Assert.Equal(WindowMicState.NoMicControl, inspection.MicState);
        Assert.Empty(inspection.CallHintLabels);
    }

    [Fact]
    public void OnlyButtonLikeControlsAreRead()
    {
        var tree = Fixtures.Web(
            new UiaNode("Text", "Unmute mic"),
            new UiaNode("Edit", "Mute mic"),
            new UiaNode("ListItem", "Hang up"),
            new UiaNode(UiaControlTypes.Button, "Camera"));
        var inspection = TeamsInspector.Inspect(tree);
        Assert.Equal(WindowMicState.NoMicControl, inspection.MicState);
        Assert.Empty(inspection.CallHintLabels);
    }

    [Theory]
    [InlineData(UiaControlTypes.Button)]
    [InlineData(UiaControlTypes.CheckBox)]
    [InlineData(UiaControlTypes.RadioButton)]
    [InlineData(UiaControlTypes.SplitButton)]
    public void EveryButtonLikeControlTypeIsRead(string type)
    {
        var tree = Fixtures.Web(Fixtures.Button("Unmute mic", type: type));
        Assert.Equal(WindowMicState.Muted, TeamsInspector.Inspect(tree).MicState);
    }

    [Fact]
    public void ConflictingControlsInOneWindowAreReportedAsConflicting()
    {
        var tree = Fixtures.CallWindow("Mute mic", true, Fixtures.Button("Unmute mic"));
        Assert.Equal(WindowMicState.Conflicting, TeamsInspector.Inspect(tree).MicState);
    }

    [Fact]
    public void HangUpAutomationIdCountsAsACallHintEvenWithAnUnrecognisedName()
    {
        var tree = Fixtures.Web(
            Fixtures.Button("Unmute mic", MicLabelMatcher.MicAutomationId),
            Fixtures.Button("Colgar", MicLabelMatcher.HangUpAutomationId));
        Assert.Single(TeamsInspector.Inspect(tree).CallHintLabels);
    }

    [Fact]
    public void DocumentPresenceMeansWebContentIsExposed()
    {
        Assert.False(TeamsInspector.Inspect(new UiaNode(UiaControlTypes.Window, Children: [Fixtures.Button("OK")])).HasWebContent);
        Assert.True(TeamsInspector.Inspect(Fixtures.ChatWindow()).HasWebContent);
    }

    [Fact]
    public void DiagnosticsOnlyListMeetingVocabulary()
    {
        var tree = Fixtures.CallWindow("Mute mic", true,
            Fixtures.Button("Message from Alex Example: the secret launch is Tuesday"),
            Fixtures.Button("Project Falcon planning channel"));
        var inspection = TeamsInspector.Inspect(tree);
        Assert.Contains("mute mic", inspection.RelatedLabels);
        Assert.DoesNotContain(inspection.RelatedLabels, l => l.Contains("Alex") || l.Contains("Falcon"));
        Assert.Contains(MicLabelMatcher.MicAutomationId, inspection.RelatedIds);
    }

    [Fact]
    public void DiagnosticsReportCanonicalLabelsNotRawNamesWithTrailingText()
    {
        var tree = Fixtures.CallWindow("Mute mic", true,
            Fixtures.Button("Leave (Ctrl+Shift+H), Alex Example is presenting Project Falcon"));
        var related = TeamsInspector.Inspect(tree).RelatedLabels;
        Assert.DoesNotContain(related, l => l.Contains("Alex") || l.Contains("Falcon") || l.Contains("Ctrl"));
    }

    [Fact]
    public void OverlongNamesNeverMatchAnything()
    {
        var matcher = new MicLabelMatcher();
        Assert.Null(matcher.Reading("Unmute mic" + new string(' ', 300)));
        Assert.False(MicLabelMatcher.IsCallEndLabel("Leave" + new string('x', 300)));
        Assert.Equal(string.Empty, MicLabelMatcher.Normalize(new string('a', MicLabelMatcher.MaxNameLength + 1)));
    }

    [Fact]
    public void CustomLabelsToleratesNullsBlanksAndAbsurdLengths()
    {
        var many = Enumerable.Range(0, 100).Select(i => "Réactiver " + i).ToList();
        var matcher = new MicLabelMatcher(
            [null, "", "   ", new string('x', 500), "Réactiver le micro"], many);
        Assert.Equal(MicReading.Muted, matcher.Reading("Réactiver le micro"));
        Assert.Null(matcher.Reading(new string('x', 500)));
        // Only the first MaxCustomLabels of a list are used.
        Assert.Equal(MicReading.Unmuted, matcher.Reading("Réactiver 0"));
        Assert.Null(matcher.Reading("Réactiver 99"));
    }

    [Fact]
    public void CustomMatcherIsHonoured()
    {
        var tree = Fixtures.Web(Fixtures.Button("Réactiver le micro"), Fixtures.Button("Hang up"));
        var inspection = TeamsInspector.Inspect(tree, matcher: new MicLabelMatcher(["Réactiver le micro"], null));
        Assert.Equal(WindowMicState.Muted, inspection.MicState);
    }
}
