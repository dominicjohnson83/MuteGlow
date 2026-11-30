import AppKit
import Combine
import MuteGlowCore
import MuteGlowKit
import SwiftUI

@MainActor
final class DemoModel: ObservableObject {
    @Published var muted = true
}

/// The explicitly labelled, simulated "call window" used to see the glow without joining a meeting.
/// Nothing in this window reads Teams; it only exercises the overlay.
@MainActor
final class DemoWindowController: NSObject, NSWindowDelegate {
    static let title = "MuteGlow Demo — simulated, not Teams"

    let model = DemoModel()
    private(set) var window: NSWindow?
    private let engine: MuteGlowEngine
    private var observation: Any?
    var onClose: (() -> Void)?

    init(engine: MuteGlowEngine) {
        self.engine = engine
    }

    var isActive: Bool { window != nil }

    func show() {
        if let window {
            window.makeKeyAndOrderFront(nil)
            NSApp.activate(ignoringOtherApps: true)
            return
        }
        let host = NSHostingView(rootView: DemoView(model: model))
        let window = NSWindow(
            contentRect: CGRect(x: 0, y: 0, width: 640, height: 420),
            styleMask: [.titled, .closable, .miniaturizable, .resizable],
            backing: .buffered, defer: false)
        window.title = Self.title
        window.isReleasedWhenClosed = false
        window.contentView = host
        window.contentMinSize = CGSize(width: 420, height: 300)
        window.delegate = self
        window.center()
        self.window = window

        observation = model.objectWillChange.sink { [weak self] _ in
            DispatchQueue.main.async { self?.pushState() }
        }
        engine.startDemo(currentState())
        window.makeKeyAndOrderFront(nil)
        pushState()
        NSApp.activate(ignoringOtherApps: true)
    }

    func close() {
        window?.close()
    }

    private func currentState() -> DemoState {
        guard let window else { return DemoState(muted: model.muted, windowFrame: .zero, isVisible: false) }
        return DemoState(
            muted: model.muted, windowFrame: window.frame,
            isVisible: window.isVisible && !window.isMiniaturized)
    }

    private func pushState() { engine.updateDemo(currentState()) }

    // MARK: NSWindowDelegate

    func windowDidMove(_ notification: Notification) { pushState() }
    func windowDidResize(_ notification: Notification) { pushState() }
    func windowDidMiniaturize(_ notification: Notification) { pushState() }
    func windowDidDeminiaturize(_ notification: Notification) { pushState() }
    func windowDidChangeScreen(_ notification: Notification) { pushState() }

    func windowWillClose(_ notification: Notification) {
        window?.delegate = nil
        window = nil
        observation = nil
        engine.stopDemo()
        onClose?()
    }
}

private struct DemoView: View {
    @ObservedObject var model: DemoModel

    var body: some View {
        VStack(spacing: 18) {
            Label("DEMO / TEST MODE — SIMULATED", systemImage: "flask")
                .font(.headline)
                .foregroundStyle(.white)
                .padding(.horizontal, 14).padding(.vertical, 6)
                .background(Capsule().fill(Color.orange))
            Image(systemName: model.muted ? "mic.slash.fill" : "mic.fill")
                .font(.system(size: 54))
                .foregroundStyle(model.muted ? Color.red : Color.green)
            Text(model.muted ? "Simulated: you are on mute" : "Simulated: your mic is live")
                .font(.title2.weight(.semibold))
            Toggle("Simulate being on mute", isOn: $model.muted)
                .toggleStyle(.switch)
            Text("This window is a stand-in for a Teams call window so you can see the red glow without "
                 + "joining a meeting. It does not read Teams and is not evidence that Teams detection works. "
                 + "Move or resize it to watch the glow follow. Close it to leave demo mode.")
                .font(.callout)
                .foregroundStyle(.secondary)
                .multilineTextAlignment(.center)
                .frame(maxWidth: 480)
        }
        .padding(28)
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }
}
