using MuteGlow.Core;

namespace MuteGlow.Core.Tests;

internal sealed class FakeSurface(GlowLayout layout) : IGlowSurface
{
    public GlowLayout Layout { get; private set; } = layout;
    public int Updates { get; private set; }
    public bool Disposed { get; private set; }

    public void Update(GlowLayout newLayout)
    {
        Assert.False(Disposed, "A disposed surface must never be updated.");
        Layout = newLayout;
        Updates++;
    }

    public void Dispose() => Disposed = true;
}

internal sealed class FakeSurfaceFactory : IGlowSurfaceFactory
{
    public List<FakeSurface> Created { get; } = [];
    public IEnumerable<FakeSurface> Live => Created.Where(s => !s.Disposed);

    public IGlowSurface Create(GlowLayout layout)
    {
        var surface = new FakeSurface(layout);
        Created.Add(surface);
        return surface;
    }
}

internal sealed class InlineDispatcher : IUiDispatcher
{
    public void Post(Action action) => action();
}

public class OverlayControllerTests
{
    private readonly FakeSurfaceFactory _factory = new();
    private readonly OverlayController _overlay;

    public OverlayControllerTests() => _overlay = new OverlayController(_factory, new FakeDisplays());

    private static GlowTarget Target(string id, int x = 200, int y = 150, int w = 800, int h = 600, string? badge = null) =>
        new(id, new RectI(x, y, w, h), badge);

    [Fact]
    public void ApplyCreatesOneGlowPerTargetAroundTheWindow()
    {
        _overlay.Apply([Target("a")]);
        Assert.Equal(["a"], _overlay.ActiveIds);
        Assert.Equal(new RectI(160, 110, 880, 680), _overlay.LayoutFor("a")!.Value.Bounds);
        Assert.Single(_factory.Live);
    }

    [Fact]
    public void ApplyingTheSameTargetsAgainDoesNotRecreateOrRedraw()
    {
        _overlay.Apply([Target("a")]);
        _overlay.Apply([Target("a")]);
        Assert.Single(_factory.Created);
        Assert.Equal(0, _factory.Created[0].Updates);
    }

    [Fact]
    public void ApplyFollowsAMovedAndResizedWindow()
    {
        _overlay.Apply([Target("a")]);
        _overlay.Apply([Target("a", 300, 200, 1000, 700)]);
        Assert.Single(_factory.Created);
        Assert.Equal(new RectI(260, 160, 1080, 780), _factory.Created[0].Layout.Bounds);
    }

    [Fact]
    public void ApplyRemovesGlowsThatAreNoLongerWanted()
    {
        _overlay.Apply([Target("a"), Target("b", 1000, 200)]);
        _overlay.Apply([Target("b", 1000, 200)]);
        Assert.Equal(["b"], _overlay.ActiveIds);
        Assert.True(_factory.Created[0].Disposed);
        Assert.False(_factory.Created[1].Disposed);
    }

    [Fact]
    public void ApplyingNothingClearsEverything()
    {
        _overlay.Apply([Target("a"), Target("b", 1000, 200)]);
        _overlay.Apply([]);
        Assert.Empty(_overlay.ActiveIds);
        Assert.Empty(_factory.Live);
    }

    [Fact]
    public void UnusableTargetsNeverGetAGlow()
    {
        _overlay.Apply([Target("tiny", w: 50, h: 50)]);
        Assert.Empty(_overlay.ActiveIds);
        Assert.Empty(_factory.Created);
    }

