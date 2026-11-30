import Foundation

/// Debounces raw evaluations so a single misread never flashes or clears the glow.
///
/// - A change to a different definite state (muted/unmuted/no call) needs `confirmSamples`
///   consecutive agreeing samples.
/// - While muted/unmuted, an `unknown` reading is tolerated for `unknownGrace` seconds
///   (the Teams toolbar re-renders) before it is reported.
/// - Teams quitting is reported immediately.
public struct StatusStabilizer {
    public var confirmSamples: Int
    public var unknownGrace: TimeInterval

    public private(set) var stable: Evaluation
    private var pendingKind: MuteStatus.Kind?
    private var pendingCount = 0
    private var unknownSince: Date?

    public init(initial: Evaluation = Evaluation(status: .teamsNotRunning), confirmSamples: Int = 2, unknownGrace: TimeInterval = 2.0) {
        self.stable = initial
        self.confirmSamples = confirmSamples
        self.unknownGrace = unknownGrace
    }

    public mutating func reset(to evaluation: Evaluation = Evaluation(status: .teamsNotRunning)) {
        stable = evaluation
        pendingKind = nil
        pendingCount = 0
        unknownSince = nil
    }

    @discardableResult
    public mutating func ingest(_ raw: Evaluation, at now: Date) -> Evaluation {
        let rawKind = raw.status.kind

        if rawKind == stable.status.kind {
            clearPending()
            // Same kind: take the fresh payload (reason, windows), except never let `unknown`
            // reasons flap the stable value mid-grace.
            stable = raw
            return stable
        }

        if rawKind == .teamsNotRunning {
            reset(to: raw)
            return stable
        }

        if rawKind == .unknown, stable.status.kind == .muted || stable.status.kind == .unmuted {
            clearPendingKind()
            let since = unknownSince ?? now
            unknownSince = since
            if now.timeIntervalSince(since) >= unknownGrace {
                adopt(raw)
            }
            return stable
        }

        unknownSince = nil
        if pendingKind == rawKind {
            pendingCount += 1
        } else {
            pendingKind = rawKind
            pendingCount = 1
        }
        if pendingCount >= confirmSamples {
            adopt(raw)
        }
        return stable
    }

    private mutating func adopt(_ raw: Evaluation) {
        stable = raw
        clearPending()
    }

    private mutating func clearPending() {
        clearPendingKind()
        unknownSince = nil
    }

    private mutating func clearPendingKind() {
        pendingKind = nil
        pendingCount = 0
    }
}
