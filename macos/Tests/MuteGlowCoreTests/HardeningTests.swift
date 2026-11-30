import XCTest
@testable import MuteGlowCore

/// Regressions for the pre-release review: an unreadable or oversized Teams tree must read as
/// "unknown", never as a confident muted/unmuted/no-call, and held glows must follow their windows.
final class IncompleteScanTests: XCTestCase {
    private let mutedCall = Fixtures.callWindow(mic: "Unmute mic")

    func testIncompleteScanWithMutedCallIsUnknownNotMuted() {
        let scan = TeamsScan(teamsRunning: true, windows: [Fixtures.windowScan(tree: mutedCall)], incomplete: true)
        let result = StatusEvaluator.evaluate(scan)
        XCTAssertEqual(result.status, .unknown(.scanIncomplete))
        XCTAssertTrue(result.glowWindows.isEmpty)
    }

    func testTruncatedMutedCallWindowIsUnknownNotMuted() {
        let scan = TeamsScan(teamsRunning: true, windows: [Fixtures.windowScan(tree: mutedCall, truncated: true)])
        XCTAssertEqual(StatusEvaluator.evaluate(scan).status, .unknown(.scanIncomplete))
    }

    func testIncompleteScanOfLiveCallIsUnknownNotUnmuted() {
        let live = Fixtures.callWindow(mic: "Mute mic")
        let scan = TeamsScan(teamsRunning: true, windows: [Fixtures.windowScan(tree: live)], incomplete: true)
        XCTAssertEqual(StatusEvaluator.evaluate(scan).status, .unknown(.scanIncomplete))
    }

    func testIncompleteScanWithNothingFoundIsUnknownNotNoCall() {
        XCTAssertEqual(StatusEvaluator.evaluate(TeamsScan(teamsRunning: true, incomplete: true)).status,
                       .unknown(.scanIncomplete))
        let chat = TeamsScan(teamsRunning: true, windows: [Fixtures.windowScan(tree: Fixtures.chatWindow())], incomplete: true)
        XCTAssertEqual(StatusEvaluator.evaluate(chat).status, .unknown(.scanIncomplete))
    }

    func testARealConflictIsStillReportedAsAConflictWhenIncomplete() {
        let a = Fixtures.windowScan(id: "a", tree: mutedCall)
        let b = Fixtures.windowScan(id: "b", tree: Fixtures.callWindow(mic: "Mute mic"))
        let scan = TeamsScan(teamsRunning: true, windows: [a, b], incomplete: true)
        XCTAssertEqual(StatusEvaluator.evaluate(scan).status, .unknown(.conflictingSignals))
    }

    func testAReadableCallNextToAnUnreadableCallWindowIsUnknownNotLive() {
        let live = Fixtures.windowScan(id: "live", tree: Fixtures.callWindow(mic: "Mute mic"))
        let unreadable = Fixtures.windowScan(id: "second", tree: Fixtures.callWindow(mic: nil))
        let result = StatusEvaluator.evaluate(TeamsScan(teamsRunning: true, windows: [live, unreadable]))
        XCTAssertEqual(result.status, .unknown(.micControlNotFound))
        XCTAssertTrue(result.glowWindows.isEmpty)
    }

    func testAMutedCallNextToAnUnreadableCallWindowIsUnknownNotMuted() {
        let muted = Fixtures.windowScan(id: "muted", tree: mutedCall)
        let unreadable = Fixtures.windowScan(id: "second", tree: Fixtures.callWindow(mic: nil))
        let result = StatusEvaluator.evaluate(TeamsScan(teamsRunning: true, windows: [muted, unreadable]))
        XCTAssertEqual(result.status, .unknown(.micControlNotFound))
        XCTAssertTrue(result.glowWindows.isEmpty)
    }

    func testMutedCallWithoutAnyReadableWindowPositionIsGlowUnavailable() {
        let unframed = Fixtures.windowScan(tree: mutedCall, frame: nil)
        let result = StatusEvaluator.evaluate(TeamsScan(teamsRunning: true, windows: [unframed]))
        XCTAssertEqual(result.status, .unknown(.glowUnavailable))
    }

