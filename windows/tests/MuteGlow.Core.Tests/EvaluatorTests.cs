using MuteGlow.Core;

namespace MuteGlow.Core.Tests;

public class StatusEvaluatorTests
{
    private static TeamsScan Running(params WindowScan[] windows) => new(true, windows);

    [Fact]
    public void NotRunning() =>
        Assert.Equal(StatusKind.TeamsNotRunning, StatusEvaluator.Evaluate(TeamsScan.NotRunning).Status.Kind);

    [Fact]
    public void RunningWithNoWindowsIsNoCall() =>
        Assert.Equal(StatusKind.NoCall, StatusEvaluator.Evaluate(Running()).Status.Kind);

    [Fact]
    public void ChatOnlyIsNoCallAndNeverMuted()
    {
        var result = StatusEvaluator.Evaluate(Running(Fixtures.Scan(Fixtures.ChatWindow())));
        Assert.Equal(MuteStatus.NoCall, result.Status);
        Assert.Empty(result.GlowWindows);
    }

    [Fact]
    public void MutedCallGlowsOnlyTheCallWindow()
    {
        var call = Fixtures.Scan(Fixtures.CallWindow("Unmute mic"), "call");
        var chat = Fixtures.Scan(Fixtures.ChatWindow(), "chat");
        var result = StatusEvaluator.Evaluate(Running(chat, call));
        Assert.Equal(MuteStatus.Muted, result.Status);
        Assert.Equal(["call"], result.GlowWindows.Select(w => w.Id));
    }

    [Fact]
    public void UnmutedCallHasNoGlow()
    {
        var result = StatusEvaluator.Evaluate(Running(Fixtures.Scan(Fixtures.CallWindow("Mute mic"))));
        Assert.Equal(MuteStatus.Unmuted, result.Status);
        Assert.Empty(result.GlowWindows);
    }

    [Fact]
    public void PreJoinScreenIsUnknownNotMuted()
    {
        var prejoin = Fixtures.Scan(Fixtures.CallWindow("Unmute mic", withHangUp: false));
        var result = StatusEvaluator.Evaluate(Running(prejoin));
        Assert.Equal(MuteStatus.Unknown(UnknownReason.ActiveCallUnconfirmed), result.Status);
        Assert.Empty(result.GlowWindows);
    }

    [Fact]
    public void CallWithoutAReadableMicIsUnknown()
    {
        var result = StatusEvaluator.Evaluate(Running(Fixtures.Scan(Fixtures.CallWindow(mic: null))));
        Assert.Equal(MuteStatus.Unknown(UnknownReason.MicControlNotFound), result.Status);
    }

    [Fact]
    public void AReadableCallNextToAnUnreadableCallWindowIsUnknownNotLive()
    {
        var live = Fixtures.Scan(Fixtures.CallWindow("Mute mic"), "live");
        var unreadable = Fixtures.Scan(Fixtures.CallWindow(mic: null), "second");
        var result = StatusEvaluator.Evaluate(Running(live, unreadable));
        Assert.Equal(MuteStatus.Unknown(UnknownReason.MicControlNotFound), result.Status);
        Assert.Empty(result.GlowWindows);
    }

    [Fact]
    public void AMutedCallNextToAnUnreadableCallWindowIsUnknownNotMuted()
    {
        var muted = Fixtures.Scan(Fixtures.CallWindow("Unmute mic"), "muted");
        var unreadable = Fixtures.Scan(Fixtures.CallWindow(mic: null), "second");
        Assert.Equal(StatusKind.Unknown, StatusEvaluator.Evaluate(Running(muted, unreadable)).Status.Kind);
    }

