import CoreGraphics
import Foundation

/// One Teams window as seen by a scan.
public struct WindowScan: Equatable, Sendable {
    public var id: String
    public var title: String?
    /// AX (top-left origin) global frame.
    public var frame: CGRect?
    public var isMinimized: Bool
    public var inspection: WindowInspection

    public init(id: String, title: String?, frame: CGRect?, isMinimized: Bool, inspection: WindowInspection) {
        self.id = id
        self.title = title
        self.frame = frame
        self.isMinimized = isMinimized
        self.inspection = inspection
    }
}

/// Everything one pass over Microsoft Teams found.
public struct TeamsScan: Equatable, Sendable {
    public var teamsRunning: Bool
    public var appHidden: Bool
    public var windows: [WindowScan]
    /// True when the scan could not cover everything it should have (a read failed, there were too
    /// many windows, or it ran out of time). A scan like this never yields a definite mic state.
    public var incomplete: Bool
    /// True when a process claiming to be Teams was found but did not pass the signature check.
    public var unverifiedProcess: Bool

    public init(
        teamsRunning: Bool, appHidden: Bool = false, windows: [WindowScan] = [],
        incomplete: Bool = false, unverifiedProcess: Bool = false
    ) {
        self.teamsRunning = teamsRunning
        self.appHidden = appHidden
        self.windows = windows
        self.incomplete = incomplete
        self.unverifiedProcess = unverifiedProcess
    }

    public static let notRunning = TeamsScan(teamsRunning: false)
    /// A Teams process exists but is not Microsoft's signed build.
    public static let unverified = TeamsScan(teamsRunning: false, unverifiedProcess: true)
}

public enum UnknownReason: Equatable, Sendable {
    /// Teams' web UI is not exposed to Accessibility (no AXWebArea in any window).
    case teamsTreeUnavailable
    /// A window looks like a call (Hang up/Leave) but no microphone control could be read.
    case micControlNotFound
    case activeCallUnconfirmed
    /// Controls in one or more windows disagree about the mic state.
    case conflictingSignals
    /// The scan ran out of budget, hit a read error or met too many windows before covering everything.
    case scanIncomplete
    /// Muted, but there is no window position to frame, or the glow could not be drawn.
    case glowUnavailable
    /// A process named like Teams is running but is not Microsoft's signed Teams.
    case teamsNotVerified
    /// Monitoring has just (re)started and the first scan hasn't landed yet.
    case starting
}

/// The user-facing mic status. Muted, unmuted and unknown are deliberately distinct.
public enum MuteStatus: Equatable, Sendable {
    case disabled
    case needsAccessibility
    case teamsNotRunning
    case noCall
    case unmuted
    case muted
    case unknown(UnknownReason)
    /// Demo/test mode: simulated, never derived from Teams.
    case demo(muted: Bool)

    public enum Kind: Equatable, Sendable {
        case disabled, needsAccessibility, teamsNotRunning, noCall, unmuted, muted, unknown, demo
    }

    public var kind: Kind {
        switch self {
        case .disabled: return .disabled
        case .needsAccessibility: return .needsAccessibility
        case .teamsNotRunning: return .teamsNotRunning
        case .noCall: return .noCall
        case .unmuted: return .unmuted
        case .muted: return .muted
        case .unknown: return .unknown
        case .demo: return .demo
        }
    }
}

/// A scan reduced to a status plus the windows that should glow.
public struct Evaluation: Equatable, Sendable {
    public var status: MuteStatus
    /// Muted call windows that are visible and should be framed by the glow.
    public var glowWindows: [WindowScan]
    /// All windows that carry a readable microphone control.
    public var callWindows: [WindowScan]

    public init(status: MuteStatus, glowWindows: [WindowScan] = [], callWindows: [WindowScan] = []) {
        self.status = status
        self.glowWindows = glowWindows
        self.callWindows = callWindows
    }
}