    [Fact]
    public void UpdateFramesMovesTheGlowWithoutRecreatingIt()
    {
        _overlay.Apply([Target("a")]);
        _overlay.UpdateFrames(new Dictionary<string, RectI?> { ["a"] = new RectI(500, 300, 800, 600) });
        Assert.Single(_factory.Created);
        Assert.Equal(new RectI(460, 260, 880, 680), _factory.Created[0].Layout.Bounds);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AMinimizedOrUnusableFrameRemovesTheGlow(bool unusable)
    {
        _overlay.Apply([Target("a")]);
        _overlay.UpdateFrames(new Dictionary<string, RectI?> { ["a"] = unusable ? new RectI(0, 0, 10, 10) : null });
        Assert.Empty(_overlay.ActiveIds);
        Assert.True(_factory.Created[0].Disposed);
    }

    [Fact]
    public void FrameUpdatesForUnknownIdsCreateNothing()
    {
        _overlay.UpdateFrames(new Dictionary<string, RectI?> { ["ghost"] = new RectI(0, 0, 800, 600) });
        Assert.Empty(_overlay.ActiveIds);
        Assert.Empty(_factory.Created);
    }

    [Fact]
    public void AGlowCanBeShownAgainAfterRemoval()
    {
        _overlay.Apply([Target("a")]);
        _overlay.UpdateFrames(new Dictionary<string, RectI?> { ["a"] = null });
        _overlay.Apply([Target("a")]);
        Assert.Equal(2, _factory.Created.Count);
        Assert.Equal(["a"], _overlay.ActiveIds);
        Assert.Single(_factory.Live);
    }

    [Fact]
    public void RemoveAllDisposesEverySurface()
    {
        _overlay.Apply([Target("a"), Target("b", 1000, 200)]);
        _overlay.RemoveAll();
        Assert.Empty(_overlay.ActiveIds);
        Assert.All(_factory.Created, s => Assert.True(s.Disposed));
    }

    [Fact]
    public void GlowMovingToAHighDpiMonitorUsesThatMonitorsScale()
    {
        _overlay.Apply([Target("a")]);
        _overlay.UpdateFrames(new Dictionary<string, RectI?> { ["a"] = new RectI(2200, 200, 1600, 1200) });
        var layout = _overlay.LayoutFor("a")!.Value;
        Assert.Equal(192u, layout.Dpi);
        Assert.Equal(new RectI(2200, 200, 1600, 1200).Inflate(80), layout.Bounds);
    }

    [Fact]
    public void MaximizingSwitchesToAnInsideGlow()
    {
        _overlay.Apply([Target("a")]);
        _overlay.UpdateFrames(new Dictionary<string, RectI?> { ["a"] = new RectI(0, 0, 1920, 1040) });
        Assert.Equal(GlowPlacement.Inside, _overlay.LayoutFor("a")!.Value.Placement);
    }

    [Fact]
    public void BadgeIsCarriedIntoTheLayout()
    {
        _overlay.Apply([Target("demo", badge: MuteGlowEngine.DemoBadge)]);
        Assert.Equal(MuteGlowEngine.DemoBadge, _overlay.LayoutFor("demo")!.Value.Badge);
        _overlay.UpdateFrames(new Dictionary<string, RectI?> { ["demo"] = new RectI(300, 300, 800, 600) });
        Assert.Equal(MuteGlowEngine.DemoBadge, _overlay.LayoutFor("demo")!.Value.Badge);
    }
}

internal sealed class FakeSource : ITeamsSource
{
    public TeamsScan Next { get; set; } = TeamsScan.NotRunning;
    public Exception? Throw { get; set; }
    public Dictionary<string, FrameUpdate> Frames { get; } = [];
    public int Scans { get; private set; }
    public int Resets { get; private set; }

    public TeamsScan Scan(MicLabelMatcher matcher)
    {
        Scans++;
        if (Throw is not null) throw Throw;
        return Next;
    }

    public IReadOnlyList<FrameUpdate> ReadFrames(IReadOnlyCollection<string> windowIds) =>
        windowIds.Where(Frames.ContainsKey).Select(id => Frames[id]).ToList();

    public void Reset() => Resets++;
}

public class TeamsMonitorTests
{
    private readonly FakeSource _source = new();
    private readonly List<Evaluation> _evaluations = [];
    private readonly List<IReadOnlyList<FrameUpdate>> _frames = [];
    private DateTimeOffset _now = new(2026, 1, 1, 9, 0, 0, TimeSpan.Zero);
    private readonly TeamsMonitor _monitor;

    public TeamsMonitorTests()
    {
        _monitor = new TeamsMonitor(_source, clock: () => _now, useTimers: false);
        _monitor.Evaluated += (e, _) => _evaluations.Add(e);
        _monitor.FramesUpdated += f => _frames.Add(f);
        _monitor.Start();
    }

    private static TeamsScan Call(string mic, string id = "call") =>
        new(true, [Fixtures.Scan(Fixtures.CallWindow(mic), id)]);

    private void Tick(TeamsScan scan, int times = 1)
    {
        _source.Next = scan;
        for (var i = 0; i < times; i++)
        {
            _monitor.Tick();
            _now = _now.AddMilliseconds(500);
        }
    }

    [Fact]
    public void MutedCallIsReportedAfterTwoTicksWithTheCallWindowToGlow()
    {
        Tick(Call("Unmute mic"), 2);
        Assert.Equal(StatusKind.Muted, _evaluations[^1].Status.Kind);
        Assert.Equal(["call"], _evaluations[^1].GlowWindows.Select(w => w.Id));
    }

    [Fact]
    public void UnmutingClearsTheGlowWindows()
    {
        Tick(Call("Unmute mic"), 2);
        Tick(Call("Mute mic"), 2);
        Assert.Equal(StatusKind.Unmuted, _evaluations[^1].Status.Kind);
        Assert.Empty(_evaluations[^1].GlowWindows);
    }

