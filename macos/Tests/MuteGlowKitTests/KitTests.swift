import AppKit
import XCTest
@testable import MuteGlowKit
import MuteGlowCore

@MainActor
final class OverlayControllerTests: XCTestCase {
    private var overlay: OverlayController!

    override func setUp() async throws {
        _ = NSApplication.shared
        overlay = OverlayController(animationsEnabled: false)
    }

    override func tearDown() async throws {
        overlay.removeAll()
        overlay = nil
    }

    private let frame = CGRect(x: 300, y: 300, width: 800, height: 600)

    func testCreatesClickThroughNonActivatingWindowAroundTarget() throws {
        overlay.apply([GlowTarget(id: "a", frame: frame)])
        let window = try XCTUnwrap(overlay.window(for: "a"))
        XCTAssertTrue(window.ignoresMouseEvents, "overlay must be click-through")
        XCTAssertFalse(window.canBecomeKey)
        XCTAssertFalse(window.canBecomeMain)
        XCTAssertFalse(window.isOpaque)
        XCTAssertFalse(window.hasShadow)
        XCTAssertEqual(window.level, .floating)
        XCTAssertTrue(window.collectionBehavior.contains(.canJoinAllSpaces))
        XCTAssertTrue(window.collectionBehavior.contains(.fullScreenAuxiliary))
        XCTAssertEqual(window.frame, frame.insetBy(dx: -GlowStyle.margin, dy: -GlowStyle.margin))
        XCTAssertTrue(window.isVisible)
    }

    func testFollowsMoveAndResize() throws {
        overlay.apply([GlowTarget(id: "a", frame: frame)])
        let moved = CGRect(x: 500, y: 100, width: 640, height: 480)
        overlay.apply([GlowTarget(id: "a", frame: moved)])
        XCTAssertEqual(overlay.overlayFrame(for: "a"), moved.insetBy(dx: -GlowStyle.margin, dy: -GlowStyle.margin))

        let resized = CGRect(x: 520, y: 120, width: 900, height: 700)
        overlay.updateFrames(["a": resized])
        XCTAssertEqual(overlay.overlayFrame(for: "a"), resized.insetBy(dx: -GlowStyle.margin, dy: -GlowStyle.margin))
        XCTAssertEqual(overlay.activeIDs, ["a"])
    }

    func testRemovesGlowsThatAreNoLongerTargets() {
        overlay.apply([GlowTarget(id: "a", frame: frame), GlowTarget(id: "b", frame: frame.offsetBy(dx: 900, dy: 0))])
        XCTAssertEqual(overlay.activeIDs, ["a", "b"])
        overlay.apply([GlowTarget(id: "b", frame: frame.offsetBy(dx: 900, dy: 0))])
        XCTAssertEqual(overlay.activeIDs, ["b"])
        overlay.apply([])
        XCTAssertTrue(overlay.activeIDs.isEmpty)
    }

    func testMinimizedOrUnusableFrameUpdateRemovesTheGlow() {
        overlay.apply([GlowTarget(id: "a", frame: frame)])
        overlay.updateFrames(["a": nil])
        XCTAssertTrue(overlay.activeIDs.isEmpty)

        overlay.apply([GlowTarget(id: "a", frame: frame)])
        overlay.updateFrames(["a": CGRect(x: 0, y: 0, width: 5, height: 5)])
        XCTAssertTrue(overlay.activeIDs.isEmpty)
    }

    func testFrameUpdatesForUnknownIDsDoNotCreateWindows() {
        overlay.updateFrames(["ghost": frame])
        XCTAssertTrue(overlay.activeIDs.isEmpty)
    }

    func testGlowIsReusableAfterRemoval() {
        overlay.apply([GlowTarget(id: "a", frame: frame)])
        overlay.removeAll()
        overlay.apply([GlowTarget(id: "a", frame: frame)])
        XCTAssertEqual(overlay.activeIDs, ["a"])
        XCTAssertEqual(overlay.retiringCount, 0)
    }

