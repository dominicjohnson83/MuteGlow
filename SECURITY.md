# Security policy

MuteGlow reads control names and window positions of Microsoft Teams through the platform accessibility APIs (macOS Accessibility, Windows UI Automation). It does not capture audio or the screen, does not use the network and does not click or change Teams controls.

## Reporting a vulnerability

Please use GitHub's **private vulnerability reporting** (Security tab > Report a vulnerability) for this repository rather than a public issue. Include the platform, version, steps to reproduce and impact.

## Supported versions

Only the latest release receives fixes.

## Verifying downloads

Release assets are not notarized or Authenticode-signed. Compare the SHA-256 of what you downloaded with the checksums in the release notes, or build from source.

## Scope notes

A clean review is not a guarantee. MuteGlow only reads processes it recognises as Microsoft Teams: on macOS it requires Microsoft's Apple Team ID signature; on Windows it checks the executable's install path (a path check, not a signature check). It cannot protect against an attacker who already controls your user account or can write to protected install locations.

Known residual risks: a deliberately hostile or very slow accessibility provider inside Teams itself can still consume CPU in Teams' own process (MuteGlow's scans are time-limited and fail to *unknown*); a second program can occupy MuteGlow's single-instance lock name and stop it starting on Windows; release builds are not reproducible and CI toolchains float to the latest compatible versions.

Further limits worth knowing (found in review, accepted or only partly mitigated, and not measured against a live Teams):

- **Windows, UI Automation that never returns.** Each scan runs on a worker with a time budget. If Teams' UIA provider blocks inside a call, that worker is abandoned; after two such stuck calls scans pause and the tray says *Teams isn't answering UI Automation*. They resume when the stuck calls return (restarting Teams may free them; quitting and reopening MuteGlow discards them, since they live in MuteGlow's process, but new scans still need Teams to be answering). There is no separate helper process to kill and restart them.
- **Both platforms, between full scans.** Once a mic button has been found, it is cheaply re-read every half second and the whole window is re-scanned every 6 seconds (idle windows every 2.5-3 seconds). A new control that contradicts the one being read can therefore take that long to be noticed. A Teams window with an unusually large tree may exceed the scan budget and show *unknown*.
- **Glow during an unreadable spell.** When a scan is incomplete the raw status is *unknown*, but the previous muted/unmuted state (and its glow) is held for about two seconds (a little longer if a scan is slow) to avoid flicker, then cleared. A glow whose window has closed, minimized or moved is normally removed or re-positioned within a fraction of a second by the 50 ms position poll; that poll depends on the window still being reachable, so if Teams stops answering entirely the glow can linger until the next scan completes. A single failed read inside an otherwise healthy window can also hold the status at *unknown* until the next full re-scan (up to about six seconds). On macOS, if Teams keeps a window's minimized flag unreadable (while its position reads fine), MuteGlow keeps the last value it read for that window, so the glow can outlast a minimize, or stay hidden after a restore, until the flag reads again (longer if Teams keeps it unreadable).
- **macOS accessibility timeouts.** MuteGlow asks macOS to limit each Accessibility call to half a second, but a stalled Teams can still make a scan slow; a scan that runs out of its roughly 4-second budget before covering every window fails to *unknown*. The budget is checked between windows, so the last window can overrun it; a window that was nevertheless read completely still gives a definite answer.