    [Fact]
    public void WhenOneOfTwoMutedWindowsHasNoReadablePositionTheStatusDoesNotClaimAGlowForBoth()
    {
        var framed = Fixtures.Scan(Fixtures.CallWindow("Unmute mic"), "a");
        var unframed = Fixtures.Scan(Fixtures.CallWindow("Unmute mic"), "b") with { Frame = null };
        var result = StatusEvaluator.Evaluate(Running(framed, unframed));
        Assert.Equal(MuteStatus.Unknown(UnknownReason.GlowUnavailable), result.Status);
        Assert.Empty(result.GlowWindows);
    }

    [Fact]
    public void AMutedMinimizedWindowIsStillMutedWithNothingToFrame()
    {
        var minimized = Fixtures.Scan(Fixtures.CallWindow("Unmute mic"), "call", minimized: true) with { Frame = null };
        var result = StatusEvaluator.Evaluate(Running(minimized));
        Assert.Equal(StatusKind.Muted, result.Status.Kind);
        Assert.Empty(result.GlowWindows);
    }

    [Fact]
    public void UnexposedTreeIsUnknown()
    {
        var bare = Fixtures.Scan(new UiaNode(UiaControlTypes.Window, Children: [Fixtures.Button("Close")]));
        Assert.Equal(MuteStatus.Unknown(UnknownReason.TeamsTreeUnavailable), StatusEvaluator.Evaluate(Running(bare)).Status);
    }

    [Fact]
    public void TruncatedScanWithoutAnswerIsUnknown()
    {
        var truncated = Fixtures.Scan(Fixtures.ChatWindow(), truncated: true);
        Assert.Equal(MuteStatus.Unknown(UnknownReason.ScanIncomplete), StatusEvaluator.Evaluate(Running(truncated)).Status);
    }

    [Fact]
    public void AnIncompleteScanNeverGivesANoCallAnswer()
    {
        var scan = Running(Fixtures.Scan(Fixtures.ChatWindow())) with { Incomplete = true };
        Assert.Equal(MuteStatus.Unknown(UnknownReason.ScanIncomplete), StatusEvaluator.Evaluate(scan).Status);
        Assert.Equal(MuteStatus.Unknown(UnknownReason.ScanIncomplete), StatusEvaluator.Evaluate(TeamsScan.Failed()).Status);
    }

    [Fact]
    public void AnUnreadableSecondWindowCannotHideAConflictSoMutedIsNeverClaimed()
    {
        var muted = Fixtures.Scan(Fixtures.CallWindow("Unmute mic"), "a");
        var unreadable = Fixtures.Scan(Fixtures.ChatWindow(), "b", truncated: true);
        var result = StatusEvaluator.Evaluate(Running(muted, unreadable));
        Assert.Equal(MuteStatus.Unknown(UnknownReason.ScanIncomplete), result.Status);
        Assert.Empty(result.GlowWindows);

        var skipped = Running(muted) with { Incomplete = true };
        Assert.Equal(StatusKind.Unknown, StatusEvaluator.Evaluate(skipped).Status.Kind);
    }

    [Fact]
    public void AnIncompleteScanDoesNotHideARealConflict()
    {
        var a = Fixtures.Scan(Fixtures.CallWindow("Unmute mic"), "a");
        var b = Fixtures.Scan(Fixtures.CallWindow("Mute mic"), "b");
        var scan = Running(a, b) with { Incomplete = true };
        Assert.Equal(MuteStatus.Unknown(UnknownReason.ConflictingSignals), StatusEvaluator.Evaluate(scan).Status);
    }

    [Fact]
    public void HeldGlowTargetsFollowTheFreshScan()
    {
        var call = Fixtures.Scan(Fixtures.CallWindow("Unmute mic"), "call", new RectI(100, 100, 800, 600));
        var held = new Evaluation(MuteStatus.Muted, [call], [call]);

        var moved = Fixtures.Scan(Fixtures.CallWindow(null, false), "call", new RectI(300, 250, 900, 700));
        var refreshed = StatusEvaluator.RefreshGlowTargets(held, Running(moved));
        Assert.Equal(MuteStatus.Muted, refreshed.Status);
        Assert.Equal(new RectI(300, 250, 900, 700), refreshed.GlowWindows.Single().Frame);

        var minimized = Fixtures.Scan(Fixtures.CallWindow(null, false), "call", minimized: true);
        Assert.Empty(StatusEvaluator.RefreshGlowTargets(held, Running(minimized)).GlowWindows);
        Assert.Empty(StatusEvaluator.RefreshGlowTargets(held, Running(Fixtures.Scan(Fixtures.ChatWindow(), "other"))).GlowWindows);
    }

