import Foundation

/// What the user's microphone is doing, as stated by an explicit Teams control label.
public enum MicReading: String, Equatable, Sendable {
    case muted
    case unmuted
}

/// Maps the accessible label of a Teams call control to a microphone state.
///
/// Teams' call toolbar button describes the *action* it will perform:
/// "Mute mic" is shown while the mic is live, "Unmute mic" while it is muted.
/// Only labels that name the microphone are accepted, so chat-notification mute
/// ("Mute notifications", the "Unmuted" chat filter), "Mute all", roster entries for
/// other people and speaker controls never match.
public struct MicLabelMatcher: Equatable, Sendable {
    /// Labels (already normalised) shown while the mic is muted.
    public static let builtInMutedLabels: Set<String> = [
        "unmute mic", "unmute microphone", "unmute my mic", "unmute my microphone",
    ]
    /// Labels (already normalised) shown while the mic is live.
    public static let builtInUnmutedLabels: Set<String> = [
        "mute mic", "mute microphone", "mute my mic", "mute my microphone",
    ]

    /// Labels longer than this are never mic controls; refusing them keeps a hostile tree cheap to scan.
    public static let maxLabelLength = 256
    public static let maxCustomLabels = 32
    public static let maxCustomLabelLength = 64

    public var mutedLabels: Set<String>
    public var unmutedLabels: Set<String>

    /// - Parameters:
    ///   - extraMutedLabels: user-supplied labels for non-English Teams UIs (shown while muted).
    ///   - extraUnmutedLabels: user-supplied labels for non-English Teams UIs (shown while live).
    public init(extraMutedLabels: [String] = [], extraUnmutedLabels: [String] = []) {
        mutedLabels = Self.builtInMutedLabels.union(Self.sanitized(extraMutedLabels))
        unmutedLabels = Self.builtInUnmutedLabels.union(Self.sanitized(extraUnmutedLabels))
    }

    private static func sanitized(_ labels: [String]) -> [String] {
        labels.prefix(maxCustomLabels)
            .filter { $0.utf16.count <= maxCustomLabelLength }
            .map(normalize)
            .filter { !$0.isEmpty }
    }

    /// Returns nil for any label that is not an explicit microphone mute/unmute control.
    public func reading(forLabel raw: String?) -> MicReading? {
        guard let raw else { return nil }
        let label = Self.normalize(raw)
        if label.isEmpty { return nil }
        let isMuted = mutedLabels.contains(label)
        let isUnmuted = unmutedLabels.contains(label)
        if isMuted == isUnmuted { return nil }
        return isMuted ? .muted : .unmuted
    }

    /// Lower-cases, collapses whitespace and removes trailing keyboard-shortcut hints,
    /// e.g. "Mute mic (⌘ Shift M)" -> "mute mic".
    public static func normalize(_ raw: String) -> String {
        if raw.utf16.count > maxLabelLength { return "" }
        var s = raw.lowercased()
            .replacingOccurrences(of: "\u{00A0}", with: " ")
            .trimmingCharacters(in: .whitespacesAndNewlines)
        s = s.replacingOccurrences(of: #"\s*\([^)]*\)\s*$"#, with: "", options: .regularExpression)
        s = s.replacingOccurrences(
            of: #"\s*[,;:–—-]\s*(keyboard\s+)?shortcut\b.*$"#, with: "", options: .regularExpression)
        s = s.replacingOccurrences(of: #"\s+"#, with: " ", options: .regularExpression)
        while let last = s.last, last == "." || last == ":" || last == " " { s.removeLast() }
        return s
    }

    /// Labels of the in-call "end the call" button; used only as weak evidence that a window is a call.
    public static let callEndLabels: Set<String> = ["hang up", "leave", "leave call", "leave meeting", "end call"]

    private static let reportableLabels: Set<String> = builtInMutedLabels.union(builtInUnmutedLabels)
        .union(callEndLabels).union(["turn camera on", "turn camera off", "share content", "raise your hand"])

    /// True for control labels that belong to the call/meeting vocabulary. Diagnostics only ever
    /// reports labels that pass this filter, so chat titles and message text are never exported.
    public static func isMeetingVocabulary(_ raw: String) -> Bool {
        reportableLabels.contains(raw.lowercased())
    }
}
