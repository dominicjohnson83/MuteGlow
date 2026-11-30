import AppKit
import MuteGlowKit
import SwiftUI

@MainActor
final class OnboardingModel: ObservableObject {
    @Published var trusted = AXAccess.isTrusted
    private var timer: Timer?

    func startPolling() {
        timer?.invalidate()
        timer = Timer.scheduledTimer(withTimeInterval: 1.0, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated { self?.trusted = AXAccess.isTrusted }
        }
    }

    func stopPolling() {
        timer?.invalidate()
        timer = nil
    }
}

@MainActor
final class OnboardingWindowController: NSObject, NSWindowDelegate {
    private var window: NSWindow?
    private let model = OnboardingModel()
    var onTryDemo: (() -> Void)?

    func show() {
        if let window {
            window.makeKeyAndOrderFront(nil)
            NSApp.activate(ignoringOtherApps: true)
            return
        }
        let view = OnboardingView(
            model: model,
            requestAccess: { AXAccess.requestTrustPrompt() },
            openSettings: { AXAccess.openSystemSettings() },
            tryDemo: { [weak self] in self?.onTryDemo?() })
        let window = NSWindow(
            contentRect: CGRect(x: 0, y: 0, width: 520, height: 560),
            styleMask: [.titled, .closable], backing: .buffered, defer: false)
        window.title = "Welcome to MuteGlow"
        window.isReleasedWhenClosed = false
        window.contentView = NSHostingView(rootView: view)
        window.delegate = self
        window.center()
        self.window = window
        model.trusted = AXAccess.isTrusted
        model.startPolling()
        window.makeKeyAndOrderFront(nil)
        NSApp.activate(ignoringOtherApps: true)
    }

    func windowWillClose(_ notification: Notification) {
        model.stopPolling()
        window?.delegate = nil
        window = nil
    }
}

private struct OnboardingView: View {
    @ObservedObject var model: OnboardingModel
    var requestAccess: () -> Void
    var openSettings: () -> Void
    var tryDemo: () -> Void

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            HStack(spacing: 12) {
                Image(systemName: "mic.slash.fill").font(.system(size: 34)).foregroundStyle(.red)
                VStack(alignment: .leading) {
                    Text("MuteGlow").font(.title.bold())
                    Text("A red glow around your Teams call window while you're on mute.")
                        .foregroundStyle(.secondary)
                }
            }

            GroupBox {
                VStack(alignment: .leading, spacing: 10) {
                    HStack {
                        Image(systemName: model.trusted ? "checkmark.circle.fill" : "exclamationmark.triangle.fill")
                            .foregroundStyle(model.trusted ? Color.green : Color.orange)
                        Text(model.trusted ? "Accessibility access is on" : "Step 1 — allow Accessibility access")
                            .font(.headline)
                    }
                    Text("MuteGlow reads the label of Teams' Mute/Unmute mic button through macOS Accessibility. "
                         + "macOS only lets you grant this yourself:")
                        .fixedSize(horizontal: false, vertical: true)
                    if !model.trusted {
                        Text("1. Click “Ask macOS for Access” and choose Open System Settings.\n"
                             + "2. Turn on MuteGlow under Privacy & Security → Accessibility.\n"
                             + "3. Come back here — this page updates by itself.")
                            .fixedSize(horizontal: false, vertical: true)
                        HStack {
                            Button("Ask macOS for Access…") { requestAccess() }
                                .keyboardShortcut(.defaultAction)
                            Button("Open Accessibility Settings") { openSettings() }
                        }
                    }
                }
                .frame(maxWidth: .infinity, alignment: .leading)
                .padding(6)
            }

            GroupBox {
                VStack(alignment: .leading, spacing: 6) {
                    Label("Never records audio — it does not use your microphone.", systemImage: "checkmark")
                    Label("No Screen Recording permission needed.", systemImage: "checkmark")
                    Label("Never clicks, unmutes or changes anything in Teams.", systemImage: "checkmark")
                    Label("Shows “unknown” rather than guessing when Teams' UI isn't readable.", systemImage: "checkmark")
                }
                .frame(maxWidth: .infinity, alignment: .leading)
                .padding(6)
            }

            Text("To make Teams' call controls readable, MuteGlow sets the standard “AXManualAccessibility” "
                 + "switch on Teams (the same one screen readers use). Quit MuteGlow and restart Teams to undo it.")
                .font(.footnote)
                .foregroundStyle(.secondary)
                .fixedSize(horizontal: false, vertical: true)

            Spacer(minLength: 0)
            HStack {
                Button("Try Demo Mode (simulated)") { tryDemo() }
                Spacer()
                Text("MuteGlow lives in your menu bar.").font(.footnote).foregroundStyle(.secondary)
            }
        }
        .padding(24)
        .frame(width: 520, height: 560)
    }
}
