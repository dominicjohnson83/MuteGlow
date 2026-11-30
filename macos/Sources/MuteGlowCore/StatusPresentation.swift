import Foundation

public enum StatusIcon: Equatable, Sendable {
    case live          // mic fine / idle
    case muted         // red
    case unknown       // ?
    case attention     // permission needed
    case off           // disabled / Teams not running
    case demo
}

/// The words and icon the menu shows for a status. Kept separate so the wording is testable.
public struct StatusPresentation: Equatable, Sendable {
    public var icon: StatusIcon
    public var headline: String
    public var detail: String?

    public init(icon: StatusIcon, headline: String, detail: String? = nil) {
        self.icon = icon
        self.headline = headline
        self.detail = detail
    }

    public static func make(for status: MuteStatus, minimizedWhileMuted: Bool = false) -> StatusPresentation {
        switch status {
        case .disabled:
            return .init(icon: .off, headline: "Glow is turned off")
        case .needsAccessibility:
            return .init(
                icon: .attention,
                headline: "Accessibility access needed",
                detail: "MuteGlow reads Teams' mic button through Accessibility. It never records audio.")
        case .teamsNotRunning:
            return .init(icon: .off, headline: "Teams isn't running")
        case .noCall:
            return .init(icon: .live, headline: "No Teams call detected")
        case .unmuted:
            return .init(icon: .live, headline: "Mic is live in Teams")
        case .muted:
            return .init(
                icon: .muted,
                headline: "You're on mute in Teams",
                detail: minimizedWhileMuted ? "The call window is minimized, so there is no window to frame." : nil)
        case .unknown(let reason):
            return .init(icon: .unknown, headline: "Mic state unknown", detail: reason.explanation)
        case .demo(let muted):
            return .init(
                icon: .demo,
                headline: muted ? "DEMO: simulated mute" : "DEMO: simulated unmuted",
                detail: "Demo mode is simulated. It is not reading Teams.")
        }
    }
}

extension UnknownReason {
    public var explanation: String {
        switch self {
        case .teamsTreeUnavailable:
            return "Teams isn't exposing its window contents to Accessibility yet."
        case .micControlNotFound:
            return "A Teams call seems active, but its Mute/Unmute mic button couldn't be read."
        case .activeCallUnconfirmed:
            return "A mic control is visible, but no Leave or Hang up control confirms an active call."
        case .conflictingSignals:
            return "Teams windows disagree about whether your mic is muted."
        case .scanIncomplete:
            return "MuteGlow couldn't read every Teams window completely, so it won't guess."
        case .glowUnavailable:
            return "You may be on mute, but the call window's position couldn't be read, so no glow can be drawn."
        case .teamsNotVerified:
            return "A program named Teams is running, but it isn't Microsoft's signed Teams, so MuteGlow ignores it."
        case .starting:
            return "Checking Teams…"
        }
    }
}