    func testAnUnsignedLookAlikeIsReportedAsNotVerifiedNotAsNotRunning() {
        XCTAssertEqual(StatusEvaluator.evaluate(.unverified).status, .unknown(.teamsNotVerified))
        XCTAssertEqual(StatusEvaluator.evaluate(.notRunning).status, .teamsNotRunning)
        let words = StatusPresentation.make(for: .unknown(.teamsNotVerified))
        XCTAssertEqual(words.icon, .unknown)
        XCTAssertNotNil(words.detail)
    }

    func testNewUnknownReasonsNeverClaimToBeMutedOrLive() {
        for reason in [UnknownReason.glowUnavailable, .teamsNotVerified, .scanIncomplete, .starting] {
            let words = StatusPresentation.make(for: .unknown(reason))
            XCTAssertEqual(words.icon, .unknown)
            XCTAssertEqual(words.headline, "Mic state unknown")
        }
    }
}

final class RefreshGlowTargetsTests: XCTestCase {
    private let frameA = CGRect(x: 100, y: 100, width: 800, height: 600)
    private let frameB = CGRect(x: 400, y: 300, width: 900, height: 700)

    private func muted(frame: CGRect, minimized: Bool = false, appHidden: Bool = false, incomplete: Bool = false)
        -> (Evaluation, TeamsScan)
    {
        let window = Fixtures.windowScan(
            id: "call", tree: Fixtures.callWindow(mic: "Unmute mic"), frame: frame, minimized: minimized)
        let scan = TeamsScan(teamsRunning: true, appHidden: appHidden, windows: [window], incomplete: incomplete)
        return (StatusEvaluator.evaluate(scan), scan)
    }

    func testAHeldGlowFollowsItsWindowThroughAnUnknownSpell() {
        var stabilizer = StatusStabilizer()
        let t0 = Date(timeIntervalSince1970: 1_000)
        let (first, _) = muted(frame: frameA)
        stabilizer.ingest(first, at: t0)
        stabilizer.ingest(first, at: t0.addingTimeInterval(0.5))
        XCTAssertEqual(stabilizer.stable.status, .muted)

        // The toolbar is briefly unreadable while the window has moved.
        let moved = Fixtures.windowScan(id: "call", tree: AXNodeSnapshot(role: "AXWindow"), frame: frameB)
        let unreadable = TeamsScan(teamsRunning: true, windows: [moved], incomplete: true)
        let held = stabilizer.ingest(StatusEvaluator.evaluate(unreadable), at: t0.addingTimeInterval(1))
        XCTAssertEqual(held.status, .muted, "within the grace period the stable state is kept")
        XCTAssertEqual(held.glowWindows.first?.frame, frameA, "…but the held payload carries the old frame")

        let refreshed = StatusEvaluator.refreshGlowTargets(held, scan: unreadable)
        XCTAssertEqual(refreshed.glowWindows.first?.frame, frameB)
    }

    func testMinimizedHiddenOrClosedWindowsLoseTheirGlow() {
        let (held, _) = muted(frame: frameA)
        XCTAssertEqual(held.glowWindows.count, 1)

        let (_, minimized) = muted(frame: frameA, minimized: true)
        XCTAssertTrue(StatusEvaluator.refreshGlowTargets(held, scan: minimized).glowWindows.isEmpty)

        let (_, hidden) = muted(frame: frameA, appHidden: true)
        XCTAssertTrue(StatusEvaluator.refreshGlowTargets(held, scan: hidden).glowWindows.isEmpty)

        XCTAssertTrue(StatusEvaluator.refreshGlowTargets(held, scan: TeamsScan(teamsRunning: true)).glowWindows.isEmpty)
    }

