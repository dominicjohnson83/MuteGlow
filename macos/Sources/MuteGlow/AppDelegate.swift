import AppKit
import MuteGlowCore
import MuteGlowKit
import ServiceManagement

@MainActor
final class AppDelegate: NSObject, NSApplicationDelegate, NSMenuDelegate {
    private let preferences = Preferences.shared
    private lazy var engine = MuteGlowEngine(preferences: preferences)
    private lazy var demo = DemoWindowController(engine: engine)
    private let onboarding = OnboardingWindowController()
    private var statusItem: NSStatusItem!
    private let menu = NSMenu()
    private let startInDemo: Bool
    private var diagnosticsBusy = false
    init(startInDemo: Bool) {
        self.startInDemo = startInDemo
        super.init()
    }

    nonisolated static var versionString: String {
        Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "dev"
    }

    func applicationDidFinishLaunching(_ notification: Notification) {
        statusItem = NSStatusBar.system.statusItem(withLength: NSStatusItem.variableLength)
        menu.delegate = self
        statusItem.menu = menu

        engine.onChange = { [weak self] in self?.refreshStatusItem() }
        onboarding.onTryDemo = { [weak self] in self?.demo.show() }
        demo.onClose = { [weak self] in self?.refreshStatusItem() }
        refreshStatusItem()
        engine.start()

        if startInDemo {
            demo.show()
        } else if !preferences.onboardingDone || !engine.accessibilityTrusted {
            // Never prompts by itself: the onboarding window explains first and the user clicks to ask.
            onboarding.show()
            preferences.onboardingDone = true
        }
    }

    func applicationWillTerminate(_ notification: Notification) {
        engine.stop()
    }

    // MARK: Status item

    private func refreshStatusItem() {
        let presentation = StatusPresentation.make(for: engine.status)
        guard let button = statusItem.button else { return }
        button.image = Self.icon(for: presentation.icon)
        button.imagePosition = .imageLeading
        button.title = presentation.icon == .demo ? " DEMO" : ""
        button.toolTip = presentation.headline + (presentation.detail.map { "\n" + $0 } ?? "")
        button.setAccessibilityLabel("MuteGlow: " + presentation.headline)
    }

    private static func icon(for icon: StatusIcon) -> NSImage? {
        func symbol(_ name: String, _ description: String, color: NSColor? = nil) -> NSImage? {
            guard let base = NSImage(systemSymbolName: name, accessibilityDescription: description) else { return nil }
            if let color {
                let configured = base.withSymbolConfiguration(.init(paletteColors: [color]))
                configured?.isTemplate = false
                return configured
            }
            base.isTemplate = true
            return base
        }
        switch icon {
        case .muted: return symbol("mic.slash.fill", "On mute", color: .systemRed)
        case .live: return symbol("mic.fill", "Mic live")
        case .unknown: return symbol("questionmark.circle", "Mic state unknown")
        case .attention: return symbol("exclamationmark.triangle.fill", "Accessibility access needed", color: .systemOrange)
        case .off: return symbol("mic.slash", "Inactive")
        case .demo: return symbol("flask.fill", "Demo mode", color: .systemOrange)
        }
    }

    // MARK: Menu