    [Fact]
    public void ASourceFailureIsNeverTreatedAsUnmutedAndNeverCrashes()
    {
        Tick(Call("Unmute mic"), 2);
        _source.Throw = new InvalidOperationException("UIA hiccup");
        Tick(Call("Unmute mic"), 2);
        Assert.Equal(StatusKind.Muted, _evaluations[^1].Status.Kind);
        _now = _now.AddSeconds(5);
        Tick(Call("Unmute mic"));
        Assert.Equal(StatusKind.Unknown, _evaluations[^1].Status.Kind);
    }

    [Fact]
    public void FramesArePolledOnlyForGlowingWindows()
    {
        _source.Frames["call"] = new FrameUpdate("call", new RectI(1, 2, 800, 600), false);
        _monitor.PollFrames();
        Assert.Empty(_frames);

        Tick(Call("Unmute mic"), 2);
        _monitor.PollFrames();
        Assert.Single(_frames);
        Assert.Equal(new RectI(1, 2, 800, 600), _frames[0][0].Frame);
    }

    [Fact]
    public void FrameFailuresAreSwallowed()
    {
        Tick(Call("Unmute mic"), 2);
        var throwing = new ThrowingFrameSource();
        var monitor = new TeamsMonitor(throwing, clock: () => _now, useTimers: false);
        throwing.Next = Call("Unmute mic");
        monitor.Start();
        monitor.Tick();
        monitor.Tick();
        monitor.PollFrames();
    }

    [Fact]
    public void StopForgetsStateSoARestartStartsClean()
    {
        Tick(Call("Unmute mic"), 2);
        _monitor.Stop();
        _monitor.Start();
        Tick(Call("Unmute mic"));
        Assert.Equal(1, _source.Resets);
        Assert.NotEqual(StatusKind.Muted, _evaluations[^1].Status.Kind);
    }

    [Fact]
    public void ATickThatArrivesAfterStopNeitherScansNorPublishes()
    {
        Tick(Call("Unmute mic"), 2);
        var scans = _source.Scans;
        var published = _evaluations.Count;
        _monitor.Stop();

        Tick(Call("Unmute mic"), 2);

        Assert.Equal(scans, _source.Scans);
        Assert.Equal(published, _evaluations.Count);
    }

    [Fact]
    public void ASourceThatStopsAnsweringIsReportedAsTeamsNotRespondingNotAsAnyDefiniteState()
    {
        _source.Throw = new TeamsNotRespondingException("blocked");
        Tick(new TeamsScan(true), 2);
        Assert.Equal(MuteStatus.Unknown(UnknownReason.TeamsNotResponding), _evaluations[^1].Status);
        Assert.NotNull(StatusPresentation.Explain(UnknownReason.TeamsNotResponding));
    }

    [Fact]
    public void ScanOnceDoesNotDebounce()
    {
        _source.Next = Call("Unmute mic");
        Assert.Single(_monitor.ScanOnce().Windows);
        Assert.Empty(_evaluations);
    }

    private sealed class ThrowingFrameSource : ITeamsSource
    {
        public TeamsScan Next { get; set; } = TeamsScan.NotRunning;
        public TeamsScan Scan(MicLabelMatcher matcher) => Next;
        public IReadOnlyList<FrameUpdate> ReadFrames(IReadOnlyCollection<string> windowIds) => throw new InvalidOperationException();
        public void Reset() { }
    }
}

public class MuteGlowEngineTests
{
    private readonly FakeSource _source = new();
    private readonly FakeSurfaceFactory _factory = new();
    private readonly SettingsStore _settings = new((string?)null);
    private readonly TeamsMonitor _monitor;
    private readonly MuteGlowEngine _engine;
    private DateTimeOffset _now = new(2026, 1, 1, 9, 0, 0, TimeSpan.Zero);

    public MuteGlowEngineTests()
    {
        _monitor = new TeamsMonitor(_source, clock: () => _now, useTimers: false);
        _engine = new MuteGlowEngine(_settings, _monitor, new OverlayController(_factory, new FakeDisplays()), new InlineDispatcher());
    }

    private void Tick(string mic, int times = 2)
    {
        _source.Next = new TeamsScan(true, [Fixtures.Scan(Fixtures.CallWindow(mic), "call")]);
        for (var i = 0; i < times; i++)
        {
            _monitor.Tick();
            _now = _now.AddMilliseconds(500);
        }
    }

    private static readonly RectI DemoFrame = new(300, 200, 700, 500);

