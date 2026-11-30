import XCTest
@testable import MuteGlowCore

enum Fixtures {
    static func button(_ label: String, role: String = "AXButton", enabled: Bool = true) -> AXNodeSnapshot {
        AXNodeSnapshot(role: role, title: label, descriptionText: label, isEnabled: enabled)
    }

    /// Wraps `inner` in `depth` levels of AXGroup, like Teams' deeply nested web UI.
    static func nested(_ inner: [AXNodeSnapshot], depth: Int = 20) -> AXNodeSnapshot {
        var node = AXNodeSnapshot(role: "AXGroup", children: inner)
        for _ in 0..<depth { node = AXNodeSnapshot(role: "AXGroup", children: [node]) }
        return node
    }

    /// Synthetic call window: toolbar with the given mic button label.
    static func callWindow(mic: String?, extra: [AXNodeSnapshot] = []) -> AXNodeSnapshot {
        var controls = [button("Turn camera on"), button("Share content"), button("Raise your hand"), button("Hang up")]
        if let mic { controls.insert(button(mic), at: 0) }
        controls += extra
        return AXNodeSnapshot(
            role: "AXWindow",
            children: [AXNodeSnapshot(role: "AXGroup", children: [AXNodeSnapshot(role: "AXWebArea", children: [nested(controls)])])])
    }

    /// Synthetic chat window with the chat-list "Unmuted" filter and notification-mute controls.
    static func chatWindow() -> AXNodeSnapshot {
        AXNodeSnapshot(
            role: "AXWindow",
            children: [AXNodeSnapshot(role: "AXWebArea", children: [nested([
                button("Unmuted", role: "AXCheckBox"),
                button("Mute notifications"),
                button("Mute"),
                button("Unmute"),
                button("Mute all"),
                button("Mute Alex Example"),
                button("Mute speaker"),
                button("Chat"), button("Calendar"),
            ])])])
    }

    static func windowScan(
        id: String = "w1", tree: AXNodeSnapshot, frame: CGRect? = CGRect(x: 100, y: 100, width: 800, height: 600),
        minimized: Bool = false, truncated: Bool = false
    ) -> WindowScan {
        WindowScan(id: id, title: nil, frame: frame, isMinimized: minimized,
                   inspection: TeamsInspector.inspect(tree, truncated: truncated))
    }
}

final class MicLabelMatcherTests: XCTestCase {
    let matcher = MicLabelMatcher()

    func testButtonLabelsDescribeTheActionNotTheState() {
        XCTAssertEqual(matcher.reading(forLabel: "Unmute mic"), .muted)
        XCTAssertEqual(matcher.reading(forLabel: "Mute mic"), .unmuted)
        XCTAssertEqual(matcher.reading(forLabel: "Unmute microphone"), .muted)
        XCTAssertEqual(matcher.reading(forLabel: "Mute microphone"), .unmuted)
        XCTAssertEqual(matcher.reading(forLabel: "Unmute my mic"), .muted)
    }

    func testToleratesCaseWhitespaceAndShortcutHints() {
        XCTAssertEqual(matcher.reading(forLabel: "  UNMUTE   MIC "), .muted)
        XCTAssertEqual(matcher.reading(forLabel: "Mute mic (⌘ Shift M)"), .unmuted)
        XCTAssertEqual(matcher.reading(forLabel: "Unmute mic, keyboard shortcut Command+Shift+M"), .muted)
        XCTAssertEqual(matcher.reading(forLabel: "Mute mic\u{00A0}"), .unmuted)
    }

    func testNonMicMuteLabelsNeverMatch() {
        for label in ["Mute", "Unmute", "Unmuted", "Muted", "Mute notifications", "Unmute notifications",
                      "Mute all", "Mute Alex Example", "Mute speaker", "Mute chat", "Mute mic for everyone",
                      "Microphone", "Mic", "Camera", "Turn camera on", "", "   "] {
            XCTAssertNil(matcher.reading(forLabel: label), "'\(label)' must not be read as a mic state")
        }
        XCTAssertNil(matcher.reading(forLabel: nil))
    }

    func testCustomLabelsForOtherLanguages() {
        let french = MicLabelMatcher(extraMutedLabels: ["Réactiver le micro"], extraUnmutedLabels: ["Couper le micro"])
        XCTAssertEqual(french.reading(forLabel: "réactiver le micro"), .muted)
        XCTAssertEqual(french.reading(forLabel: "Couper le micro"), .unmuted)
        XCTAssertNil(matcher.reading(forLabel: "Couper le micro"))
    }

