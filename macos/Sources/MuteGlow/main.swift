import AppKit

let arguments = CommandLine.arguments

if arguments.contains("--probe") {
    exit(Probe.run())
}

if arguments.contains("--version") {
    print("MuteGlow \(AppDelegate.versionString)")
    exit(0)
}

let application = NSApplication.shared
application.setActivationPolicy(.accessory)
let delegate = MainActor.assumeIsolated { AppDelegate(startInDemo: arguments.contains("--demo")) }
application.delegate = delegate
application.run()