    [Fact]
    public void MutedCallShowsAGlowAndUnmutingRemovesIt()
    {
        _engine.Start();
        Tick("Unmute mic");
        Assert.Equal(MuteStatus.Muted, _engine.Status);
        Assert.Equal(["call"], _engine.Overlay.ActiveIds);

        Tick("Mute mic");
        Assert.Equal(MuteStatus.Unmuted, _engine.Status);
        Assert.Empty(_engine.Overlay.ActiveIds);
        _engine.Stop();
    }

    [Fact]
    public void MinimizedMutedCallIsMutedWithNoGlowAndSaysSo()
    {
        _engine.Start();
        _source.Next = new TeamsScan(true, [Fixtures.Scan(Fixtures.CallWindow("Unmute mic"), "call", minimized: true)]);
        _monitor.Tick();
        _monitor.Tick();
        Assert.Equal(StatusKind.Muted, _engine.Status.Kind);
        Assert.Empty(_engine.Overlay.ActiveIds);
        Assert.True(_engine.MinimizedWhileMuted);
        Assert.Contains("minimized", _engine.Presentation.Detail);
        _engine.Stop();
    }

    [Fact]
    public void GlowFollowsFrameUpdatesAndDisappearsWhenTheWindowMinimizes()
    {
        _engine.Start();
        Tick("Unmute mic");
        _source.Frames["call"] = new FrameUpdate("call", new RectI(400, 300, 900, 700), false);
        _monitor.PollFrames();
        Assert.Equal(new RectI(360, 260, 980, 780), _engine.Overlay.LayoutFor("call")!.Value.Bounds);

        _source.Frames["call"] = new FrameUpdate("call", null, true);
        _monitor.PollFrames();
        Assert.Empty(_engine.Overlay.ActiveIds);
        _engine.Stop();
    }

    [Fact]
    public void DisablingStopsMonitoringAndClearsTheGlow()
    {
        _engine.Start();
        Tick("Unmute mic");
        _engine.IsEnabled = false;
        Assert.Equal(MuteStatus.Disabled, _engine.Status);
        Assert.Empty(_engine.Overlay.ActiveIds);
        _monitor.Tick();
        _monitor.Tick();
        Assert.Equal(MuteStatus.Disabled, _engine.Status);
        Assert.Empty(_engine.Overlay.ActiveIds);
    }

    [Fact]
    public void ReEnablingResumesDetection()
    {
        _engine.Start();
        _engine.IsEnabled = false;
        _engine.IsEnabled = true;
        Assert.NotEqual(StatusKind.Disabled, _engine.Status.Kind);
        Tick("Unmute mic");
        Assert.Equal(MuteStatus.Muted, _engine.Status);
        _engine.Stop();
    }

    [Fact]
    public void DemoMutedShowsALabelledGlowAndIsNeverRealMuted()
    {
        _engine.Start();
        _engine.StartDemo(new DemoState(true, DemoFrame));
        Assert.Equal(StatusKind.Demo, _engine.Status.Kind);
        Assert.NotEqual(MuteStatus.Muted, _engine.Status);
        Assert.Equal(["demo"], _engine.Overlay.ActiveIds);
        Assert.Equal(MuteGlowEngine.DemoBadge, _engine.Overlay.LayoutFor("demo")!.Value.Badge);
        Assert.Contains("simulated", _engine.Presentation.Headline, StringComparison.OrdinalIgnoreCase);
        _engine.StopDemo();
        _engine.Stop();
    }

    [Fact]
    public void DemoUnmutedOrHiddenHasNoGlow()
    {
        _engine.Start();
        _engine.StartDemo(new DemoState(true, DemoFrame));
        _engine.UpdateDemo(new DemoState(false, DemoFrame));
        Assert.Empty(_engine.Overlay.ActiveIds);
        _engine.UpdateDemo(new DemoState(true, DemoFrame, IsVisible: false));
        Assert.Empty(_engine.Overlay.ActiveIds);
        _engine.UpdateDemo(new DemoState(true, DemoFrame));
        Assert.Single(_engine.Overlay.ActiveIds);
        _engine.StopDemo();
        _engine.Stop();
    }

    [Fact]
    public void DemoFollowsTheDemoWindow()
    {
        _engine.StartDemo(new DemoState(true, DemoFrame));
        _engine.UpdateDemo(new DemoState(true, new RectI(500, 400, 700, 500)));
        Assert.Equal(new RectI(460, 360, 780, 580), _engine.Overlay.LayoutFor("demo")!.Value.Bounds);
        _engine.StopDemo();
    }

    [Fact]
    public void DemoSuppressesRealDetectionAndStoppingItReturnsToRealStatus()
    {
        _engine.Start();
        _engine.StartDemo(new DemoState(false, DemoFrame));
        Tick("Unmute mic");
        Assert.Equal(StatusKind.Demo, _engine.Status.Kind);
        Assert.Empty(_engine.Overlay.ActiveIds);

        _engine.StopDemo();
        Assert.NotEqual(StatusKind.Demo, _engine.Status.Kind);
        Tick("Unmute mic");
        Assert.Equal(MuteStatus.Muted, _engine.Status);
        _engine.Stop();
    }