public enum StatusEvaluator {
    public static func evaluate(_ scan: TeamsScan) -> Evaluation {
        guard scan.teamsRunning else {
            return Evaluation(status: scan.unverifiedProcess ? .unknown(.teamsNotVerified) : .teamsNotRunning)
        }

        let incomplete = scan.incomplete || scan.windows.contains { $0.inspection.truncated }
        let micWindows = scan.windows.filter { $0.inspection.micState != .noMicControl }
        let callWindows = micWindows.filter { !$0.inspection.callHintLabels.isEmpty }

        if callWindows.isEmpty {
            if !micWindows.isEmpty { return Evaluation(status: .unknown(.activeCallUnconfirmed)) }
            if scan.windows.contains(where: { !$0.inspection.callHintLabels.isEmpty }) {
                return Evaluation(status: .unknown(.micControlNotFound))
            }
            if !scan.windows.isEmpty, !scan.windows.contains(where: { $0.inspection.hasWebContent }) {
                return Evaluation(status: .unknown(.teamsTreeUnavailable))
            }
            if incomplete { return Evaluation(status: .unknown(.scanIncomplete)) }
            return Evaluation(status: .noCall)
        }

        let states = Set(callWindows.map { $0.inspection.micState })
        if states.contains(.conflicting) || (states.contains(.muted) && states.contains(.unmuted)) {
            return Evaluation(status: .unknown(.conflictingSignals), callWindows: callWindows)
        }

        // Another window that looks like a call but whose mic control could not be read might be the one
        // that disagrees, so the readable window alone is not enough to claim a definite state.
        if scan.windows.contains(where: { $0.inspection.micState == .noMicControl && !$0.inspection.callHintLabels.isEmpty }) {
            return Evaluation(status: .unknown(.micControlNotFound), callWindows: callWindows)
        }

        // Anything we could not read might have been a control that disagrees: never claim a definite state.
        if incomplete { return Evaluation(status: .unknown(.scanIncomplete), callWindows: callWindows) }

        if states == [.muted] {
            let shown = scan.appHidden ? [] : callWindows.filter { !$0.isMinimized }
            let visible = shown.filter { $0.frame != nil }
            // A window that should be on screen but has no readable position can't be framed: say so instead of
            // claiming muted while one of the windows has no glow.
            if visible.count < shown.count {
                return Evaluation(status: .unknown(.glowUnavailable), callWindows: callWindows)
            }
            return Evaluation(status: .muted, glowWindows: visible, callWindows: callWindows)
        }
        return Evaluation(status: .unmuted, callWindows: callWindows)
    }

    /// Re-points the glow windows of a held (debounced) evaluation at where their windows are *now*.
    ///
    /// The stabilizer may keep an older "muted" result through a brief unknown spell; the glow must
    /// still follow the window, and must not linger on a window that was minimized, hidden or closed.
    /// A window that is merely absent from an incomplete scan keeps its glow (it may just be unread), unless
    /// `probe` is given and can no longer find it: `probe` returns that window's current frame, or nil if it
    /// is gone, minimized or unreadable, so a window the frame poll already dropped is not brought back.
    public static func refreshGlowTargets(
        _ held: Evaluation, scan: TeamsScan, probe: ((String) -> CGRect?)? = nil
    ) -> Evaluation {
        guard held.status == .muted else { return held }
        var refreshed = held
        refreshed.glowWindows = held.glowWindows.compactMap { window in
            if scan.appHidden { return nil }
            guard let current = scan.windows.first(where: { $0.id == window.id }) else {
                guard scan.incomplete else { return nil }
                guard let probe else { return window }
                guard let frame = probe(window.id) else { return nil }
                var updated = window
                updated.frame = frame
                return updated
            }
            guard !current.isMinimized, let frame = current.frame else { return nil }
            var updated = window
            updated.frame = frame
            updated.isMinimized = false
            return updated
        }
        return refreshed
    }
}