    func testAWindowMissingFromAnIncompleteScanKeepsItsGlow() {
        let (held, _) = muted(frame: frameA)
        let partial = TeamsScan(teamsRunning: true, incomplete: true)
        XCTAssertEqual(StatusEvaluator.refreshGlowTargets(held, scan: partial).glowWindows.count, 1)
    }

    func testMutedWithOneOfTwoCallWindowsUnframeableIsNotReportedAsPlainMuted() {
        let framed = Fixtures.windowScan(id: "a", tree: Fixtures.callWindow(mic: "Unmute mic"), frame: frameA)
        let unframed = Fixtures.windowScan(id: "b", tree: Fixtures.callWindow(mic: "Unmute mic"), frame: nil)
        let result = StatusEvaluator.evaluate(TeamsScan(teamsRunning: true, windows: [framed, unframed]))
        XCTAssertEqual(result.status, .unknown(.glowUnavailable))
        XCTAssertTrue(result.glowWindows.isEmpty)
    }

    func testAnUnreadableWindowMissingFromAnIncompleteScanLosesItsGlowButAReadableOneFollowsItsFrame() {
        let (held, _) = muted(frame: frameA)
        let partial = TeamsScan(teamsRunning: true, incomplete: true)

        XCTAssertTrue(
            StatusEvaluator.refreshGlowTargets(held, scan: partial, probe: { _ in nil }).glowWindows.isEmpty,
            "a window the live read can no longer find must not be re-drawn from the stale held frame")
        XCTAssertEqual(
            StatusEvaluator.refreshGlowTargets(held, scan: partial, probe: { _ in self.frameB }).glowWindows.first?.frame,
            frameB)
    }

    func testTheFirstScanAfterStartingHoldsCheckingUntilConfirmedAndTeamsQuitIsImmediate() {
        let starting = Evaluation(status: .unknown(.starting))
        let (call, _) = muted(frame: frameA)
        var stabilizer = StatusStabilizer(initial: starting)
        let t0 = Date(timeIntervalSince1970: 1_000)
        XCTAssertEqual(stabilizer.ingest(call, at: t0).status, .unknown(.starting))
        XCTAssertEqual(stabilizer.ingest(call, at: t0.addingTimeInterval(0.5)).status, .muted)

        stabilizer.reset(to: starting)
        XCTAssertEqual(stabilizer.ingest(Evaluation(status: .teamsNotRunning), at: t0).status, .teamsNotRunning)
    }

    func testOnlyAMutedResultCarriesGlows() {
        let unmuted = Evaluation(status: .unmuted)
        XCTAssertEqual(StatusEvaluator.refreshGlowTargets(unmuted, scan: TeamsScan(teamsRunning: true)), unmuted)
    }
}

final class MatcherHardeningTests: XCTestCase {
    func testOverlongLabelsAreNeverMicControls() {
        let matcher = MicLabelMatcher()
        let padded = "Unmute mic" + String(repeating: " ", count: 400) + "x"
        XCTAssertNil(matcher.reading(forLabel: padded))
        XCTAssertEqual(MicLabelMatcher.normalize(String(repeating: "a", count: 300)), "")
        XCTAssertEqual(matcher.reading(forLabel: "Unmute mic"), .muted)
    }

    func testCustomLabelsAreCountedAndSizeLimited() {
        let tooMany = (0..<40).map { "réactiver \($0)" }
        let matcher = MicLabelMatcher(extraMutedLabels: tooMany + ["", "   "])
        XCTAssertEqual(matcher.reading(forLabel: "réactiver 0"), .muted)
        XCTAssertNil(matcher.reading(forLabel: "réactiver 39"), "labels beyond the cap are ignored")

        let long = String(repeating: "m", count: MicLabelMatcher.maxCustomLabelLength + 1)
        let overlong = MicLabelMatcher(extraMutedLabels: [long])
        XCTAssertNil(overlong.reading(forLabel: long))
        XCTAssertEqual(overlong.mutedLabels, MicLabelMatcher.builtInMutedLabels)
    }
}
