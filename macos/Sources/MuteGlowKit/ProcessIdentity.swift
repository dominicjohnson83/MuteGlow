import Foundation
import Security

/// Checks that a running process is signed by who it claims to be, using the system's code-signing
/// checks. MuteGlow only reads the accessibility tree of a process that passes this.
public enum ProcessIdentity {
    /// Microsoft Corporation's Apple Developer Team ID, as on the signed Microsoft Teams app.
    public static let microsoftTeamID = "UBF8T346G9"

    /// Signed by a Developer ID certificate that belongs to Microsoft's team.
    public static let teamsRequirement =
        "anchor apple generic and certificate leaf[subject.OU] = \"\(microsoftTeamID)\""

    /// True when the live process `pid` currently satisfies the code requirement `requirement`.
    /// Any failure (no such process, unsigned, tampered, malformed requirement) is "no".
    public static func satisfies(pid: pid_t, requirement: String) -> Bool {
        guard pid > 0 else { return false }
        var code: SecCode?
        let attributes = [kSecGuestAttributePid: Int(pid)] as CFDictionary
        guard SecCodeCopyGuestWithAttributes(nil, attributes, SecCSFlags(rawValue: 0), &code) == errSecSuccess,
              let code
        else { return false }
        var parsed: SecRequirement?
        guard SecRequirementCreateWithString(requirement as CFString, SecCSFlags(rawValue: 0), &parsed) == errSecSuccess,
              let parsed
        else { return false }
        return SecCodeCheckValidity(code, SecCSFlags(rawValue: 0), parsed) == errSecSuccess
    }

    public static func isMicrosoftSigned(pid: pid_t) -> Bool {
        satisfies(pid: pid, requirement: teamsRequirement)
    }
}

/// Remembers per-process signature verdicts so the check is not repeated on every scan.
///
/// A pass is kept for the life of that process (same pid and launch date). A failure is *not*
/// permanent: Teams can be mid-launch or mid-update when it is first looked at, so a failed pid is
/// looked at again after `negativeRetry`. A process without a launch date can't be told apart from a
/// recycled pid, so its verdict is only reused briefly.
struct VerificationCache {
    struct Entry {
        var launched: Date?
        var ok: Bool
        var expires: Date?
    }

    var negativeRetry: TimeInterval = 30
    var unknownLaunchTTL: TimeInterval = 5
    private var entries: [pid_t: Entry] = [:]

    mutating func prune(keeping live: Set<pid_t>) {
        entries = entries.filter { live.contains($0.key) }
    }

    mutating func verdict(
        pid: pid_t, launched: Date?, now: Date = Date(), verify: (pid_t) -> Bool
    ) -> Bool {
        if let cached = entries[pid], cached.launched == launched,
            cached.expires.map({ $0 > now }) ?? true
        {
            return cached.ok
        }
        let ok = verify(pid)
        let expires: Date? =
            ok ? (launched == nil ? now.addingTimeInterval(unknownLaunchTTL) : nil)
            : now.addingTimeInterval(negativeRetry)
        entries[pid] = Entry(launched: launched, ok: ok, expires: expires)
        return ok
    }
}