    [Fact]
    public void AWindowMissingFromAnIncompleteScanKeepsItsGlowForTheFramePollToJudge()
    {
        var call = Fixtures.Scan(Fixtures.CallWindow("Unmute mic"), "call");
        var held = new Evaluation(MuteStatus.Muted, [call], [call]);
        Assert.Single(StatusEvaluator.RefreshGlowTargets(held, TeamsScan.Failed()).GlowWindows);
    }

    [Fact]
    public void WindowsThatDisagreeAreUnknown()
    {
        var a = Fixtures.Scan(Fixtures.CallWindow("Unmute mic"), "a");
        var b = Fixtures.Scan(Fixtures.CallWindow("Mute mic"), "b");
        var result = StatusEvaluator.Evaluate(Running(a, b));
        Assert.Equal(MuteStatus.Unknown(UnknownReason.ConflictingSignals), result.Status);
        Assert.Empty(result.GlowWindows);
    }

    [Fact]
    public void ConflictingControlsInOneWindowAreUnknown()
    {
        var tree = Fixtures.CallWindow("Mute mic", true, Fixtures.Button("Unmute mic"));
        Assert.Equal(MuteStatus.Unknown(UnknownReason.ConflictingSignals),
            StatusEvaluator.Evaluate(Running(Fixtures.Scan(tree))).Status);
    }

    [Fact]
    public void MinimizedMutedCallIsStillMutedButHasNothingToFrame()
    {
        var result = StatusEvaluator.Evaluate(Running(Fixtures.Scan(Fixtures.CallWindow("Unmute mic"), minimized: true)));
        Assert.Equal(MuteStatus.Muted, result.Status);
        Assert.Empty(result.GlowWindows);
        Assert.Single(result.CallWindows);
    }

    [Fact]
    public void MutedWindowWithoutAFrameCannotGlowAndIsNotReportedAsPlainMuted()
    {
        var scan = new WindowScan("w", null, false, TeamsInspector.Inspect(Fixtures.CallWindow("Unmute mic")));
        var result = StatusEvaluator.Evaluate(Running(scan));
        Assert.Equal(MuteStatus.Unknown(UnknownReason.GlowUnavailable), result.Status);
        Assert.Empty(result.GlowWindows);
    }

    [Fact]
    public void TwoMutedCallWindowsBothGlow()
    {
        var a = Fixtures.Scan(Fixtures.CallWindow("Unmute mic"), "a");
        var b = Fixtures.Scan(Fixtures.CallWindow("Unmute mic"), "b", new RectI(2000, 100, 800, 600));
        var result = StatusEvaluator.Evaluate(Running(a, b));
        Assert.Equal(["a", "b"], result.GlowWindows.Select(w => w.Id));
    }

    [Fact]
    public void ADemoStatusIsNeverMuted()
    {
        Assert.NotEqual(MuteStatus.Muted, MuteStatus.Demo(true));
        Assert.Equal(StatusKind.Demo, MuteStatus.Demo(true).Kind);
    }
}

