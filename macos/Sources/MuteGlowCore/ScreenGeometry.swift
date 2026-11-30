import CoreGraphics
import Foundation

/// Where and how a glow should be drawn. `frame` is in Cocoa (bottom-left origin) coordinates.
public struct GlowTarget: Equatable, Sendable {
    public var id: String
    public var frame: CGRect
    /// Optional badge text drawn on the glow, used to label demo mode unmistakably.
    public var badge: String?

    public init(id: String, frame: CGRect, badge: String? = nil) {
        self.id = id
        self.frame = frame
        self.badge = badge
    }
}

public enum ScreenGeometry {
    /// Converts an Accessibility frame (global, top-left origin, y grows downward from the top of the
    /// primary display) into Cocoa screen coordinates (bottom-left origin of the primary display).
    public static func cocoaRect(fromAX rect: CGRect, primaryScreenHeight: CGFloat) -> CGRect {
        CGRect(
            x: rect.origin.x,
            y: primaryScreenHeight - rect.origin.y - rect.size.height,
            width: rect.size.width,
            height: rect.size.height
        )
    }

    /// Rect grown by `margin` on every side: the overlay window that holds the glow.
    public static func overlayFrame(around windowFrame: CGRect, margin: CGFloat) -> CGRect {
        windowFrame.insetBy(dx: -margin, dy: -margin)
    }

    /// Ignores degenerate frames (hidden/zero-size/offscreen-placeholder windows).
    /// Also rejects absurdly large or far-off frames that a misbehaving window could report, which would
    /// otherwise size a huge overlay.
    public static func isUsable(_ rect: CGRect, minimumSide: CGFloat = 120) -> Bool {
        rect.width >= minimumSide && rect.height >= minimumSide
            && rect.width <= maxSide && rect.height <= maxSide
            && rect.width * rect.height <= maxArea
            && rect.origin.x.isFinite && rect.origin.y.isFinite
            && abs(rect.origin.x) <= maxOffset && abs(rect.origin.y) <= maxOffset
    }

    static let maxSide: CGFloat = 16_384
    static let maxArea: CGFloat = 40_000_000
    static let maxOffset: CGFloat = 1_000_000
}
