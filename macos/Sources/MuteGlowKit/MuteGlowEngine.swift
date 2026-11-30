import AppKit
import Foundation
import MuteGlowCore

/// Simulated state for the explicit demo/test mode. Never derived from Teams.
public struct DemoState: Equatable {
    public var muted: Bool
    /// Cocoa-coordinate frame of the demo window the glow should frame.
    public var windowFrame: CGRect
    /// False while the demo window is minimized or closed, so the glow is not left floating.
    public var isVisible: Bool

    public init(muted: Bool, windowFrame: CGRect, isVisible: Bool = true) {
        self.muted = muted
        self.windowFrame = windowFrame
        self.isVisible = isVisible
    }
}

/// Joins permission state, the Teams monitor, the overlay and demo mode into one observable status.
@MainActor
public final class MuteGlowEngine {
    public static let demoBadge = "DEMO · SIMULATED"
    private static let demoTargetID = "demo"

    public private(set) var status: MuteStatus = .teamsNotRunning {
        didSet { if status != oldValue { onChange?() } }
    }
    public private(set) var lastScan: TeamsScan?
    public private(set) var lastEvaluation: Evaluation?
    public var onChange: (() -> Void)?

    public let overlay: OverlayController
    private let monitor: TeamsMonitor
    private let preferences: Preferences
    private let trustProvider: () -> Bool
    private var trustTimer: Timer?
    private var monitorRunning = false
    /// Bumped on every monitor start and stop. Results queued before a stop/restart carry an older
    /// value and are dropped, so a stale scan can never resurrect a glow or a status.
    private(set) var session: UInt64 = 0
    private var latestGlowFrames: [String: WindowScan] = [:]
    public private(set) var demo: DemoState?

    public init(
        preferences: Preferences = .shared,
        monitor: TeamsMonitor = TeamsMonitor(),
        overlay: OverlayController? = nil,
        trustProvider: @escaping () -> Bool = { AXAccess.isTrusted }
    ) {
        self.preferences = preferences
        self.monitor = monitor
        self.overlay = overlay ?? OverlayController()
        self.trustProvider = trustProvider

        monitor.matcher = preferences.matcher
        monitor.onEvaluation = { [weak self] stable, scan, session in
            MainActor.assumeIsolated { self?.handle(stable: stable, scan: scan, session: session) }
        }
        monitor.onFrames = { [weak self] updates, session in
            MainActor.assumeIsolated { self?.handle(frames: updates, session: session) }
        }
    }

    public var isEnabled: Bool {
        get { preferences.glowEnabled }
        set {
            preferences.glowEnabled = newValue
            reconcile()
        }
    }

    public var accessibilityTrusted: Bool { trustProvider() }

    public func start() {
        trustTimer?.invalidate()
        trustTimer = Timer.scheduledTimer(withTimeInterval: 1.5, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated { self?.reconcile() }
        }
        reconcile()
    }

    public func stop() {
        trustTimer?.invalidate()
        trustTimer = nil
        stopMonitor()
        overlay.removeAll()
    }

    /// One-shot scan for diagnostics. Runs off the main thread; `completion` is called on the main queue.
    public func diagnosticScan(_ completion: @escaping @Sendable (TeamsScan) -> Void) {
        monitor.scanAsync(completion)
    }

    // MARK: - Demo mode

    public func startDemo(_ state: DemoState) {
        demo = state
        reconcile()
    }

    public func updateDemo(_ state: DemoState) {
        guard demo != nil else { return }
        demo = state
        applyDemoOverlay()
        status = .demo(muted: state.muted)
    }

    public func stopDemo() {
        demo = nil
        overlay.removeAll()
        reconcile()
    }

    // MARK: - Internals

    private func reconcile() {
        if demo != nil {
            stopMonitor()
            applyDemoOverlay()
            status = .demo(muted: demo!.muted)
            return
        }
        guard preferences.glowEnabled else {
            stopMonitor()
            overlay.removeAll()
            status = .disabled
            return
        }
        guard trustProvider() else {
            stopMonitor()
            overlay.removeAll()
            status = .needsAccessibility
            return
        }
        if !monitorRunning {
            monitorRunning = true
            session &+= 1
            // Until the first real scan lands, don't keep showing a state from before (a stale DEMO line
            // after leaving demo mode would look like the real status), and don't claim Teams isn't
            // running before anything has looked.
            status = .unknown(.starting)
            monitor.start(session: session)
        }
    }

    private func stopMonitor() {
        guard monitorRunning else { return }
        session &+= 1
        monitor.stop()
        monitorRunning = false
    }

    private func applyDemoOverlay() {
        guard let demo else { return }
        if demo.muted, demo.isVisible {
            overlay.apply([GlowTarget(id: Self.demoTargetID, frame: demo.windowFrame, badge: Self.demoBadge)])
        } else {
            overlay.removeAll()
        }
    }

    private func handle(stable: Evaluation, scan: TeamsScan, session: UInt64) {
        guard demo == nil, monitorRunning, session == self.session else { return }
        lastScan = scan
        lastEvaluation = stable
        let primaryHeight = NSScreen.screens.first?.frame.height ?? 0
        let targets: [GlowTarget] = stable.glowWindows.compactMap { window in
            guard let frame = window.frame, ScreenGeometry.isUsable(frame) else { return nil }
            return GlowTarget(
                id: window.id,
                frame: ScreenGeometry.cocoaRect(fromAX: frame, primaryScreenHeight: primaryHeight))
        }
        overlay.apply(targets)
        // Claim "muted" only when a glow is actually being drawn for it.
        if stable.status == .muted, !stable.glowWindows.isEmpty, targets.isEmpty {
            status = .unknown(.glowUnavailable)
        } else {
            status = stable.status
        }
    }

    private func handle(frames: [FrameUpdate], session: UInt64) {
        guard demo == nil, monitorRunning, session == self.session else { return }
        let primaryHeight = NSScreen.screens.first?.frame.height ?? 0
        var converted: [String: CGRect?] = [:]
        for update in frames {
            if update.isMinimized {
                converted[update.id] = .some(nil)
            } else if let frame = update.frame {
                converted[update.id] = .some(ScreenGeometry.cocoaRect(fromAX: frame, primaryScreenHeight: primaryHeight))
            } else {
                converted[update.id] = .some(nil)
            }
        }
        overlay.updateFrames(converted)
    }
}