    func testFadingOutWindowIsReleasedAfterAnimation() async throws {
        let animated = OverlayController(animationsEnabled: true)
        animated.apply([GlowTarget(id: "a", frame: frame)])
        animated.removeAll()
        XCTAssertTrue(animated.activeIDs.isEmpty)
        for _ in 0..<40 where animated.retiringCount > 0 { try await Task.sleep(nanoseconds: 50_000_000) }
        XCTAssertEqual(animated.retiringCount, 0)
    }

    func testDemoBadgeIsShownOnTheOverlay() throws {
        overlay.apply([GlowTarget(id: "d", frame: frame, badge: MuteGlowEngine.demoBadge)])
        let view = try XCTUnwrap(overlay.window(for: "d")?.contentView as? GlowView)
        XCTAssertEqual(view.badge, MuteGlowEngine.demoBadge)
    }
}

@MainActor
final class EngineTests: XCTestCase {
    private func makeEngine(trusted: Bool, enabled: Bool = true) -> (MuteGlowEngine, OverlayController) {
        _ = NSApplication.shared
        let suite = UserDefaults(suiteName: "muteglow.tests.\(UUID().uuidString)")!
        let prefs = Preferences(defaults: suite)
        prefs.glowEnabled = enabled
        let overlay = OverlayController(animationsEnabled: false)
        let engine = MuteGlowEngine(preferences: prefs, overlay: overlay, trustProvider: { trusted })
        return (engine, overlay)
    }

    func testWithoutAccessibilityStatusIsNeedsAccessibilityNotUnmuted() {
        let (engine, overlay) = makeEngine(trusted: false)
        engine.start()
        defer { engine.stop() }
        XCTAssertEqual(engine.status, .needsAccessibility)
        XCTAssertTrue(overlay.activeIDs.isEmpty)
    }

    func testDisabledShowsNothing() {
        let (engine, overlay) = makeEngine(trusted: true, enabled: false)
        engine.start()
        defer { engine.stop() }
        XCTAssertEqual(engine.status, .disabled)
        XCTAssertTrue(overlay.activeIDs.isEmpty)
    }

    func testDemoMutedGlowsAndIsLabelledDemoThenClearsOnStop() throws {
        let (engine, overlay) = makeEngine(trusted: false)
        engine.start()
        defer { engine.stop() }
        let frame = CGRect(x: 200, y: 200, width: 640, height: 420)

        engine.startDemo(DemoState(muted: true, windowFrame: frame))
        XCTAssertEqual(engine.status, .demo(muted: true))
        XCTAssertEqual(overlay.activeIDs, ["demo"])

        engine.updateDemo(DemoState(muted: true, windowFrame: frame.offsetBy(dx: 50, dy: 20)))
        XCTAssertEqual(overlay.overlayFrame(for: "demo"),
                       frame.offsetBy(dx: 50, dy: 20).insetBy(dx: -GlowStyle.margin, dy: -GlowStyle.margin))

        engine.updateDemo(DemoState(muted: false, windowFrame: frame))
        XCTAssertEqual(engine.status, .demo(muted: false))
        XCTAssertTrue(overlay.activeIDs.isEmpty)

        engine.updateDemo(DemoState(muted: true, windowFrame: frame, isVisible: false))
        XCTAssertTrue(overlay.activeIDs.isEmpty, "a minimized demo window must not leave a floating glow")

        engine.updateDemo(DemoState(muted: true, windowFrame: frame))
        engine.stopDemo()
        XCTAssertTrue(overlay.activeIDs.isEmpty)
        XCTAssertEqual(engine.status, .needsAccessibility, "leaving demo returns to the real status")
    }

    func testLeavingDemoWithAccessibilityDoesNotLeaveADemoStatusBehind() {
        let (engine, overlay) = makeEngine(trusted: true)
        engine.start()
        defer { engine.stop() }
        engine.startDemo(DemoState(muted: true, windowFrame: CGRect(x: 0, y: 0, width: 500, height: 400)))
        XCTAssertEqual(engine.status.kind, .demo)
        engine.stopDemo()
        XCTAssertNotEqual(engine.status.kind, .demo, "the menu must not keep saying DEMO after demo mode ends")
        XCTAssertNotEqual(engine.status, .teamsNotRunning, "nothing has looked at Teams yet, so it must not say it isn't running")
        XCTAssertTrue(overlay.activeIDs.isEmpty)
    }