    [Fact]
    public void StoppingDemoWithGlowDisabledShowsDisabledAndNoGlow()
    {
        _engine.Start();
        _engine.IsEnabled = false;
        _engine.StartDemo(new DemoState(true, DemoFrame));
        Assert.Single(_engine.Overlay.ActiveIds);
        _engine.StopDemo();
        Assert.Equal(MuteStatus.Disabled, _engine.Status);
        Assert.Empty(_engine.Overlay.ActiveIds);
    }

    [Fact]
    public void ChangedFiresOnStatusChangesOnly()
    {
        var changes = 0;
        _engine.Changed += () => changes++;
        _engine.Start();
        Tick("Mute mic");
        var afterUnmuted = changes;
        Tick("Mute mic");
        Assert.Equal(afterUnmuted, changes);
        _engine.Stop();
    }

    [Fact]
    public void QuitStopsEverything()
    {
        _engine.Start();
        Tick("Unmute mic");
        _engine.Stop();
        Assert.Empty(_engine.Overlay.ActiveIds);
        Assert.Empty(_factory.Live);
    }
}

internal sealed class QueueDispatcher : IUiDispatcher
{
    public Queue<Action> Pending { get; } = new();
    public void Post(Action action) => Pending.Enqueue(action);
    public void Drain()
    {
        while (Pending.Count > 0) Pending.Dequeue()();
    }
}

internal sealed class ThrowingSurfaceFactory : IGlowSurfaceFactory
{
    public IGlowSurface Create(GlowLayout layout) => throw new InvalidOperationException("no window station");
}

public class MuteGlowEngineRobustnessTests
{
    private readonly FakeSource _source = new();
    private readonly SettingsStore _settings = new((string?)null);
    private DateTimeOffset _now = new(2026, 1, 1, 9, 0, 0, TimeSpan.Zero);

    private (MuteGlowEngine Engine, TeamsMonitor Monitor) Build(IGlowSurfaceFactory factory, IUiDispatcher ui)
    {
        var monitor = new TeamsMonitor(_source, clock: () => _now, useTimers: false);
        var engine = new MuteGlowEngine(_settings, monitor, new OverlayController(factory, new FakeDisplays()), ui);
        return (engine, monitor);
    }

    private void TickTwice(TeamsMonitor monitor, string mic)
    {
        _source.Next = new TeamsScan(true, [Fixtures.Scan(Fixtures.CallWindow(mic), "call")]);
        for (var i = 0; i < 2; i++)
        {
            monitor.Tick();
            _now = _now.AddMilliseconds(500);
        }
    }

    [Fact]
    public void ResultsQueuedBeforeADisableAndReEnableAreNeverAppliedToTheNewSession()
    {
        var factory = new FakeSurfaceFactory();
        var ui = new QueueDispatcher();
        var (engine, monitor) = Build(factory, ui);
        engine.Start();
        TickTwice(monitor, "Unmute mic");
        Assert.NotEmpty(ui.Pending);

        engine.IsEnabled = false;
        engine.IsEnabled = true;
        ui.Drain();

        Assert.NotEqual(StatusKind.Muted, engine.Status.Kind);
        Assert.Empty(engine.Overlay.ActiveIds);
        Assert.Empty(factory.Live);
        engine.Stop();
    }

    [Fact]
    public void NothingIsDeliveredFromAScanThatWasInFlightWhenStopReturned()
    {
        var ui = new QueueDispatcher();
        var source = new CallbackSource();
        var monitor = new TeamsMonitor(source, clock: () => _now, useTimers: false);
        var engine = new MuteGlowEngine(_settings, monitor, new OverlayController(new FakeSurfaceFactory(), new FakeDisplays()), ui);
        engine.Start();
        source.OnScan = () => engine.Stop();
        source.Next = new TeamsScan(true, [Fixtures.Scan(Fixtures.CallWindow("Unmute mic"), "call")]);

        monitor.Tick();

        Assert.Empty(ui.Pending);
    }

    private sealed class CallbackSource : ITeamsSource
    {
        public Action? OnScan { get; set; }
        public TeamsScan Next { get; set; } = TeamsScan.NotRunning;

        public TeamsScan Scan(MicLabelMatcher matcher)
        {
            OnScan?.Invoke();
            return Next;
        }

        public IReadOnlyList<FrameUpdate> ReadFrames(IReadOnlyCollection<string> windowIds) => [];
        public void Reset() { }
    }

