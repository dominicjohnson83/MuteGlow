import AppKit
import ApplicationServices
import Foundation
import MuteGlowCore

/// Tuning for the monitor's cadence. Defaults balance responsiveness against load on Teams.
public struct MonitorTiming: Sendable {
    /// Base tick; also the cadence of cheap re-reads of an already-found mic button.
    public var tick: TimeInterval = 0.5
    /// How often a window with no mic control is fully re-scanned (looking for a call starting).
    public var idleFullScan: TimeInterval = 2.5
    /// How often a window with a mic control is fully re-scanned (guarding against a re-rendered toolbar).
    public var trackedFullScan: TimeInterval = 6
    /// Poll interval for the glow-window frame while a glow is shown.
    public var framePoll: TimeInterval = 0.05

    public init() {}
}

public struct FrameUpdate: Sendable {
    public var id: String
    /// AX (top-left origin) frame, or nil when the window disappeared / is not usable.
    public var frame: CGRect?
    public var isMinimized: Bool
}

/// Watches Microsoft Teams through the Accessibility API and reports raw and debounced results on the
/// main queue. Reads only; it never performs any action on Teams.
///
/// Only processes that pass a code-signing check against Microsoft's Team ID are read, and each
/// result is tagged with the `session` it was produced for so a result queued before a stop/restart
/// can be discarded by the receiver.
public final class TeamsMonitor: @unchecked Sendable {
    public static let teamsBundleIdentifier = "com.microsoft.teams2"

    public var onEvaluation: (@Sendable (_ stable: Evaluation, _ scan: TeamsScan, _ session: UInt64) -> Void)?
    public var onFrames: (@Sendable (_ updates: [FrameUpdate], _ session: UInt64) -> Void)?
    public var matcher: MicLabelMatcher {
        get { queue.sync { _matcher } }
        set { queue.async { self._matcher = newValue } }
    }

    /// Scans and the debouncer run on `queue`; the 50 ms glow-frame poll runs on its own queue so a slow
    /// scan can never make the glow lag behind its window.
    private let queue = DispatchQueue(label: "muteglow.teams-monitor", qos: .userInitiated)
    private let frameQueue = DispatchQueue(label: "muteglow.teams-frames", qos: .userInitiated)
    private let timing: MonitorTiming
    private let budget: ScanBudget
    private let verifier: @Sendable (pid_t) -> Bool
    private var _matcher = MicLabelMatcher()
    private var scanTimer: DispatchSourceTimer?
    private var frameTimer: DispatchSourceTimer?
    private static let startingEvaluation = Evaluation(status: .unknown(.starting))
    private var stabilizer = StatusStabilizer(initial: TeamsMonitor.startingEvaluation)
    private var session: UInt64 = 0
    private var preparedPIDs = Set<pid_t>()
    private var prepareRetryAt: [pid_t: Date] = [:]
    private var verification = VerificationCache()

    private struct Tracked {
        var element: AXUIElement
        var scan: WindowScan
        var micElement: AXUIElement?
        var hintElements: [AXUIElement]
        var lastFull: Date
    }
    private var tracked: [String: Tracked] = [:]
    /// Last minimized flag the frame poll read per window; touched only on `frameQueue`.
    private var pollMinimized: [String: Bool] = [:]

    /// Shared between the scan queue (writer) and the frame queue (reader).
    private let glowLock = NSLock()
    private var glowElements: [String: AXUIElement] = [:]
    private var glowSession: UInt64 = 0

    public init(
        timing: MonitorTiming = MonitorTiming(),
        budget: ScanBudget = ScanBudget(),
        verifier: @escaping @Sendable (pid_t) -> Bool = { ProcessIdentity.isMicrosoftSigned(pid: $0) }
    ) {
        self.timing = timing
        self.budget = budget
        self.verifier = verifier
    }

    public func start(session newSession: UInt64 = 0) {
        queue.async {
            guard self.scanTimer == nil else { return }
            self.session = newSession
            let timer = DispatchSource.makeTimerSource(queue: self.queue)
            timer.schedule(deadline: .now(), repeating: self.timing.tick, leeway: .milliseconds(50))
            timer.setEventHandler { [weak self] in self?.tick() }
            self.scanTimer = timer
            timer.resume()
        }
    }

    public func stop() {
        queue.async {
            self.scanTimer?.cancel()
            self.scanTimer = nil
            self.frameTimer?.cancel()
            self.frameTimer = nil
            self.tracked.removeAll()
            self.setGlow([:])
            self.stabilizer.reset(to: Self.startingEvaluation)
            self.frameQueue.async { self.pollMinimized.removeAll() }
        }
    }