    func testDemoStatusNeverMasqueradesAsRealMuted() {
        let (engine, _) = makeEngine(trusted: false)
        engine.start()
        defer { engine.stop() }
        engine.startDemo(DemoState(muted: true, windowFrame: CGRect(x: 0, y: 0, width: 500, height: 400)))
        XCTAssertNotEqual(engine.status, .muted)
        XCTAssertEqual(engine.status.kind, .demo)
    }
}

final class AXMultipleReadTests: XCTestCase {
    private func axError(_ code: AXError) -> AXValue {
        var value = code
        return AXValueCreate(.axError, &value)!
    }

    func testAnAttributeThatSimplyDoesNotExistIsNotAFailedRead() {
        let read = AX.decodeMultiple(["AXButton", axError(.attributeUnsupported), axError(.noValue)])
        XCTAssertTrue(read.ok)
        XCTAssertEqual(read.values[0] as? String, "AXButton")
        XCTAssertNil(read.values[1])
        XCTAssertNil(read.values[2])
    }

    func testAnAttributeThatFailedToReadMakesTheWholeReadNotOK() {
        for code in [AXError.cannotComplete, .invalidUIElement, .notImplemented, .failure] {
            let read = AX.decodeMultiple(["AXButton", axError(code), "Unmute mic"])
            XCTAssertFalse(read.ok, "\(code) must not be treated as an absent attribute")
            XCTAssertNil(read.values[1])
        }
    }
}

final class LiveGlowFrameTests: XCTestCase {
    private let frame = CGRect(x: 100, y: 100, width: 800, height: 600)

    func testOnlyAWindowKnownToBeOnScreenKeepsItsGlow() {
        XCTAssertEqual(TeamsMonitor.liveGlowFrame(minimized: false, frame: frame), frame)
        XCTAssertNil(TeamsMonitor.liveGlowFrame(minimized: true, frame: frame))
        XCTAssertNil(TeamsMonitor.liveGlowFrame(minimized: nil, frame: frame), "an unreadable flag is not proof it was restored")
        XCTAssertNil(TeamsMonitor.liveGlowFrame(minimized: false, frame: nil))
    }

    func testAnUnreadableMinimizedFlagKeepsTheLastKnownValue() {
        XCTAssertTrue(TeamsMonitor.resolveMinimized(read: nil, previous: true))
        XCTAssertFalse(TeamsMonitor.resolveMinimized(read: nil, previous: false))
        XCTAssertFalse(TeamsMonitor.resolveMinimized(read: nil, previous: nil))
        XCTAssertFalse(TeamsMonitor.resolveMinimized(read: false, previous: true))
        XCTAssertTrue(TeamsMonitor.resolveMinimized(read: true, previous: false))
    }
}

final class PreferencesTests: XCTestCase {
    func testDefaultsAndExtraLabels() {
        let defaults = UserDefaults(suiteName: "muteglow.tests.\(UUID().uuidString)")!
        let prefs = Preferences(defaults: defaults)
        XCTAssertTrue(prefs.glowEnabled)
        XCTAssertFalse(prefs.onboardingDone)
        defaults.set(["Réactiver le micro"], forKey: "extraMutedLabels")
        XCTAssertEqual(prefs.matcher.reading(forLabel: "Réactiver le micro"), .muted)
        prefs.glowEnabled = false
        XCTAssertFalse(prefs.glowEnabled)
    }
}

