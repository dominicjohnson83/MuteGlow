import ApplicationServices
import Foundation
import MuteGlowCore

/// How much work one window scan may do. Teams' web UI can expose thousands of nodes.
public struct ScanBudget: Sendable {
    public var maxNodes: Int
    public var maxDepth: Int
    public var maxSeconds: TimeInterval
    /// Windows inspected per scan; more than this and the scan is reported incomplete.
    public var maxWindows: Int
    /// Wall-clock allowance for a whole scan (all windows together).
    public var maxTotalSeconds: TimeInterval

    public init(
        maxNodes: Int = 5000, maxDepth: Int = 60, maxSeconds: TimeInterval = 1.5,
        maxWindows: Int = 12, maxTotalSeconds: TimeInterval = 4
    ) {
        self.maxNodes = maxNodes
        self.maxDepth = maxDepth
        self.maxSeconds = maxSeconds
        self.maxWindows = maxWindows
        self.maxTotalSeconds = maxTotalSeconds
    }
}

/// Result of scanning one live window.
struct LiveWindowScan {
    var scan: WindowScan
    /// The element carrying the (single) mic label, kept for cheap re-reads.
    var micElement: AXUIElement?
    /// The Leave/Hang up controls found, re-read on the fast path so a changed toolbar forces a full scan.
    var hintElements: [AXUIElement] = []
}

/// Breadth-first, budgeted reader of a window's accessibility tree.
///
/// Privacy: text (title/description) is read only for button-like controls, and list/message/text
/// containers are not descended into, so chat content is never read or retained.
enum LiveScanner {
    /// Roles whose subtrees are chat lists, tables and text: never descended into.
    static let skippedRoles: Set<String> = [
        "AXOutline", "AXTable", "AXRow", "AXCell", "AXTextArea", "AXTextField", "AXStaticText",
        "AXImage", "AXScrollBar", "AXMenu", "AXMenuItem", "AXHeading", "AXLink", "AXMenuBar",
    ]
    /// Controls whose children are irrelevant (their label is on the control itself).
    static let leafControlRoles: Set<String> = ["AXButton", "AXCheckBox", "AXRadioButton"]

    private static let nodeAttributes = [
        kAXRoleAttribute, kAXSubroleAttribute, kAXTitleAttribute, kAXDescriptionAttribute, kAXEnabledAttribute,
    ]

    static func scanWindow(
        _ window: AXUIElement,
        matcher: MicLabelMatcher,
        budget: ScanBudget
    ) -> LiveWindowScan {
        let started = Date()
        var truncated = false
        var unreadable = false

        struct Raw {
            var element: AXUIElement
            var node: AXNodeSnapshot
            var children: [Int] = []
        }
        var nodes: [Raw] = []
        var queue: [(index: Int, depth: Int)] = []
        var micCandidates: [(AXUIElement, MicReading)] = []
        var hintCandidates: [AXUIElement] = []

        func read(_ element: AXUIElement) -> AXNodeSnapshot {
            // An element whose role or label could not be read might have been the control that
            // disagrees with the ones we did read, so the window is reported as not fully read.
            let roleRead = AX.stringChecked(element, kAXRoleAttribute)
            if !roleRead.readable { unreadable = true }
            let role = roleRead.value ?? "AXUnknown"
            var node = AXNodeSnapshot(role: role)
            if TeamsInspector.controlRoles.contains(role) {
                let (values, ok) = AX.multipleChecked(element, nodeAttributes)
                if !ok { unreadable = true }
                node.title = values[2] as? String
                node.descriptionText = values[3] as? String
                node.isEnabled = values[4] as? Bool
                if let reading = matcher.reading(forLabel: node.label) {
                    micCandidates.append((element, reading))
                } else if let label = node.label, isCallEnd(label) {
                    hintCandidates.append(element)
                }
            }
            return node
        }

        let rootNode = read(window)
        nodes.append(Raw(element: window, node: rootNode))
        queue.append((0, 0))
        var head = 0
        while head < queue.count {
            let (index, depth) = queue[head]
            head += 1
            let role = nodes[index].node.role
            if index != 0, skippedRoles.contains(role) || leafControlRoles.contains(role) { continue }
            if depth >= budget.maxDepth { truncated = true; break }
            let children = AX.elementsChecked(nodes[index].element, kAXChildrenAttribute)
            // A list we could not read is not an empty list: it may have held the control that disagrees.
            if !children.complete { truncated = true }
            for child in children.items {
                if nodes.count >= budget.maxNodes || Date().timeIntervalSince(started) > budget.maxSeconds {
                    truncated = true
                    break
                }
                let childIndex = nodes.count
                nodes.append(Raw(element: child, node: read(child)))
                nodes[index].children.append(childIndex)
                queue.append((childIndex, depth + 1))
            }
            if truncated { break }
        }

        func assemble(_ index: Int) -> AXNodeSnapshot {
            var node = nodes[index].node
            node.children = nodes[index].children.map(assemble)
            return node
        }
        let snapshot = assemble(0)
        let inspection = TeamsInspector.inspect(snapshot, truncated: truncated || unreadable, matcher: matcher)

        // Keep a fast-path element only when exactly one mic control exists, so a re-read is unambiguous.
        let micElement = micCandidates.count == 1 ? micCandidates[0].0 : nil
        // Too many hint controls to re-check cheaply: skip the fast path rather than trust a stale set.
        let hintElements = hintCandidates.count <= 4 ? hintCandidates : []
        let fastPathUsable = hintCandidates.count <= 4

        let scan = WindowScan(
            id: AX.identifier(for: window),
            title: nil,
            frame: AX.frame(window),
            isMinimized: AX.bool(window, kAXMinimizedAttribute) ?? false,
            inspection: inspection
        )
        return LiveWindowScan(scan: scan, micElement: fastPathUsable ? micElement : nil, hintElements: hintElements)
    }

    static func isCallEnd(_ label: String) -> Bool {
        MicLabelMatcher.callEndLabels.contains(MicLabelMatcher.normalize(label))
    }

    /// Re-reads a previously found Leave/Hang up control. False if it is gone or no longer one.
    static func hintStillValid(_ element: AXUIElement) -> Bool {
        let values = AX.multiple(element, nodeAttributes)
        guard let role = values[0] as? String, TeamsInspector.controlRoles.contains(role) else { return false }
        let label = (values[3] as? String).flatMap { $0.isEmpty ? nil : $0 } ?? (values[2] as? String)
        return label.map(isCallEnd) ?? false
    }

    /// Re-reads a previously found mic control. Returns nil if the element is gone or no longer a mic label.
    static func fastRead(_ element: AXUIElement, matcher: MicLabelMatcher) -> (MicControl)? {
        let values = AX.multiple(element, nodeAttributes)
        guard let role = values[0] as? String, TeamsInspector.controlRoles.contains(role) else { return nil }
        let label = (values[3] as? String).flatMap { $0.isEmpty ? nil : $0 } ?? (values[2] as? String)
        guard let label, let reading = matcher.reading(forLabel: label) else { return nil }
        return MicControl(label: label, role: role, reading: reading, isEnabled: values[4] as? Bool)
    }
}