    // MARK: - Scanning (runs on `queue`)

    /// A glow may only be re-drawn for a window that is positively known to be on screen: an unreadable
    /// minimized flag is not evidence that it was restored.
    /// An unreadable minimized flag keeps whatever was last read for that window instead of guessing "on screen".
    static func resolveMinimized(read: Bool?, previous: Bool?) -> Bool {
        read ?? previous ?? false
    }

    static func liveGlowFrame(minimized: Bool?, frame: CGRect?) -> CGRect? {
        minimized == false ? frame : nil
    }

    private func tick() {
        let scan = performScan()
        let evaluation = StatusEvaluator.evaluate(scan)
        let held = stabilizer.ingest(evaluation, at: Date())
        // The debounced result may be a little older than the scan; the glow must follow the window now.
        let stable = StatusEvaluator.refreshGlowTargets(held, scan: scan) { [self] id in
            guard let element = tracked[id]?.element else { return nil }
            return Self.liveGlowFrame(minimized: AX.bool(element, kAXMinimizedAttribute), frame: AX.frame(element))
        }
        setGlow(
            Dictionary(
                stable.glowWindows.compactMap { window in tracked[window.id].map { (window.id, $0.element) } },
                uniquingKeysWith: { first, _ in first }))
        updateFrameTimer()
        let callback = onEvaluation
        let current = session
        DispatchQueue.main.async { callback?(stable, scan, current) }
    }

    /// Verified Teams processes (passes cached per process, failures retried), and whether any unverified look-alike exists.
    private func verifiedTeamsApps() -> (apps: [NSRunningApplication], sawUnverified: Bool) {
        let candidates = NSRunningApplication.runningApplications(withBundleIdentifier: Self.teamsBundleIdentifier)
            .filter { !$0.isTerminated }
        let live = Set(candidates.map(\.processIdentifier))
        verification.prune(keeping: live)
        preparedPIDs.formIntersection(live)
        prepareRetryAt = prepareRetryAt.filter { live.contains($0.key) }

        var apps: [NSRunningApplication] = []
        var sawUnverified = false
        for app in candidates {
            if verification.verdict(pid: app.processIdentifier, launched: app.launchDate, verify: verifier) {
                apps.append(app)
            } else {
                sawUnverified = true
            }
        }
        return (apps, sawUnverified && apps.isEmpty)
    }

    private func performScan() -> TeamsScan {
        // The system-wide element sets the default for every element read in this process; a per-element
        // value only covers that one element, so window and control reads would otherwise wait ~6 s.
        // Set on every scan so it also covers the --probe and diagnostics paths, not just monitoring.
        AXUIElementSetMessagingTimeout(AXUIElementCreateSystemWide(), 0.5)
        let (apps, sawUnverified) = verifiedTeamsApps()
        guard !apps.isEmpty else {
            tracked.removeAll()
            return sawUnverified ? .unverified : .notRunning
        }

        let now = Date()
        let matcher = _matcher
        var results: [WindowScan] = []
        var incomplete = false
        var listingFailed = false
        var seen = Set<String>()
        var windows: [AXUIElement] = []

        for app in apps {
            let appElement = AXUIElementCreateApplication(app.processIdentifier)
            AXUIElementSetMessagingTimeout(appElement, 0.5)
            prepareOnce(appElement, pid: app.processIdentifier)
            let listed = AX.elementsChecked(appElement, kAXWindowsAttribute, strict: true)
            if !listed.complete {
                incomplete = true
                listingFailed = true
            }
            windows += listed.items
        }
        if windows.count > budget.maxWindows { incomplete = true }

        for window in windows.prefix(budget.maxWindows) {
            if Date().timeIntervalSince(now) > budget.maxTotalSeconds {
                incomplete = true
                break
            }
            let id = AX.identifier(for: window)
            // Two different windows sharing an id would let one hide the other: don't guess.
            guard seen.insert(id).inserted else { incomplete = true; continue }
            var entry = tracked[id]
            if let existing = entry, !CFEqual(existing.element, window) { entry = nil }

            var needsFull = entry == nil
            if let current = entry {
                let age = now.timeIntervalSince(current.lastFull)
                if let mic = current.micElement {
                    if age >= timing.trackedFullScan {
                        needsFull = true
                    } else if let control = LiveScanner.fastRead(mic, matcher: matcher),
                        current.hintElements.allSatisfy(LiveScanner.hintStillValid)
                    {
                        var scan = current.scan
                        scan.inspection.micControls = [control]
                        entry?.scan = scan
                    } else {
                        needsFull = true
                    }
                } else if age >= timing.idleFullScan {
                    needsFull = true
                }
            }

            if needsFull {
                let live = LiveScanner.scanWindow(window, matcher: matcher, budget: budget)
                entry = Tracked(
                    element: window, scan: live.scan, micElement: live.micElement,
                    hintElements: live.hintElements, lastFull: now)
            }

            guard var current = entry else { continue }
            current.scan.frame = AX.frame(window)
            current.scan.isMinimized = Self.resolveMinimized(
                read: AX.bool(window, kAXMinimizedAttribute), previous: tracked[id]?.scan.isMinimized)
            tracked[id] = current
            results.append(current.scan)
        }
        // Keep entries for every window that still exists, even ones this scan did not reach. After a failed
        // window listing nothing can be said about which windows are gone, so keep them all: the frame poll
        // keeps following (or removing) the glow instead of being left without an element to read.
        if !listingFailed {
            let existing = Set(windows.map(AX.identifier(for:)))
            tracked = tracked.filter { existing.contains($0.key) }
        }

        return TeamsScan(
            teamsRunning: true, appHidden: apps.allSatisfy(\.isHidden), windows: results, incomplete: incomplete)
    }