    func menuNeedsUpdate(_ menu: NSMenu) {
        menu.removeAllItems()
        let presentation = StatusPresentation.make(for: engine.status)

        let headline = NSMenuItem(title: presentation.headline, action: nil, keyEquivalent: "")
        headline.isEnabled = false
        headline.attributedTitle = NSAttributedString(
            string: presentation.headline, attributes: [.font: NSFont.menuFont(ofSize: 0).bold()])
        menu.addItem(headline)
        if let detail = presentation.detail {
            for line in Self.wrap(detail, width: 52) { menu.addItem(Self.note(line)) }
        }
        if let language = Locale.preferredLanguages.first, !language.hasPrefix("en") {
            menu.addItem(Self.note("Mac language isn't English: if Teams is too, see README › Other languages."))
        }
        menu.addItem(.separator())

        let enabled = NSMenuItem(title: "Glow Enabled", action: #selector(toggleEnabled), keyEquivalent: "")
        enabled.state = engine.isEnabled ? .on : .off
        enabled.target = self
        menu.addItem(enabled)

        if engine.accessibilityTrusted {
            menu.addItem(Self.note("Accessibility access: granted ✓"))
        } else {
            let grant = NSMenuItem(title: "Grant Accessibility Access…", action: #selector(grantAccess), keyEquivalent: "")
            grant.target = self
            menu.addItem(grant)
            let open = NSMenuItem(title: "Open Accessibility Settings…", action: #selector(openSettings), keyEquivalent: "")
            open.target = self
            menu.addItem(open)
        }
        menu.addItem(.separator())

        let demoItem = NSMenuItem(title: "Demo / Test Mode (simulated)…", action: #selector(toggleDemo), keyEquivalent: "")
        demoItem.state = demo.isActive ? .on : .off
        demoItem.target = self
        menu.addItem(demoItem)

        let diagnostics = NSMenu()
        let copy = NSMenuItem(title: "Copy Teams Call-Control Report", action: #selector(copyDiagnostics), keyEquivalent: "")
        copy.target = self
        diagnostics.addItem(copy)
        let guide = NSMenuItem(title: "Show Setup Guide…", action: #selector(showGuide), keyEquivalent: "")
        guide.target = self
        diagnostics.addItem(guide)
        let diagnosticsItem = NSMenuItem(title: "Diagnostics", action: nil, keyEquivalent: "")
        diagnosticsItem.submenu = diagnostics
        menu.addItem(diagnosticsItem)

        let login = NSMenuItem(title: "Launch at Login", action: #selector(toggleLogin), keyEquivalent: "")
        login.state = SMAppService.mainApp.status == .enabled ? .on : .off
        login.target = self
        menu.addItem(login)
        menu.addItem(.separator())

        let about = NSMenuItem(title: "About MuteGlow", action: #selector(showAbout), keyEquivalent: "")
        about.target = self
        menu.addItem(about)
        let quit = NSMenuItem(title: "Quit MuteGlow", action: #selector(quitApp), keyEquivalent: "q")
        quit.target = self
        menu.addItem(quit)
    }

    private static func note(_ text: String) -> NSMenuItem {
        let item = NSMenuItem(title: text, action: nil, keyEquivalent: "")
        item.isEnabled = false
        return item
    }

    private static func wrap(_ text: String, width: Int) -> [String] {
        var lines: [String] = []
        var current = ""
        for word in text.split(separator: " ") {
            if !current.isEmpty, current.count + word.count + 1 > width {
                lines.append(current)
                current = String(word)
            } else {
                current += (current.isEmpty ? "" : " ") + word
            }
        }
        if !current.isEmpty { lines.append(current) }
        return lines
    }

    // MARK: Actions

    @objc private func toggleEnabled() {
        engine.isEnabled.toggle()
    }

    @objc private func grantAccess() {
        AXAccess.requestTrustPrompt()
    }

    @objc private func openSettings() {
        AXAccess.openSystemSettings()
    }

    @objc private func toggleDemo() {
        if demo.isActive { demo.close() } else { demo.show() }
    }

    @objc private func showGuide() {
        onboarding.show()
    }

    @objc private func copyDiagnostics() {
        guard !diagnosticsBusy else { return }
        let trusted = engine.accessibilityTrusted
        guard trusted else {
            presentDiagnostics(scan: nil)
            return
        }
        // The scan can take seconds when Teams is busy: never hold up the menu bar for it.
        diagnosticsBusy = true
        engine.diagnosticScan { [weak self] scan in
            MainActor.assumeIsolated {
                self?.diagnosticsBusy = false
                self?.presentDiagnostics(scan: scan)
            }
        }
    }

    private func presentDiagnostics(scan: TeamsScan?) {
        let report = Diagnostics.report(
            trusted: engine.accessibilityTrusted, scan: scan, status: engine.status,
            appVersion: Self.versionString)
        NSPasteboard.general.clearContents()
        NSPasteboard.general.setString(report, forType: .string)
        let alert = NSAlert()
        alert.messageText = "Report copied to the clipboard"
        alert.informativeText =
            "It lists only meeting-control labels (like “Mute mic”), never chat or meeting content.\n\n" + report
        alert.addButton(withTitle: "OK")
        NSApp.activate(ignoringOtherApps: true)
        alert.runModal()
    }

    @objc private func toggleLogin() {
        let service = SMAppService.mainApp
        do {
            if service.status == .enabled { try service.unregister() } else { try service.register() }
        } catch {
            let alert = NSAlert(error: error)
            alert.messageText = "Couldn't change Launch at Login"
            alert.informativeText = "Move MuteGlow.app to /Applications and try again.\n\n\(error.localizedDescription)"
            NSApp.activate(ignoringOtherApps: true)
            alert.runModal()
        }
    }

    @objc private func showAbout() {
        NSApp.activate(ignoringOtherApps: true)
        NSApp.orderFrontStandardAboutPanel(options: [
            .applicationName: "MuteGlow",
            .applicationVersion: Self.versionString,
            .credits: NSAttributedString(
                string: "A red glow around your Microsoft Teams call window while you're on mute.\n"
                    + "Reads Teams' Mute/Unmute mic button via Accessibility. Never records audio, "
                    + "never touches call controls."),
        ])
    }

    @objc private func quitApp() {
        NSApp.terminate(nil)
    }
}

private extension NSFont {
    func bold() -> NSFont {
        NSFontManager.shared.convert(self, toHaveTrait: .boldFontMask)
    }
}