    func testAmbiguousLabelInBothListsIsUnknown() {
        let odd = MicLabelMatcher(extraMutedLabels: ["Mute mic"])
        XCTAssertNil(odd.reading(forLabel: "Mute mic"))
    }
}

final class TeamsInspectorTests: XCTestCase {
    func testDiagnosticsExcludeArbitraryLabelsContainingMeetingWords() {
        let tree = Fixtures.callWindow(mic: "Mute mic", extra: [Fixtures.button("Share project notes with Alex")])
        XCTAssertFalse(TeamsInspector.inspect(tree).relatedLabels.contains("Share project notes with Alex"))
    }
    func testFindsMuteButtonDeepInTheTree() {
        let inspection = TeamsInspector.inspect(Fixtures.callWindow(mic: "Unmute mic"))
        XCTAssertEqual(inspection.micState, .muted)
        XCTAssertEqual(inspection.micControls.count, 1)
        XCTAssertEqual(inspection.callHintLabels, ["Hang up"])
        XCTAssertTrue(inspection.hasWebContent)
        XCTAssertTrue(inspection.relatedLabels.contains("Turn camera on"))
    }

    func testLiveMicIsUnmuted() {
        XCTAssertEqual(TeamsInspector.inspect(Fixtures.callWindow(mic: "Mute mic")).micState, .unmuted)
    }

    func testChatWindowNotificationMuteControlsAreNotMicControls() {
        let inspection = TeamsInspector.inspect(Fixtures.chatWindow())
        XCTAssertEqual(inspection.micState, .noMicControl)
        XCTAssertTrue(inspection.micControls.isEmpty)
    }

    func testOnlyButtonLikeRolesCount() {
        let staticText = AXNodeSnapshot(role: "AXStaticText", title: "Unmute mic", descriptionText: "Unmute mic")
        let window = AXNodeSnapshot(role: "AXWindow", children: [AXNodeSnapshot(role: "AXWebArea", children: [staticText])])
        XCTAssertEqual(TeamsInspector.inspect(window).micState, .noMicControl)
    }

    func testConflictingControlsInOneWindow() {
        let tree = Fixtures.callWindow(mic: "Mute mic", extra: [Fixtures.button("Unmute mic")])
        XCTAssertEqual(TeamsInspector.inspect(tree).micState, .conflicting)
    }

    func testLabelFallsBackToTitle() {
        let node = AXNodeSnapshot(role: "AXButton", title: "Unmute mic", descriptionText: nil)
        XCTAssertEqual(node.label, "Unmute mic")
        let blank = AXNodeSnapshot(role: "AXButton", title: "Unmute mic", descriptionText: "  ")
        XCTAssertEqual(blank.label, "Unmute mic")
    }
}

final class StatusEvaluatorTests: XCTestCase {
    func testPrejoinMicDoesNotProduceACallGlow() {
        let tree = AXNodeSnapshot(role: "AXWebArea", children: [
            Fixtures.button("Unmute mic"), Fixtures.button("Join now")])
        let result = StatusEvaluator.evaluate(TeamsScan(teamsRunning: true, windows: [Fixtures.windowScan(tree: tree)]))
        XCTAssertEqual(result.status, .unknown(.activeCallUnconfirmed))
        XCTAssertTrue(result.glowWindows.isEmpty)
    }
    func testTeamsNotRunning() {
        XCTAssertEqual(StatusEvaluator.evaluate(.notRunning).status, .teamsNotRunning)
    }

    func testChatOnlyIsNoCall() {
        let scan = TeamsScan(teamsRunning: true, windows: [Fixtures.windowScan(tree: Fixtures.chatWindow())])
        let result = StatusEvaluator.evaluate(scan)
        XCTAssertEqual(result.status, .noCall)
        XCTAssertTrue(result.glowWindows.isEmpty)
    }

    func testMutedCallGlowsOnlyTheCallWindow() {
        let call = Fixtures.windowScan(id: "call", tree: Fixtures.callWindow(mic: "Unmute mic"))
        let chat = Fixtures.windowScan(id: "chat", tree: Fixtures.chatWindow())
        let result = StatusEvaluator.evaluate(TeamsScan(teamsRunning: true, windows: [chat, call]))
        XCTAssertEqual(result.status, .muted)
        XCTAssertEqual(result.glowWindows.map(\.id), ["call"])
    }

    func testUnmutedCallDoesNotGlow() {
        let call = Fixtures.windowScan(tree: Fixtures.callWindow(mic: "Mute mic"))
        let result = StatusEvaluator.evaluate(TeamsScan(teamsRunning: true, windows: [call]))
        XCTAssertEqual(result.status, .unmuted)
        XCTAssertTrue(result.glowWindows.isEmpty)
    }