    /// `AXManualAccessibility` is the standard switch assistive technologies use to ask a Chromium/Electron
    /// app to build its accessibility tree. It is remembered per Teams process only once it was accepted;
    /// a failed attempt is retried after a short pause.
    private func prepareOnce(_ appElement: AXUIElement, pid: pid_t) {
        guard !preparedPIDs.contains(pid) else { return }
        if let retryAt = prepareRetryAt[pid], retryAt > Date() { return }
        switch AXUIElementSetAttributeValue(appElement, "AXManualAccessibility" as CFString, kCFBooleanTrue) {
        case .success, .attributeUnsupported:
            preparedPIDs.insert(pid)
            prepareRetryAt[pid] = nil
        default:
            prepareRetryAt[pid] = Date().addingTimeInterval(10)
        }
    }

    // MARK: - Frame tracking

    private func setGlow(_ elements: [String: AXUIElement]) {
        glowLock.lock()
        glowElements = elements
        glowSession = session
        glowLock.unlock()
    }

    private func glowSnapshot() -> (elements: [String: AXUIElement], session: UInt64) {
        glowLock.lock()
        defer { glowLock.unlock() }
        return (glowElements, glowSession)
    }

    /// Runs on `queue` (it owns the timer); the poll itself runs on `frameQueue`.
    private func updateFrameTimer() {
        if glowSnapshot().elements.isEmpty {
            frameTimer?.cancel()
            frameTimer = nil
            return
        }
        guard frameTimer == nil else { return }
        let timer = DispatchSource.makeTimerSource(queue: frameQueue)
        timer.schedule(deadline: .now(), repeating: timing.framePoll, leeway: .milliseconds(5))
        timer.setEventHandler { [weak self] in self?.pollFrames() }
        frameTimer = timer
        timer.resume()
    }

    private func pollFrames() {
        let snapshot = glowSnapshot()
        let updates = snapshot.elements.map { id, element -> FrameUpdate in
            let minimized = Self.resolveMinimized(
                read: AX.bool(element, kAXMinimizedAttribute), previous: pollMinimized[id])
            return FrameUpdate(id: id, frame: AX.frame(element), isMinimized: minimized)
        }
        pollMinimized = Dictionary(updates.map { ($0.id, $0.isMinimized) }, uniquingKeysWith: { first, _ in first })
        guard !updates.isEmpty else { return }
        let callback = onFrames
        DispatchQueue.main.async { callback?(updates, snapshot.session) }
    }

    // MARK: - One-shot scans for diagnostics / --probe

    /// Synchronous one-shot scan (no debouncing) for the command-line `--probe`. Blocks until done.
    public func scanOnce() -> TeamsScan {
        queue.sync { performScan() }
    }

    /// One-shot scan that never blocks the caller; `completion` runs on the main queue.
    public func scanAsync(_ completion: @escaping @Sendable (TeamsScan) -> Void) {
        queue.async {
            let scan = self.performScan()
            DispatchQueue.main.async { completion(scan) }
        }
    }
}