public class StatusStabilizerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 1, 1, 9, 0, 0, TimeSpan.Zero);
    private static Evaluation Muted => new(MuteStatus.Muted);
    private static Evaluation Unmuted => new(MuteStatus.Unmuted);
    private static Evaluation Unknown => new(MuteStatus.Unknown(UnknownReason.MicControlNotFound));
    private static Evaluation NoCall => new(MuteStatus.NoCall);
    private static Evaluation Quit => new(MuteStatus.TeamsNotRunning);

    [Fact]
    public void AChangeNeedsTwoAgreeingSamples()
    {
        var s = new StatusStabilizer();
        Assert.Equal(StatusKind.TeamsNotRunning, s.Ingest(Muted, T0).Status.Kind);
        Assert.Equal(StatusKind.Muted, s.Ingest(Muted, T0.AddMilliseconds(500)).Status.Kind);
    }

    [Fact]
    public void ASingleGlitchNeverFlipsTheState()
    {
        var s = new StatusStabilizer(Unmuted);
        Assert.Equal(StatusKind.Unmuted, s.Ingest(Muted, T0).Status.Kind);
        Assert.Equal(StatusKind.Unmuted, s.Ingest(Unmuted, T0.AddMilliseconds(500)).Status.Kind);
        Assert.Equal(StatusKind.Unmuted, s.Ingest(Muted, T0.AddMilliseconds(1000)).Status.Kind);
    }

    [Fact]
    public void UnknownIsToleratedBrieflyThenReported()
    {
        var s = new StatusStabilizer(Muted);
        Assert.Equal(StatusKind.Muted, s.Ingest(Unknown, T0).Status.Kind);
        Assert.Equal(StatusKind.Muted, s.Ingest(Unknown, T0.AddMilliseconds(1500)).Status.Kind);
        Assert.Equal(StatusKind.Unknown, s.Ingest(Unknown, T0.AddSeconds(2)).Status.Kind);
    }

    [Fact]
    public void ARecoveryRestartsTheUnknownGraceClock()
    {
        var s = new StatusStabilizer(Muted);
        s.Ingest(Unknown, T0);
        s.Ingest(Muted, T0.AddMilliseconds(1500));
        Assert.Equal(StatusKind.Muted, s.Ingest(Unknown, T0.AddMilliseconds(2500)).Status.Kind);
        Assert.Equal(StatusKind.Muted, s.Ingest(Unknown, T0.AddMilliseconds(4000)).Status.Kind);
        Assert.Equal(StatusKind.Unknown, s.Ingest(Unknown, T0.AddMilliseconds(4600)).Status.Kind);
    }

    [Fact]
    public void QuittingTeamsIsImmediate()
    {
        var s = new StatusStabilizer(Muted);
        Assert.Equal(StatusKind.TeamsNotRunning, s.Ingest(Quit, T0).Status.Kind);
    }

    [Fact]
    public void MeetingEndClearsTheGlowAfterConfirmation()
    {
        var s = new StatusStabilizer(Muted);
        Assert.Equal(StatusKind.Muted, s.Ingest(NoCall, T0).Status.Kind);
        Assert.Equal(StatusKind.NoCall, s.Ingest(NoCall, T0.AddMilliseconds(500)).Status.Kind);
    }

    [Fact]
    public void SameKindUpdatesRefreshTheGlowWindows()
    {
        var first = Fixtures.Scan(Fixtures.CallWindow("Unmute mic"), "a");
        var second = Fixtures.Scan(Fixtures.CallWindow("Unmute mic"), "b");
        var s = new StatusStabilizer(Fixtures.Eval(MuteStatus.Muted, first));
        var result = s.Ingest(Fixtures.Eval(MuteStatus.Muted, second), T0);
        Assert.Equal(["b"], result.GlowWindows.Select(w => w.Id));
    }

    [Fact]
    public void UnmutingClearsTheGlowOnlyAfterTwoSamples()
    {
        var s = new StatusStabilizer(Muted);
        Assert.Equal(StatusKind.Muted, s.Ingest(Unmuted, T0).Status.Kind);
        Assert.Equal(StatusKind.Unmuted, s.Ingest(Unmuted, T0.AddMilliseconds(500)).Status.Kind);
    }
}
