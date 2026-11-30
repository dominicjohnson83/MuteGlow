import AppKit
import MuteGlowCore
import QuartzCore

/// Visual constants for the glow.
public enum GlowStyle {
    /// Extra room around the call window that holds the soft outer glow.
    public static let margin: CGFloat = 40
    public static let lineWidth: CGFloat = 4
    public static let color = NSColor(srgbRed: 1.0, green: 0.12, blue: 0.14, alpha: 1.0)

    public static var cornerRadius: CGFloat {
        if #available(macOS 26, *) { return 18 }
        return 10
    }
}

/// Borderless, transparent, click-through window that hosts the glow. It never takes focus.
final class GlowWindow: NSWindow {
    init(frame: CGRect) {
        super.init(contentRect: frame, styleMask: [.borderless], backing: .buffered, defer: false)
        isReleasedWhenClosed = false
        isOpaque = false
        backgroundColor = .clear
        hasShadow = false
        ignoresMouseEvents = true
        level = .floating
        collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .stationary, .ignoresCycle, .transient]
        // Best effort: asks the window server to leave this window out of captures/shares. Recent macOS
        // versions may ignore this for ScreenCaptureKit-based capture.
        sharingType = .none
        setAccessibilityElement(false)
    }

    override var canBecomeKey: Bool { false }
    override var canBecomeMain: Bool { false }

    /// Overlay frames may legitimately extend past a display edge or across displays.
    override func constrainFrameRect(_ frameRect: NSRect, to screen: NSScreen?) -> NSRect { frameRect }
}

/// Layer-backed view drawing two red strokes with soft red shadows around the framed window.
final class GlowView: NSView {
    private let container = CALayer()
    private let halo = CAShapeLayer()
    private let ring = CAShapeLayer()
    private let badgeLabel = NSTextField(labelWithString: "")
    private let badgeBackground = NSView()

    var badge: String? {
        didSet { updateBadge() }
    }

    override init(frame frameRect: NSRect) {
        super.init(frame: frameRect)
        wantsLayer = true
        layer?.masksToBounds = false
        container.masksToBounds = false
        layer?.addSublayer(container)

        let cg = GlowStyle.color.cgColor
        for (layer, width, radius, opacity) in [
            (halo, GlowStyle.lineWidth * 2.5, CGFloat(30), Float(0.9)),
            (ring, GlowStyle.lineWidth, CGFloat(10), Float(1.0)),
        ] {
            layer.fillColor = nil
            layer.strokeColor = cg
            layer.lineWidth = width
            layer.shadowColor = cg
            layer.shadowOpacity = opacity
            layer.shadowRadius = radius
            layer.shadowOffset = .zero
            container.addSublayer(layer)
        }
        halo.opacity = 0.55

        badgeBackground.wantsLayer = true
        badgeBackground.layer?.backgroundColor = GlowStyle.color.cgColor
        badgeBackground.layer?.cornerRadius = 9
        badgeLabel.font = .systemFont(ofSize: 11, weight: .bold)
        badgeLabel.textColor = .white
        badgeLabel.isBezeled = false
        badgeLabel.drawsBackground = false
        badgeBackground.addSubview(badgeLabel)
        addSubview(badgeBackground)
        badgeBackground.isHidden = true
    }

    required init?(coder: NSCoder) { fatalError("not supported") }

    override var isFlipped: Bool { false }

    override func layout() {
        super.layout()
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        container.frame = bounds
        let windowRect = bounds.insetBy(dx: GlowStyle.margin, dy: GlowStyle.margin)
        let radius = GlowStyle.cornerRadius
        let path = CGPath(roundedRect: windowRect, cornerWidth: radius, cornerHeight: radius, transform: nil)
        halo.frame = bounds
        ring.frame = bounds
        halo.path = path
        ring.path = path
        CATransaction.commit()
        layoutBadge()
    }

    private func updateBadge() {
        badgeLabel.stringValue = badge ?? ""
        badgeBackground.isHidden = (badge == nil)
        layoutBadge()
    }

    private func layoutBadge() {
        guard badge != nil else { return }
        badgeLabel.sizeToFit()
        let size = CGSize(width: badgeLabel.frame.width + 20, height: 18)
        let origin = CGPoint(x: bounds.midX - size.width / 2, y: bounds.maxY - GlowStyle.margin + 8)
        badgeBackground.frame = CGRect(origin: origin, size: size)
        badgeLabel.frame.origin = CGPoint(x: 10, y: (size.height - badgeLabel.frame.height) / 2)
    }