    [Fact]
    public void AGlowThatCannotBeDrawnIsReportedAsUnknownNeverAsAHealthyMuted()
    {
        var (engine, monitor) = Build(new ThrowingSurfaceFactory(), new InlineDispatcher());
        engine.Start();
        TickTwice(monitor, "Unmute mic");
        Assert.Equal(MuteStatus.Unknown(UnknownReason.GlowUnavailable), engine.Status);
        Assert.Empty(engine.Overlay.ActiveIds);
        engine.Stop();
    }

    [Fact]
    public void ADemoWhoseGlowCannotBeDrawnDoesNotClaimToBeShowingOne()
    {
        var (engine, _) = Build(new ThrowingSurfaceFactory(), new InlineDispatcher());
        engine.Start();
        engine.StartDemo(new DemoState(true, new RectI(300, 200, 700, 500)));
        Assert.Equal(MuteStatus.Unknown(UnknownReason.GlowUnavailable), engine.Status);
        engine.StopDemo();
        engine.Stop();
    }

    [Fact]
    public void ReportFaultTakesTheGlowDownAndSaysUnknown()
    {
        var factory = new FakeSurfaceFactory();
        var (engine, monitor) = Build(factory, new InlineDispatcher());
        engine.Start();
        TickTwice(monitor, "Unmute mic");
        Assert.Single(factory.Live);

        engine.ReportFault();

        Assert.Empty(factory.Live);
        Assert.Equal(MuteStatus.Unknown(UnknownReason.GlowUnavailable), engine.Status);
        engine.Stop();
    }

    [Fact]
    public void ReportFaultDoesNotDisturbDemoMode()
    {
        var (engine, _) = Build(new FakeSurfaceFactory(), new InlineDispatcher());
        engine.Start();
        engine.StartDemo(new DemoState(true, new RectI(300, 200, 700, 500)));
        engine.ReportFault();
        Assert.Equal(StatusKind.Demo, engine.Status.Kind);
        Assert.Equal(["demo"], engine.Overlay.ActiveIds);
        engine.StopDemo();
        engine.Stop();
    }

    [Fact]
    public void ChangedFiresWhenOnlyTheMinimizedStateFlips()
    {
        var (engine, monitor) = Build(new FakeSurfaceFactory(), new InlineDispatcher());
        var changes = 0;
        engine.Changed += () => changes++;
        engine.Start();
        TickTwice(monitor, "Unmute mic");
        _source.Frames["call"] = new FrameUpdate("call", new RectI(100, 100, 800, 600), false);
        monitor.PollFrames();
        var before = changes;

        _source.Frames["call"] = new FrameUpdate("call", null, true);
        monitor.PollFrames();

        Assert.True(engine.MinimizedWhileMuted);
        Assert.Equal(before + 1, changes);

        // The next full scan frames the restored window again.
        TickTwice(monitor, "Unmute mic");
        Assert.False(engine.MinimizedWhileMuted);
        Assert.Equal(before + 2, changes);
        engine.Stop();
    }

    [Fact]
    public void MutedWithAVisibleWindowThatCannotBeFramedIsUnknownNotMuted()
    {
        var factory = new FakeSurfaceFactory();
        var (engine, monitor) = Build(factory, new InlineDispatcher());
        engine.Start();
        _source.Next = new TeamsScan(true, [Fixtures.Scan(Fixtures.CallWindow("Unmute mic"), "call", new RectI(0, 0, 100_000, 100_000))]);
        for (var i = 0; i < 2; i++)
        {
            monitor.Tick();
            _now = _now.AddMilliseconds(500);
        }

        Assert.Equal(MuteStatus.Unknown(UnknownReason.GlowUnavailable), engine.Status);
        Assert.Empty(engine.Overlay.ActiveIds);
        engine.Stop();
    }

    [Fact]
    public void AnImplausiblySizedSecondWindowIsSkippedWithoutDroppingTheGlowOnTheRealOne()
    {
        var factory = new FakeSurfaceFactory();
        var (engine, monitor) = Build(factory, new InlineDispatcher());
        engine.Start();
        _source.Next = new TeamsScan(true,
        [
            Fixtures.Scan(Fixtures.CallWindow("Unmute mic"), "main", new RectI(100, 100, 900, 700)),
            Fixtures.Scan(Fixtures.CallWindow("Unmute mic"), "bogus", new RectI(0, 0, 100_000, 100_000))
        ]);
        for (var i = 0; i < 2; i++)
        {
            monitor.Tick();
            _now = _now.AddMilliseconds(500);
        }

        Assert.Equal(MuteStatus.Muted, engine.Status);
        Assert.Equal(["main"], engine.Overlay.ActiveIds.ToArray());
        engine.Stop();
    }

