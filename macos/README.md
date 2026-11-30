# MuteGlow

A native macOS menu-bar app that frames your Microsoft Teams call window with a red, click-through glow when its controls say **your microphone is muted**. It never clicks call controls, records audio or requests Screen Recording access. No account or network service is required.

## Install

1. Unzip `MuteGlow-1.0.0-macOS.zip`, drag `MuteGlow.app` to Applications, then open it. Requires macOS 13 or later and the new Teams desktop app (`com.microsoft.teams2`), not Teams in a browser. The release includes Intel and Apple silicon executables.
2. Select **Try Demo Mode (simulated)** to see the glow without Teams or an Accessibility grant. Move or resize the demo window, switch the simulated mic on and off, then close the window to resume normal monitoring.
3. For real calls, choose **Ask macOS for Access**. In **System Settings > Privacy & Security > Accessibility**, enable the installed MuteGlow app. If necessary, quit and reopen MuteGlow. Use its menu-bar icon for status, **Glow Enabled**, or **Quit MuteGlow**.

The bundle is signed locally (ad hoc), not Developer ID signed or notarized. If Gatekeeper blocks opening it, review the source or your organization's software policy before deciding whether to use Apple's **Privacy & Security > Open Anyway** option. You can also build from source. Replacing an ad-hoc build may require reauthorizing the new copy.

## What the glow means

MuteGlow reads the accessibility labels of button-like controls in Teams. It looks for an in-call **Leave / Hang up** control and an explicit mic action in the same window. **Unmute mic** means muted; **Mute mic** means unmuted. Chat notification, speaker and participant mute labels are not substitutes. MuteGlow asks Teams to expose its accessibility tree using `AXManualAccessibility`; it does not change call settings.

Only a genuine Teams process is read: before touching one, MuteGlow asks macOS to confirm it is signed by Microsoft's Apple Team ID (`UBF8T346G9`), so a look-alike app with Teams' bundle id is ignored and reported as *unknown (not verified)*. A pass is remembered for that process; a failure is re-checked about every 30 seconds, so Teams that was still launching or updating when first seen is picked up. The check is made on a process id (hardening, not a guarantee: it does not pin the app's identifier or the full certificate chain). Scans are time-limited and size-limited (at most 12 windows, about 4 seconds); a window or control it couldn't read in full, a window list it couldn't read, another call-looking window whose mic button can't be read, or two conflicting mic controls give *unknown*, never *muted* or *unmuted*. If the mic reads as muted but no usable window frame exists to draw on, the status is *unknown (glow unavailable)* rather than a claim of muted with nothing visible.

The app samples the mic control rather than listening to it. Updates can lag, especially when Teams rebuilds its toolbar; brief unknown readings are held for up to two seconds before the indicator is cleared. Hidden or minimized call windows aren't framed. A floating border can appear over a covering window or on another Space. Whether it appears over a full-screen Teams window or a different Space, and how it behaves across mixed displays, depends on macOS and hasn't been checked on a live call. Between full scans (every few seconds) the app cheaply re-reads the mic control and the in-call controls, so a newly appeared conflicting control can take up to about six seconds to show up; the glow itself follows window moves at about 20 Hz. The glow is excluded from screen sharing where macOS honours that, but don't rely on it.

**No glow is not proof you're unmuted.** Check the menu-bar status and Teams' own mic button. Hidden, untranslated or changed controls can mean *unknown* or *no call detected*. The app's own controls and synthetic AX fixtures were exercised during development; the user's actual mute and unmute transitions in a live Teams call have **not** been verified.

## Verify with Teams

After granting access, enter a call yourself. Compare the glow with the Teams mic button in both states; move, resize and minimize the window, then leave the meeting and check that the border clears. If the toolbar isn't detected, reveal it and check **Diagnostics > Copy Teams Call-Control Report**. The report stays local unless you choose to share it.

### Other languages

English Teams is the target. Custom mic-action labels can be set for specific UI variants, e.g. `defaults write io.github.dominicjohnson83.muteglow extraMutedLabels -array "Unmute my microphone"` and `defaults write io.github.dominicjohnson83.muteglow extraUnmutedLabels -array "Mute my microphone"`. Restart the app afterward. These extend only the mic matcher, not the English in-call control requirement (Hang up / Leave), so a non-English Teams is expected to show *unknown* or *no call* even with custom mic labels. At most 32 custom labels of up to 64 characters each are used.

## Build from source

On a Mac with Swift 5.9+ and the macOS SDK (Xcode 15+ recommended), clone the repository, then:

```sh
cd macos
swift test
./scripts/build-app.sh
open build/MuteGlow.app
```

`./scripts/package-release.sh` creates the app ZIP in `macos/dist`. Packaging uses system `codesign`, `iconutil`, `ditto`, and `zip`; no signing certificate or package dependencies are needed. The build script attempts a universal release, falling back to the current architecture if necessary.

`MuteGlowCore` contains classification, state stabilization and window geometry; `MuteGlowKit` handles Teams AX reads, timing and overlay windows; `MuteGlow` owns the native menu, setup and demo. `Tests/` contains the synthetic fixtures and AppKit lifecycle tests. For a terminal-only diagnostic use `build/MuteGlow.app/Contents/MacOS/MuteGlow --probe`; macOS may attribute that run's Accessibility permission to the launcher. Prefer the app's Diagnostics menu rather than granting Terminal access.