@MainActor
final class EngineHardeningTests: XCTestCase {
    private func makeEngine() -> (MuteGlowEngine, TeamsMonitor, OverlayController) {
        _ = NSApplication.shared
        let prefs = Preferences(defaults: UserDefaults(suiteName: "muteglow.tests.\(UUID().uuidString)")!)
        let overlay = OverlayController(animationsEnabled: false)
        let monitor = TeamsMonitor(verifier: { _ in false })
        return (MuteGlowEngine(preferences: prefs, monitor: monitor, overlay: overlay, trustProvider: { true }),
                monitor, overlay)
    }

    private func mutedCall(frame: CGRect?) -> Evaluation {
        func button(_ label: String) -> AXNodeSnapshot {
            AXNodeSnapshot(role: "AXButton", title: label, descriptionText: label, isEnabled: true)
        }
        let tree = AXNodeSnapshot(role: "AXWindow", children: [button("Unmute mic"), button("Hang up")])
        let window = WindowScan(id: "call", title: nil, frame: frame, isMinimized: false,
                                inspection: TeamsInspector.inspect(tree, truncated: false))
        return StatusEvaluator.evaluate(TeamsScan(teamsRunning: true, windows: [window]))
    }

    private let scan = TeamsScan(teamsRunning: true)

    func testAMutedResultIsAppliedForTheCurrentSessionAndShowsAGlow() throws {
        let (engine, monitor, overlay) = makeEngine()
        engine.start()
        defer { engine.stop() }
        let evaluation = mutedCall(frame: CGRect(x: 100, y: 100, width: 800, height: 600))
        try XCTUnwrap(monitor.onEvaluation)(evaluation, scan, engine.session)
        XCTAssertEqual(engine.status, .muted)
        XCTAssertEqual(overlay.activeIDs, ["call"])
    }

    func testResultsFromAnEarlierSessionCannotResurrectAGlow() throws {
        let (engine, monitor, overlay) = makeEngine()
        engine.start()
        let staleSession = engine.session
        engine.stop()
        engine.start()
        defer { engine.stop() }
        XCTAssertNotEqual(engine.session, staleSession)

        let evaluation = mutedCall(frame: CGRect(x: 100, y: 100, width: 800, height: 600))
        try XCTUnwrap(monitor.onEvaluation)(evaluation, scan, staleSession)
        try XCTUnwrap(monitor.onFrames)([FrameUpdate(id: "call", frame: CGRect(x: 0, y: 0, width: 500, height: 400), isMinimized: false)], staleSession)
        XCTAssertNotEqual(engine.status, .muted)
        XCTAssertTrue(overlay.activeIDs.isEmpty)
    }

    func testResultsAfterStopAreIgnored() throws {
        let (engine, monitor, overlay) = makeEngine()
        engine.start()
        let session = engine.session
        engine.stop()
        let evaluation = mutedCall(frame: CGRect(x: 100, y: 100, width: 800, height: 600))
        try XCTUnwrap(monitor.onEvaluation)(evaluation, scan, session)
        XCTAssertTrue(overlay.activeIDs.isEmpty)
    }

    func testMutedWithOnlyAnUnusableFrameIsReportedAsUnknownNotMuted() throws {
        let (engine, monitor, overlay) = makeEngine()
        engine.start()
        defer { engine.stop() }
        let evaluation = mutedCall(frame: CGRect(x: 10, y: 10, width: 40, height: 30))
        XCTAssertEqual(evaluation.status, .muted, "the evaluator sees a window with a frame")
        try XCTUnwrap(monitor.onEvaluation)(evaluation, scan, engine.session)
        XCTAssertEqual(engine.status, .unknown(.glowUnavailable))
        XCTAssertTrue(overlay.activeIDs.isEmpty)
    }
}

final class ProcessIdentityTests: XCTestCase {
    private func spawnSleep() throws -> Process {
        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/bin/sleep")
        process.arguments = ["30"]
        try process.run()
        return process
    }

    func testAnAppleBinaryIsNotMistakenForMicrosoftTeams() throws {
        let process = try spawnSleep()
        defer { process.terminate() }
        XCTAssertTrue(ProcessIdentity.satisfies(pid: process.processIdentifier, requirement: "anchor apple"))
        XCTAssertFalse(ProcessIdentity.isMicrosoftSigned(pid: process.processIdentifier))
    }

