import CoreGraphics
import Foundation

/// A microphone control found inside a Teams window.
public struct MicControl: Equatable, Sendable {
    public var label: String
    public var role: String
    public var reading: MicReading
    public var isEnabled: Bool?

    public init(label: String, role: String, reading: MicReading, isEnabled: Bool? = nil) {
        self.label = label
        self.role = role
        self.reading = reading
        self.isEnabled = isEnabled
    }
}

/// How one Teams window's controls agree about the microphone.
public enum WindowMicState: Equatable, Sendable {
    case noMicControl
    case muted
    case unmuted
    case conflicting
}

/// The result of inspecting one Teams window's accessibility tree.
public struct WindowInspection: Equatable, Sendable {
    public var micControls: [MicControl]
    /// Labels of "Hang up"/"Leave"-style buttons: weak evidence the window is a call.
    public var callHintLabels: [String]
    public var nodeCount: Int
    /// True when the scan hit its node/time budget before covering the whole tree.
    public var truncated: Bool
    /// True when an AXWebArea was seen, i.e. Teams exposed its web UI to Accessibility.
    public var hasWebContent: Bool
    /// Control labels from the meeting vocabulary (mute, camera, share, ...). For diagnostics only.
    public var relatedLabels: [String]

    public init(
        micControls: [MicControl] = [],
        callHintLabels: [String] = [],
        nodeCount: Int = 0,
        truncated: Bool = false,
        hasWebContent: Bool = true,
        relatedLabels: [String] = []
    ) {
        self.micControls = micControls
        self.callHintLabels = callHintLabels
        self.nodeCount = nodeCount
        self.truncated = truncated
        self.hasWebContent = hasWebContent
        self.relatedLabels = relatedLabels
    }

    public var micState: WindowMicState {
        let readings = Set(micControls.map(\.reading))
        switch (readings.contains(.muted), readings.contains(.unmuted)) {
        case (false, false): return .noMicControl
        case (true, false): return .muted
        case (false, true): return .unmuted
        case (true, true): return .conflicting
        }
    }
}

public enum TeamsInspector {
    public static let controlRoles: Set<String> = [
        "AXButton", "AXCheckBox", "AXMenuButton", "AXPopUpButton", "AXRadioButton",
    ]

    /// Searches a window snapshot for microphone controls. Pure; works on fixtures and live snapshots alike.
    public static func inspect(
        _ root: AXNodeSnapshot,
        truncated: Bool = false,
        matcher: MicLabelMatcher = MicLabelMatcher()
    ) -> WindowInspection {
        var controls: [MicControl] = []
        var hints: [String] = []
        var related: [String] = []
        var count = 0
        var sawWebArea = false
        root.forEachNode { node in
            count += 1
            if node.role == "AXWebArea" { sawWebArea = true }
            guard controlRoles.contains(node.role), let label = node.label else { return }
            if related.count < 60, MicLabelMatcher.isMeetingVocabulary(label) { related.append(label) }
            if let reading = matcher.reading(forLabel: label) {
                controls.append(MicControl(label: label, role: node.role, reading: reading, isEnabled: node.isEnabled))
            } else if MicLabelMatcher.callEndLabels.contains(MicLabelMatcher.normalize(label)) {
                hints.append(label)
            }
        }
        return WindowInspection(
            micControls: controls,
            callHintLabels: hints,
            nodeCount: count,
            truncated: truncated,
            hasWebContent: sawWebArea,
            relatedLabels: related
        )
    }
}