    func setBreathing(_ enabled: Bool) {
        let key = "breathing"
        container.removeAnimation(forKey: key)
        guard enabled, !NSWorkspace.shared.accessibilityDisplayShouldReduceMotion else { return }
        let animation = CABasicAnimation(keyPath: "opacity")
        animation.fromValue = 0.72
        animation.toValue = 1.0
        animation.duration = 1.4
        animation.autoreverses = true
        animation.repeatCount = .infinity
        animation.timingFunction = CAMediaTimingFunction(name: .easeInEaseOut)
        container.add(animation, forKey: key)
    }

    var isBreathing: Bool { container.animation(forKey: "breathing") != nil }
}

/// Creates, moves and removes one glow window per target. Main-thread only.
@MainActor
public final class OverlayController {
    /// Turn off fades and breathing (used by tests and Reduce Motion-like contexts).
    public var animationsEnabled: Bool

    private var windows: [String: GlowWindow] = [:]
    private var retiring: [ObjectIdentifier: GlowWindow] = [:]
    private var windowFrames: [String: CGRect] = [:]

    public init(animationsEnabled: Bool = true) {
        self.animationsEnabled = animationsEnabled
    }

    public var activeIDs: Set<String> { Set(windows.keys) }
    public var retiringCount: Int { retiring.count }

    /// Reconciles windows with `targets`: creates new ones, repositions existing ones, removes the rest.
    public func apply(_ targets: [GlowTarget]) {
        let wanted = Set(targets.map(\.id))
        for id in windows.keys where !wanted.contains(id) { remove(id) }
        for target in targets {
            windowFrames[target.id] = target.frame
            if let existing = windows[target.id] {
                position(existing, around: target.frame)
                (existing.contentView as? GlowView)?.badge = target.badge
            } else {
                show(target)
            }
        }
    }

    /// Moves existing glows without changing which ones exist. `nil` hides (removes) that glow.
    public func updateFrames(_ frames: [String: CGRect?]) {
        for (id, frame) in frames {
            guard windows[id] != nil else { continue }
            if let frame, ScreenGeometry.isUsable(frame) {
                windowFrames[id] = frame
                if let window = windows[id] { position(window, around: frame) }
            } else {
                remove(id)
            }
        }
    }

    public func removeAll() {
        for id in Array(windows.keys) { remove(id) }
    }

    /// Frame of the overlay window for `id` (the target frame inflated by `GlowStyle.margin`).
    public func overlayFrame(for id: String) -> CGRect? { windows[id]?.frame }
    public func window(for id: String) -> NSWindow? { windows[id] }

    // MARK: - Private

    private func show(_ target: GlowTarget) {
        let frame = ScreenGeometry.overlayFrame(around: target.frame, margin: GlowStyle.margin)
        let window = GlowWindow(frame: frame)
        let view = GlowView(frame: CGRect(origin: .zero, size: frame.size))
        view.autoresizingMask = [.width, .height]
        view.badge = target.badge
        window.contentView = view
        windows[target.id] = window
        view.setBreathing(animationsEnabled)
        if animationsEnabled {
            window.alphaValue = 0
            window.orderFrontRegardless()
            NSAnimationContext.runAnimationGroup { context in
                context.duration = 0.2
                window.animator().alphaValue = 1
            }
        } else {
            window.alphaValue = 1
            window.orderFrontRegardless()
        }
    }

    private func position(_ window: GlowWindow, around frame: CGRect) {
        let target = ScreenGeometry.overlayFrame(around: frame, margin: GlowStyle.margin)
        if window.frame != target { window.setFrame(target, display: true) }
    }

    private func remove(_ id: String) {
        guard let window = windows.removeValue(forKey: id) else { return }
        windowFrames[id] = nil
        guard animationsEnabled else {
            window.orderOut(nil)
            window.close()
            return
        }
        let key = ObjectIdentifier(window)
        retiring[key] = window
        NSAnimationContext.runAnimationGroup { context in
            context.duration = 0.2
            window.animator().alphaValue = 0
        }
        // Don't depend on the animation's completion callback to release the window.
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.3) { [weak self] in
            MainActor.assumeIsolated {
                guard let self, self.retiring[key] != nil else { return }
                window.orderOut(nil)
                window.close()
                self.retiring[key] = nil
            }
        }
    }
}