    func testBadInputsAreRejectedNotTrusted() throws {
        XCTAssertFalse(ProcessIdentity.isMicrosoftSigned(pid: 0))
        XCTAssertFalse(ProcessIdentity.isMicrosoftSigned(pid: -1))
        XCTAssertFalse(ProcessIdentity.isMicrosoftSigned(pid: 999_999))
        let process = try spawnSleep()
        defer { process.terminate() }
        XCTAssertFalse(ProcessIdentity.satisfies(pid: process.processIdentifier, requirement: "this is not (a requirement"))
    }

    func testAnUnverifiedProcessIsNeverScanned() {
        let monitor = TeamsMonitor(verifier: { _ in false })
        let result = monitor.scanOnce()
        XCTAssertFalse(result.teamsRunning && !result.unverifiedProcess && !result.windows.isEmpty,
                       "with nothing verified there must be no windows to read")
        XCTAssertTrue(result.windows.isEmpty)
    }
}

final class VerificationCacheTests: XCTestCase {
    private let started = Date(timeIntervalSince1970: 1_000_000)

    func testAPassIsRememberedForTheLifeOfTheProcess() {
        var cache = VerificationCache()
        var calls = 0
        let verify: (pid_t) -> Bool = { _ in calls += 1; return true }
        XCTAssertTrue(cache.verdict(pid: 42, launched: started, now: started, verify: verify))
        XCTAssertTrue(cache.verdict(pid: 42, launched: started, now: started.addingTimeInterval(3600), verify: verify))
        XCTAssertEqual(calls, 1)
    }

    func testARecycledPidWithANewLaunchDateIsCheckedAgain() {
        var cache = VerificationCache()
        var results = [true, false]
        let verify: (pid_t) -> Bool = { _ in results.removeFirst() }
        XCTAssertTrue(cache.verdict(pid: 42, launched: started, now: started, verify: verify))
        XCTAssertFalse(
            cache.verdict(pid: 42, launched: started.addingTimeInterval(60), now: started, verify: verify))
    }

    func testAFailureIsNotPermanent() {
        var cache = VerificationCache()
        var results = [false, true]
        var calls = 0
        let verify: (pid_t) -> Bool = { _ in calls += 1; return results.removeFirst() }
        XCTAssertFalse(cache.verdict(pid: 42, launched: started, now: started, verify: verify))
        // Not re-checked on every scan...
        XCTAssertFalse(cache.verdict(pid: 42, launched: started, now: started.addingTimeInterval(5), verify: verify))
        XCTAssertEqual(calls, 1)
        // ...but looked at again once the retry delay has passed (e.g. Teams finished launching).
        XCTAssertTrue(cache.verdict(pid: 42, launched: started, now: started.addingTimeInterval(31), verify: verify))
        XCTAssertEqual(calls, 2)
    }

    func testAProcessWithoutALaunchDateIsNotTrustedForLong() {
        var cache = VerificationCache()
        var calls = 0
        let verify: (pid_t) -> Bool = { _ in calls += 1; return true }
        _ = cache.verdict(pid: 7, launched: nil, now: started, verify: verify)
        _ = cache.verdict(pid: 7, launched: nil, now: started.addingTimeInterval(2), verify: verify)
        XCTAssertEqual(calls, 1)
        _ = cache.verdict(pid: 7, launched: nil, now: started.addingTimeInterval(6), verify: verify)
        XCTAssertEqual(calls, 2)
    }

    func testEntriesForProcessesThatHaveGoneAreForgotten() {
        var cache = VerificationCache()
        var calls = 0
        let verify: (pid_t) -> Bool = { _ in calls += 1; return true }
        _ = cache.verdict(pid: 42, launched: started, now: started, verify: verify)
        cache.prune(keeping: [])
        _ = cache.verdict(pid: 42, launched: started, now: started, verify: verify)
        XCTAssertEqual(calls, 2)
    }
}