    func testMinimizedOrHiddenMutedCallIsMutedButHasNoGlow() {
        let minimized = Fixtures.windowScan(tree: Fixtures.callWindow(mic: "Unmute mic"), minimized: true)
        XCTAssertEqual(StatusEvaluator.evaluate(TeamsScan(teamsRunning: true, windows: [minimized])).status, .muted)
        XCTAssertTrue(StatusEvaluator.evaluate(TeamsScan(teamsRunning: true, windows: [minimized])).glowWindows.isEmpty)

        let visible = Fixtures.windowScan(tree: Fixtures.callWindow(mic: "Unmute mic"))
        let hiddenApp = TeamsScan(teamsRunning: true, appHidden: true, windows: [visible])
        XCTAssertEqual(StatusEvaluator.evaluate(hiddenApp).status, .muted)
        XCTAssertTrue(StatusEvaluator.evaluate(hiddenApp).glowWindows.isEmpty)
    }

    func testCallWithoutReadableMicControlIsUnknownNotMuted() {
        let call = Fixtures.windowScan(tree: Fixtures.callWindow(mic: nil))
        XCTAssertEqual(StatusEvaluator.evaluate(TeamsScan(teamsRunning: true, windows: [call])).status,
                       .unknown(.micControlNotFound))
    }

    func testUnexposedTreeIsUnknown() {
        let bare = Fixtures.windowScan(tree: AXNodeSnapshot(role: "AXWindow", children: [AXNodeSnapshot(role: "AXGroup")]))
        XCTAssertEqual(StatusEvaluator.evaluate(TeamsScan(teamsRunning: true, windows: [bare])).status,
                       .unknown(.teamsTreeUnavailable))
    }

    func testTruncatedScanWithoutMicIsUnknownNotNoCall() {
        let big = Fixtures.windowScan(tree: Fixtures.chatWindow(), truncated: true)
        XCTAssertEqual(StatusEvaluator.evaluate(TeamsScan(teamsRunning: true, windows: [big])).status,
                       .unknown(.scanIncomplete))
    }

    func testDisagreeingWindowsAreUnknown() {
        let a = Fixtures.windowScan(id: "a", tree: Fixtures.callWindow(mic: "Unmute mic"))
        let b = Fixtures.windowScan(id: "b", tree: Fixtures.callWindow(mic: "Mute mic"))
        let result = StatusEvaluator.evaluate(TeamsScan(teamsRunning: true, windows: [a, b]))
        XCTAssertEqual(result.status, .unknown(.conflictingSignals))
        XCTAssertTrue(result.glowWindows.isEmpty)
    }

    func testTeamsRunningWithNoWindowsIsNoCall() {
        XCTAssertEqual(StatusEvaluator.evaluate(TeamsScan(teamsRunning: true)).status, .noCall)
    }
}

final class StatusStabilizerTests: XCTestCase {
    private let t0 = Date(timeIntervalSince1970: 1_000)
    private let muted = Evaluation(status: .muted)
    private let unmuted = Evaluation(status: .unmuted)
    private let noCall = Evaluation(status: .noCall)
    private let unknown = Evaluation(status: .unknown(.micControlNotFound))

    func testDefiniteChangeNeedsTwoConsecutiveSamples() {
        var s = StatusStabilizer(initial: noCall)
        XCTAssertEqual(s.ingest(muted, at: t0).status, .noCall)
        XCTAssertEqual(s.ingest(muted, at: t0 + 0.5).status, .muted)
    }

    func testSingleGlitchSampleIsIgnored() {
        var s = StatusStabilizer(initial: muted)
        XCTAssertEqual(s.ingest(unmuted, at: t0).status, .muted)
        XCTAssertEqual(s.ingest(muted, at: t0 + 0.5).status, .muted)
        XCTAssertEqual(s.ingest(unmuted, at: t0 + 1).status, .muted)
        XCTAssertEqual(s.ingest(unmuted, at: t0 + 1.5).status, .unmuted)
    }

    func testBriefUnknownKeepsMutedButSustainedUnknownIsReported() {
        var s = StatusStabilizer(initial: muted, unknownGrace: 2)
        XCTAssertEqual(s.ingest(unknown, at: t0).status, .muted)
        XCTAssertEqual(s.ingest(unknown, at: t0 + 1.9).status, .muted)
        XCTAssertEqual(s.ingest(unknown, at: t0 + 2.0).status.kind, .unknown)
    }

