import AppKit
import Foundation
import MuteGlowCore

/// Builds a privacy-safe, copyable report about what MuteGlow can see in Teams.
/// It lists only meeting-vocabulary control labels (Mute mic, Camera, Leave, ...), never chat content,
/// window titles, names or message text.
public enum Diagnostics {
    public static func report(
        trusted: Bool,
        scan: TeamsScan?,
        status: MuteStatus,
        appVersion: String
    ) -> String {
        var lines: [String] = []
        lines.append("MuteGlow diagnostics (privacy-safe: meeting-control labels only)")
        lines.append("MuteGlow \(appVersion) · macOS \(ProcessInfo.processInfo.operatingSystemVersionString)")
        lines.append("Mac language: \(Locale.preferredLanguages.first ?? "unknown")")
        lines.append("Accessibility trusted: \(trusted ? "yes" : "no")")
        lines.append("Status: \(StatusPresentation.make(for: status).headline)")

        guard let scan else {
            lines.append("No scan available yet.")
            return lines.joined(separator: "\n")
        }
        lines.append("Teams running: \(scan.teamsRunning ? "yes" : "no")")
        if scan.unverifiedProcess { lines.append("A process named Teams was found but is not Microsoft-signed: ignored") }
        if scan.incomplete { lines.append("Scan incomplete: some windows or controls could not be read") }
        for (index, window) in scan.windows.enumerated() {
            let inspection = window.inspection
            lines.append("")
            var header = "Window \(index + 1): \(inspection.nodeCount) nodes"
            if let frame = window.frame {
                header += ", \(Int(frame.width))×\(Int(frame.height))"
            }
            if window.isMinimized { header += ", minimized" }
            if inspection.truncated { header += ", scan truncated" }
            if !inspection.hasWebContent { header += ", no web content exposed" }
            lines.append(header)
            lines.append("  mic state: \(describe(inspection.micState))")
            for control in inspection.micControls {
                lines.append("  mic control: [\(control.role)] -> \(control.reading.rawValue)")
            }
            if !inspection.callHintLabels.isEmpty {
                lines.append("  call-end controls: \(inspection.callHintLabels.count)")
            }
            if !inspection.relatedLabels.isEmpty {
                lines.append("  meeting-related controls: " + inspection.relatedLabels.map { "\"\($0)\"" }.joined(separator: ", "))
            }
        }
        return lines.joined(separator: "\n")
    }

    private static func describe(_ state: WindowMicState) -> String {
        switch state {
        case .noMicControl: return "no mic control found"
        case .muted: return "MUTED (control says Unmute)"
        case .unmuted: return "unmuted (control says Mute)"
        case .conflicting: return "conflicting controls"
        }
    }
}
