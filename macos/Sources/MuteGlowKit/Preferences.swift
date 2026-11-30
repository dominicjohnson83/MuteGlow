import Foundation
import MuteGlowCore

/// User preferences, stored in UserDefaults.
public final class Preferences {
    public static let shared = Preferences(defaults: .standard)

    private let defaults: UserDefaults
    private enum Key {
        static let glowEnabled = "glowEnabled"
        static let onboardingDone = "onboardingDone"
        static let extraMutedLabels = "extraMutedLabels"
        static let extraUnmutedLabels = "extraUnmutedLabels"
    }

    public init(defaults: UserDefaults) {
        self.defaults = defaults
    }

    public var glowEnabled: Bool {
        get { defaults.object(forKey: Key.glowEnabled) as? Bool ?? true }
        set { defaults.set(newValue, forKey: Key.glowEnabled) }
    }

    public var onboardingDone: Bool {
        get { defaults.bool(forKey: Key.onboardingDone) }
        set { defaults.set(newValue, forKey: Key.onboardingDone) }
    }

    /// Extra labels for non-English Teams UIs. Set with:
    /// `defaults write io.github.dominicjohnson83.muteglow extraMutedLabels -array "Réactiver le micro"`
    public var extraMutedLabels: [String] { defaults.stringArray(forKey: Key.extraMutedLabels) ?? [] }
    public var extraUnmutedLabels: [String] { defaults.stringArray(forKey: Key.extraUnmutedLabels) ?? [] }

    public var matcher: MicLabelMatcher {
        MicLabelMatcher(extraMutedLabels: extraMutedLabels, extraUnmutedLabels: extraUnmutedLabels)
    }
}