    func testUnknownGraceRestartsAfterRecovery() {
        var s = StatusStabilizer(initial: muted, unknownGrace: 2)
        _ = s.ingest(unknown, at: t0)
        _ = s.ingest(muted, at: t0 + 1)
        XCTAssertEqual(s.ingest(unknown, at: t0 + 1.5).status, .muted)
        XCTAssertEqual(s.ingest(unknown, at: t0 + 3.4).status, .muted)
        XCTAssertEqual(s.ingest(unknown, at: t0 + 3.5).status.kind, .unknown)
    }

    func testTeamsQuittingIsImmediate() {
        var s = StatusStabilizer(initial: muted)
        XCTAssertEqual(s.ingest(.init(status: .teamsNotRunning), at: t0).status, .teamsNotRunning)
    }

    func testMeetingEndRemovesMutedAfterConfirmation() {
        var s = StatusStabilizer(initial: muted)
        XCTAssertEqual(s.ingest(noCall, at: t0).status, .muted)
        XCTAssertEqual(s.ingest(noCall, at: t0 + 0.5).status, .noCall)
    }

    func testFreshPayloadIsAdoptedWhenKindIsUnchanged() {
        var s = StatusStabilizer(initial: muted)
        let moved = Evaluation(status: .muted, glowWindows: [Fixtures.windowScan(id: "x", tree: Fixtures.callWindow(mic: "Unmute mic"))])
        XCTAssertEqual(s.ingest(moved, at: t0).glowWindows.map(\.id), ["x"])
    }
}

final class ScreenGeometryTests: XCTestCase {
    func testAXToCocoaOnPrimaryDisplay() {
        let rect = ScreenGeometry.cocoaRect(fromAX: CGRect(x: 100, y: 50, width: 800, height: 600), primaryScreenHeight: 1117)
        XCTAssertEqual(rect, CGRect(x: 100, y: 467, width: 800, height: 600))
    }

    func testDisplayAbovePrimaryHasNegativeAXYAndPositiveCocoaY() {
        let rect = ScreenGeometry.cocoaRect(fromAX: CGRect(x: 0, y: -900, width: 1000, height: 800), primaryScreenHeight: 1117)
        XCTAssertEqual(rect.origin.y, 1117 + 900 - 800)
    }

    func testOverlayFrameInflates() {
        let frame = ScreenGeometry.overlayFrame(around: CGRect(x: 100, y: 100, width: 400, height: 300), margin: 40)
        XCTAssertEqual(frame, CGRect(x: 60, y: 60, width: 480, height: 380))
    }

    func testDegenerateFramesAreUnusable() {
        XCTAssertFalse(ScreenGeometry.isUsable(CGRect(x: 0, y: 0, width: 10, height: 10)))
        XCTAssertFalse(ScreenGeometry.isUsable(CGRect(x: CGFloat.nan, y: 0, width: 500, height: 500)))
        XCTAssertTrue(ScreenGeometry.isUsable(CGRect(x: 0, y: 0, width: 500, height: 500)))
        XCTAssertFalse(ScreenGeometry.isUsable(CGRect(x: 0, y: 0, width: 100_000, height: 100_000)))
        XCTAssertFalse(ScreenGeometry.isUsable(CGRect(x: 0, y: 0, width: 16_000, height: 16_000)), "area cap")
        XCTAssertFalse(ScreenGeometry.isUsable(CGRect(x: 5_000_000, y: 0, width: 500, height: 500)))
        XCTAssertTrue(ScreenGeometry.isUsable(CGRect(x: -3_840, y: 0, width: 7_680, height: 2_160)))
    }
}

final class StatusPresentationTests: XCTestCase {
    func testDemoIsAlwaysLabelledSimulated() {
        for muted in [true, false] {
            let p = StatusPresentation.make(for: .demo(muted: muted))
            XCTAssertTrue(p.headline.hasPrefix("DEMO"))
            XCTAssertEqual(p.icon, .demo)
            XCTAssertTrue(p.detail?.contains("not reading Teams") ?? false)
        }
    }

    func testUnknownNeverClaimsMutedOrLive() {
        let p = StatusPresentation.make(for: .unknown(.micControlNotFound))
        XCTAssertEqual(p.icon, .unknown)
        XCTAssertFalse(p.headline.lowercased().contains("mute"))
        XCTAssertNotNil(p.detail)
    }

    func testOnlyMutedUsesTheMutedIcon() {
        XCTAssertEqual(StatusPresentation.make(for: .muted).icon, .muted)
        XCTAssertNotEqual(StatusPresentation.make(for: .unmuted).icon, .muted)
        XCTAssertEqual(StatusPresentation.make(for: .needsAccessibility).icon, .attention)
    }
}