    [Fact]
    public void ADemoWhoseGlowCannotBeDrawnStaysLabelledAsADemo()
    {
        var (engine, _) = Build(new ThrowingSurfaceFactory(), new InlineDispatcher());
        engine.Start();
        engine.StartDemo(new DemoState(true, new RectI(300, 200, 700, 500)));

        Assert.Equal(UnknownReason.GlowUnavailable, engine.Status.Reason);
        Assert.StartsWith("DEMO", engine.Presentation.Headline, StringComparison.Ordinal);
        Assert.Equal(StatusIcon.Unknown, engine.Presentation.Icon);
        engine.Stop();
    }

    [Fact]
    public void EnteringAFailedDemoWhileAlreadyUnableToDrawAGlowStillNotifiesTheTray()
    {
        var (engine, _) = Build(new ThrowingSurfaceFactory(), new InlineDispatcher());
        var changes = 0;
        engine.Changed += () => changes++;
        engine.Start();
        engine.ReportFault();
        Assert.Equal(UnknownReason.GlowUnavailable, engine.Status.Reason);

        var before = changes;
        engine.StartDemo(new DemoState(true, new RectI(300, 200, 700, 500)));

        Assert.Equal(UnknownReason.GlowUnavailable, engine.Status.Reason);
        Assert.StartsWith("DEMO", engine.Presentation.Headline, StringComparison.Ordinal);
        Assert.True(changes > before, "the tray must be told the wording changed even though the status did not");
        engine.Stop();
    }

    [Fact]
    public void LeavingAFailedDemoSaysCheckingNotAStaleGlowErrorAndNotifiesTheTray()
    {
        var (engine, _) = Build(new ThrowingSurfaceFactory(), new InlineDispatcher());
        var changes = 0;
        engine.Changed += () => changes++;
        engine.Start();
        engine.StartDemo(new DemoState(true, new RectI(300, 200, 700, 500)));
        Assert.Equal(UnknownReason.GlowUnavailable, engine.Status.Reason);

        var before = changes;
        engine.StopDemo();

        Assert.Equal(MuteStatus.Unknown(UnknownReason.Starting), engine.Status);
        Assert.Equal("Checking Teams…", engine.Presentation.Detail);
        Assert.DoesNotContain("DEMO", engine.Presentation.Headline, StringComparison.Ordinal);
        Assert.True(changes > before);
        engine.Stop();
    }

    [Fact]
    public void BeforeTheFirstScanTheStatusIsCheckingNotTeamsIsntRunning()
    {
        var (engine, _) = Build(new FakeSurfaceFactory(), new InlineDispatcher());
        engine.Start();
        Assert.Equal(MuteStatus.Unknown(UnknownReason.Starting), engine.Status);
        engine.Stop();
    }

    [Fact]
    public void AMovedWindowIsFramedWhereItIsNowNotWhereItWasWhenMutedWasConfirmed()
    {
        var factory = new FakeSurfaceFactory();
        var (engine, monitor) = Build(factory, new InlineDispatcher());
        engine.Start();
        TickTwice(monitor, "Unmute mic");

        // The call window moves while the tree is momentarily unreadable: the held Muted glow must follow it.
        _source.Next = new TeamsScan(true, [Fixtures.Scan(Fixtures.ChatWindow(), "call", new RectI(500, 400, 900, 700))]);
        monitor.Tick();
        Assert.Equal(StatusKind.Muted, engine.Status.Kind);
        Assert.Equal(new RectI(460, 360, 980, 780), engine.Overlay.LayoutFor("call")!.Value.Bounds);
        engine.Stop();
    }
}

public class SettingsAndPresentationTests
{
    [Fact]
    public void DefaultsAreSafe()
    {
        var s = new AppSettings();
        Assert.True(s.GlowEnabled);
        Assert.True(s.HideGlowFromScreenSharing);
        Assert.Empty(s.ExtraMutedLabels);
    }

