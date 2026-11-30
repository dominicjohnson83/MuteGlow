import CoreGraphics
import Foundation

/// A value-type copy of the parts of an accessibility element MuteGlow cares about.
/// The live reader produces these from `AXUIElement`s; tests construct them by hand.
public struct AXNodeSnapshot: Equatable, Sendable {
    public var role: String
    public var subrole: String?
    public var title: String?
    public var descriptionText: String?
    public var value: String?
    public var isEnabled: Bool?
    /// Frame in AX (top-left origin) screen coordinates, when known.
    public var frame: CGRect?
    public var children: [AXNodeSnapshot]

    public init(
        role: String,
        subrole: String? = nil,
        title: String? = nil,
        descriptionText: String? = nil,
        value: String? = nil,
        isEnabled: Bool? = nil,
        frame: CGRect? = nil,
        children: [AXNodeSnapshot] = []
    ) {
        self.role = role
        self.subrole = subrole
        self.title = title
        self.descriptionText = descriptionText
        self.value = value
        self.isEnabled = isEnabled
        self.frame = frame
        self.children = children
    }

    /// The accessible name: Chromium exposes it as AXDescription (and often AXTitle too).
    public var label: String? {
        for candidate in [descriptionText, title] {
            if let text = candidate?.trimmingCharacters(in: .whitespacesAndNewlines), !text.isEmpty {
                return text
            }
        }
        return nil
    }

    /// Depth-first traversal including `self`.
    public func forEachNode(_ body: (AXNodeSnapshot) -> Void) {
        body(self)
        for child in children { child.forEachNode(body) }
    }
}
