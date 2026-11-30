import AppKit
import Foundation
import MuteGlowCore
import MuteGlowKit

/// `MuteGlow --probe`: one-shot, read-only scan printed to stdout. Needs the *terminal* (the process
/// that launched it) to have Accessibility access; the app itself is not involved.
enum Probe {
    static func run() -> Int32 {
        let trusted = AXAccess.isTrusted
        print("MuteGlow --probe (read-only; prints meeting-control labels only)")
        guard trusted else {
            print("Accessibility trusted: no — this process has not been granted Accessibility access.")
            print("Grant it in System Settings › Privacy & Security › Accessibility, then re-run.")
            return 2
        }
        let monitor = TeamsMonitor()
        monitor.matcher = Preferences.shared.matcher
        let started = Date()
        let scan = monitor.scanOnce()
        let elapsed = Date().timeIntervalSince(started)
        let evaluation = StatusEvaluator.evaluate(scan)
        print(Diagnostics.report(trusted: true, scan: scan, status: evaluation.status, appVersion: "probe"))
        print(String(format: "Scan time: %.2f s", elapsed))
        return 0
    }
}
