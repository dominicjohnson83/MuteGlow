# MuteGlow

**A red glow around your Microsoft Teams call window whenever your microphone is muted**, so you notice *before* anyone says "you're on mute".

![MuteGlow demo: a simulated Teams-style window with a red glow](docs/macos-demo-render.png)

*Above: an offscreen render of the macOS demo mode (a stand-in window with a simulated glow). It is not a screenshot of Microsoft Teams.*

| Platform | Folder | Technology | Download |
| --- | --- | --- | --- |
| macOS 13+ (Apple silicon and Intel) | [`macos/`](macos) | Swift, AppKit, Accessibility API | `MuteGlow-<version>-macOS.zip` |
| Windows 10 (2004+) and Windows 11, x64 and ARM64 | [`windows/`](windows) | C#/.NET 10, WinForms + Win32, UI Automation | `MuteGlow-<version>-win-x64.zip`, `MuteGlow-<version>-win-arm64.zip` |

Downloads are on the [Releases](../../releases) page.

> **Honest status:** the detection logic, window lifecycle and overlay are covered by automated tests, and both apps have a clearly labelled **demo mode** so you can see the glow without a meeting. **Detection against a live Teams call has not been verified on either platform yet.** The Windows and macOS apps read Teams' own Mute/Unmute button through the operating system's accessibility API; if Teams doesn't expose it (or changes its UI), MuteGlow shows *unknown* rather than guessing. No software can honestly promise "never again", only that it makes being unknowingly muted much less likely.

## What it does

- Watches the Microsoft Teams desktop app for an active call and reads whether **your own microphone** is muted, from Teams' Mute / Unmute mic button.
- Draws a soft red glow around the call window while you're muted. The glow is click-through, never takes focus, follows the window when it moves, resizes, minimizes or changes monitor, and disappears when you unmute or leave.
- Lives in the menu bar (macOS) or notification area (Windows) with status, enable/disable, demo mode and quit.
- Treats **muted**, **unmuted** and **unknown** as distinct states. Audio is never analysed: silence is not "muted".
- Never presses call controls. It cannot unmute you, join calls, or send messages.

## Privacy

- No audio capture and no screen capture. No Screen Recording permission on macOS.
- No network access, accounts or telemetry.
- It reads control names and window positions from Teams through accessibility APIs. Names are examined in memory and discarded; only meeting-control labels (like "Mute mic") are ever kept, and only in the diagnostics report you choose to copy. Chat, people and meeting content are never stored, logged or sent anywhere. Because a window is read in full to find its controls, other text in it passes through memory transiently.
- Settings are a small local file (Windows: `%APPDATA%\MuteGlow\settings.json`) or the macOS preferences domain. Launch-at-sign-in is off by default and is a per-user opt-in.

## Install

### macOS

1. Download and unzip `MuteGlow-<version>-macOS.zip`, then drag `MuteGlow.app` to Applications.
2. The app is **ad-hoc signed, not notarized** (there is no paid Apple developer certificate). On first launch, **right-click > Open**, or use *System Settings > Privacy & Security > Open Anyway*. Don't disable Gatekeeper.
3. MuteGlow asks for **Accessibility** access in the normal way, via the menu-bar item. Approve it in *System Settings > Privacy & Security > Accessibility*. It never changes that setting for you.
4. Choose **Demo / Test Mode** from the menu to see the glow without a meeting.

Details: [`macos/README.md`](macos/README.md).

### Windows

1. Download the zip that matches your PC (x64 for Intel/AMD, arm64 for Snapdragon-class PCs), verify the SHA-256 in the release notes, and extract it.
2. Run `MuteGlow.exe`. It is **not code-signed**, so SmartScreen may warn: use **More info > Run anyway** only if the download is from this repository's release and the checksum matches.
3. Find the icon in the notification area (maybe under the **^** overflow arrow). Right-click for **Demo / Test Mode (simulated)**.

No installer, runtime or administrator rights are needed. Details: [`windows/README.md`](windows/README.md).

**Do I need Windows 11?** No. Windows 10 version 2004 (build 19041) or later works, and so does Windows 11. You don't need Windows to *build* it either, since the .NET SDK cross-compiles from macOS or Linux.

## How it decides

Only Teams' own microphone control counts. **Unmute mic** means you're muted; **Mute mic** means you're live; the window must also show a Hang up/Leave control, so a stray button doesn't start a glow. Conflicting, unreadable, truncated or too-slow-to-read controls give *unknown*, never a glow or an all-clear. Chat-notification mute, speaker mute and other participants' icons are ignored. If the glow itself can't be drawn, the status is *unknown* rather than a muted claim with no glow. On macOS a muted call whose window can't be located is also *unknown*; on Windows a muted call in a minimized window or one on another virtual desktop stays *muted* and the tray explains there is no window to frame. A second window that looks like a call but whose mic button can't be read makes the status *unknown* even when another window reads fine, and so does a muted call window whose position can't be read. A call window with an implausible size (under 120 px a side, or absurdly large: over 16,384 px a side or 40 megapixels) is skipped rather than framed: another window that can be framed still gets its glow, and if none can, the status is *unknown (glow unavailable)*.

**English Teams only, for now.** The Hang up/Leave requirement is matched in English, so a non-English Teams is expected to show *unknown* or *no call*. Extra labels can be added for the *mic* control (see each platform's README), but that alone doesn't satisfy the English call-end requirement.

## Limitations

- **Live Teams detection is unverified** (see above). Unknown states are shown as such.
- New Teams is the target on both platforms. Windows classic Teams is best-effort. The Teams web app and other conferencing apps are out of scope.
- Teams must expose its accessibility tree. On Windows it might only do so with certain settings; on macOS, Accessibility permission is required.
- Glow cannot be shown over some exclusive full-screen apps or secure desktops. On macOS it is a floating window that may not appear over a full-screen app on another Space; this is unverified without a live test.
- A very large or slow Teams window can exceed the scan budget, which shows *unknown* (a visible-but-safe failure). How often a real Teams window does this hasn't been measured.
- After a new conflicting control appears, the *conflict* can take a few seconds to show while the monitor is between full scans; the glow itself follows window movement at about 20 Hz.
- Builds are not notarized/code-signed: you will see a one-time Gatekeeper or SmartScreen prompt.
- ARM64 Windows build is cross-compiled and not run in CI.
- Release builds aren't byte-for-byte reproducible and dependencies/toolchains float to the latest compatible version, so verify the SHA-256 and prefer building from source if that matters to you.

## Build from source

```bash
# macOS (Swift 5.9+, Xcode command line tools)
cd macos && swift test && ./scripts/package-release.sh      # zip in macos/dist

# Windows app (any OS with the .NET 10 SDK; tests of Win32 parts need Windows)
cd windows && dotnet test tests/MuteGlow.Core.Tests -c Release && ./scripts/package-release.sh   # zips in windows/dist
```

CI builds and tests both platforms on every push ([`.github/workflows/ci.yml`](.github/workflows/ci.yml)).

## Security

MuteGlow uses least privilege: no elevation, no network, no audio/screen capture, bounded and time-limited scans. It reads only Teams: on macOS the process must be signed by Microsoft's Apple Team ID (checked with the system's code-signing APIs); on Windows the executable must sit in a known Teams install path (a path check, not a signature check, so it can't defend against code that can already write there). Releases are unsigned or ad-hoc signed, so verify checksums. See [SECURITY.md](SECURITY.md) to report an issue privately. This is a best-effort review, not a guarantee.

## Licence

[MIT](LICENSE). The source in this repository did not specify another licence.