    [Fact]
    public void SettingsRoundTripThroughJson()
    {
        var path = Path.Combine(Path.GetTempPath(), "muteglow-tests-" + Guid.NewGuid().ToString("N"), "settings.json");
        try
        {
            var store = new SettingsStore(path);
            store.Current.GlowEnabled = false;
            store.Current.ExtraMutedLabels.Add("Réactiver le micro");
            store.Save();

            var loaded = new SettingsStore(path).Current;
            Assert.False(loaded.GlowEnabled);
            Assert.Equal(["Réactiver le micro"], loaded.ExtraMutedLabels);
            Assert.Equal(MicReading.Muted, loaded.CreateMatcher().Reading("Réactiver le micro"));
        }
        finally
        {
            var dir = Path.GetDirectoryName(path)!;
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void ACorruptFileYieldsDefaultsInsteadOfThrowing()
    {
        var path = Path.Combine(Path.GetTempPath(), "muteglow-tests-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(path, "{ not json ");
            Assert.True(new SettingsStore(path).Current.GlowEnabled);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void MissingFileYieldsDefaults() =>
        Assert.True(new SettingsStore(Path.Combine(Path.GetTempPath(), "does-not-exist-" + Guid.NewGuid() + ".json")).Current.GlowEnabled);

    [Theory]
    [InlineData("""{ "extraMutedLabels": [null, "Réactiver le micro", ""], "extraUnmutedLabels": null }""")]
    [InlineData("""{ "glowEnabled": "yes please" }""")]
    [InlineData("""[1, 2, 3]""")]
    [InlineData("null")]
    public void HandEditedOrHostileSettingsNeverStopStartup(string json)
    {
        var path = Path.Combine(Path.GetTempPath(), "muteglow-tests-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(path, json);
            var settings = new SettingsStore(path).Current;
            var matcher = settings.CreateMatcher();
            Assert.Equal(MicReading.Muted, matcher.Reading("Unmute mic"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void AnOversizedSettingsFileIsIgnored()
    {
        var path = Path.Combine(Path.GetTempPath(), "muteglow-tests-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(path, """{ "glowEnabled": false, "pad": """ + "\"" + new string('x', (int)SettingsStore.MaxFileBytes) + "\" }");
            Assert.True(new SettingsStore(path).Current.GlowEnabled);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData(StatusKind.Disabled, StatusIcon.Off, "Glow is turned off")]
    [InlineData(StatusKind.TeamsNotRunning, StatusIcon.Off, "Teams isn't running")]
    [InlineData(StatusKind.NoCall, StatusIcon.Live, "No Teams call detected")]
    [InlineData(StatusKind.Unmuted, StatusIcon.Live, "Mic is live in Teams")]
    [InlineData(StatusKind.Muted, StatusIcon.Muted, "You're on mute in Teams")]
    public void PresentationWording(StatusKind kind, StatusIcon icon, string headline)
    {
        var p = StatusPresentation.For(new MuteStatus(kind));
        Assert.Equal(icon, p.Icon);
        Assert.Equal(headline, p.Headline);
    }

    [Theory]
    [InlineData(UnknownReason.TeamsTreeUnavailable)]
    [InlineData(UnknownReason.MicControlNotFound)]
    [InlineData(UnknownReason.ActiveCallUnconfirmed)]
    [InlineData(UnknownReason.ConflictingSignals)]
    [InlineData(UnknownReason.ScanIncomplete)]
    [InlineData(UnknownReason.GlowUnavailable)]
    public void UnknownAlwaysExplainsItselfAndIsNeverShownAsMuted(UnknownReason reason)
    {
        var p = StatusPresentation.For(MuteStatus.Unknown(reason));
        Assert.Equal(StatusIcon.Unknown, p.Icon);
        Assert.Equal("Mic state unknown", p.Headline);
        Assert.False(string.IsNullOrWhiteSpace(p.Detail));
    }

    [Theory]
    [InlineData(true, "DEMO: simulated mute")]
    [InlineData(false, "DEMO: simulated unmuted")]
    public void DemoIsAlwaysLabelledSimulated(bool muted, string headline)
    {
        var p = StatusPresentation.For(MuteStatus.Demo(muted));
        Assert.Equal(StatusIcon.Demo, p.Icon);
        Assert.Equal(headline, p.Headline);
        Assert.Equal(StatusPresentation.DemoDetail, p.Detail);
    }

    [Fact]
    public void DiagnosticsReportContainsNoArbitraryLabels()
    {
        var tree = Fixtures.CallWindow("Mute mic", true,
            Fixtures.Button("Message from Alex Example: the secret launch is Tuesday"),
            Fixtures.Button("Project Falcon planning channel"));
        var scan = new TeamsScan(true, [Fixtures.Scan(tree)]);
        var report = DiagnosticsReport.Build("1.0.0", "Windows 11 test", "en-GB", MuteStatus.Unmuted, scan);

        Assert.Contains("MuteGlow 1.0.0", report);
        Assert.Contains("mic state: unmuted", report);
        Assert.Contains(MicLabelMatcher.MicAutomationId, report);
        Assert.DoesNotContain("Alex", report);
        Assert.DoesNotContain("Falcon", report);
        Assert.DoesNotContain("secret", report);
    }

    [Fact]
    public void DiagnosticsReportWithoutAScanSaysSo()
    {
        var report = DiagnosticsReport.Build("1.0.0", "x", "en", MuteStatus.TeamsNotRunning, null);
        Assert.Contains("No scan available", report);
    }
}
