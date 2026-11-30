// swift-tools-version: 5.9
import PackageDescription

let package = Package(
    name: "MuteGlow",
    platforms: [.macOS(.v13)],
    products: [
        .executable(name: "MuteGlow", targets: ["MuteGlow"]),
    ],
    targets: [
        // Pure, UI-free logic: label classification, status evaluation, debouncing, geometry.
        .target(name: "MuteGlowCore"),
        // AppKit / Accessibility: live AX reader, Teams monitor, overlay windows.
        .target(name: "MuteGlowKit", dependencies: ["MuteGlowCore"]),
        // Menu-bar app: status item, onboarding, demo mode.
        .executableTarget(name: "MuteGlow", dependencies: ["MuteGlowCore", "MuteGlowKit"]),
        .testTarget(name: "MuteGlowCoreTests", dependencies: ["MuteGlowCore"]),
        .testTarget(name: "MuteGlowKitTests", dependencies: ["MuteGlowKit", "MuteGlowCore"]),
    ]
)
