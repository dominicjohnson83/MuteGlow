# MuteGlow for Windows

A small tray app that frames your Microsoft Teams call window with a red, soft, click-through glow while Teams says **your microphone is muted**. It reads Teams' own Mute / Unmute microphone button through Windows UI Automation (UIA).

> **Live Teams behaviour is unverified.** The state logic and window lifecycle are tested with simulated UI Automation fixtures, and the overlay window has tests that need Windows (see the table below for what has actually been run). No one has yet confirmed the glow against a live Teams call on Windows. Treat the first real call as a test, and see [What is and isn't verified](#what-is-and-isnt-verified).

## Requirements

- Windows 10 version 2004 (build 19041) or later, or Windows 11, on x64 or ARM64.
- The new Microsoft Teams desktop app (`ms-teams.exe`). Classic Teams (`Teams.exe`) is recognised on a best-effort basis. Teams in a browser is not supported.
- Nothing to install: the .NET runtime is bundled in the single `MuteGlow.exe`. No administrator rights, no elevation, no driver.

You do **not** need Windows 11. It runs on Windows 10 2004+ as well.

## Install and run

1. Download `MuteGlow-<version>-win-x64.zip` (Intel/AMD) or `MuteGlow-<version>-win-arm64.zip` (Snapdragon and other ARM PCs) from the Releases page and check its SHA-256 against the value in the release notes.
2. Extract it anywhere you can write and double-click `MuteGlow.exe`.
3. **SmartScreen:** the build is not code-signed, so Windows may show "Windows protected your PC". Choose **More info > Run anyway** only if you downloaded from the official release and the checksum matches. MuteGlow does not ask you to turn SmartScreen or any other protection off.
4. Look for the microphone icon in the notification area. On Windows 11 it may sit under the **^** overflow arrow; drag it onto the taskbar to keep it visible.
5. Right-click the icon: **Demo / Test Mode (simulated)** shows the glow without a meeting.

### Tray menu

| Item | What it does |
| --- | --- |
| Status line | Plain-language state: no call, mic live, **on mute**, or *unknown* with the reason. |
| Glow Enabled | Turns the glow on or off. Monitoring state is remembered. |
| Hide glow from screen sharing | On by default. Asks Windows to leave the glow out of screen shares and recordings. |
| Demo / Test Mode (simulated) | Opens a clearly labelled stand-in window with a simulated glow. Not Teams. |
| Diagnostics > Copy Teams Call-Control Report | Copies meeting-control names (no chat, names or content) to help debug unsupported Teams UI. |
| Launch at sign-in | Off by default. Writes only a per-user `Run` registry value when you tick it. |
| Quit MuteGlow | Removes every glow and exits. |

The tray icon is green with a mic when live, **red with a slashed mic when muted**, amber with **?** when unknown, grey when off, and purple (slashed) in demo mode.

## How it decides (and when it says "unknown")

MuteGlow only trusts Teams' own mic control:

- A button named exactly **Unmute mic** means you are muted. **Mute mic** means the mic is live. A bare **Mute** or **Unmute** is accepted only on Teams' `microphone-button` automation id.
- It also needs a **Leave / Hang up** control in the same window to treat it as an active call. A mic control without that gives *unknown*, not *muted*.
- Chat-notification mute, speaker mute, other participants' mute icons, and similar controls are not used.
- Another window that looks like a call (it has Leave / Hang up) but whose mic button can't be read also shows *unknown*, even if a different window reads fine, because the unreadable one might disagree.
- Conflicting controls, a Teams window it cannot read, a scan that is too slow or too large, or an unrecognised label language all show **unknown** and never a glow or an all-clear. Audio is never listened to: silence does not mean mute.
- Brief flicker while Teams rebuilds its toolbar is smoothed (two agreeing samples to change state; unknown is held for two seconds before it clears the glow).
- Only windows owned by a genuine Teams process are read. See [Security notes](#security-notes).
- Non-English Teams: add labels in `%APPDATA%\MuteGlow\settings.json` (`extraMutedLabels` / `extraUnmutedLabels`). They extend only the mic matcher (at most 32 labels of 64 characters). The Hang up / Leave requirement is matched in English, so a non-English Teams is expected to show *unknown* even with custom mic labels.

## Glow behaviour

The glow is a borderless, layered, always-on-top window with `WS_EX_TRANSPARENT` and `WS_EX_NOACTIVATE`, answering every hit-test with "transparent", so clicks go straight through and it never takes focus. It is a tool window, so it is not in Alt-Tab or the taskbar. It follows the Teams window as it moves, resizes, minimizes or changes monitor, and uses the DPI of the monitor it is on. It disappears when you unmute, leave the call, minimize the window (a muted call whose window is minimized or on another virtual desktop is explained in the tray status; if a visible window can't be framed, the status is *unknown*), or quit. Full-screen call windows get an inside edge glow so it isn't clipped.

Limits: Windows may hide topmost windows over some exclusive full-screen apps and secure desktops; the glow cannot be shown above those. Windows treats screen-capture exclusion as a request: the setting is best-effort, so don't rely on it for confidentiality.

## Privacy

- No audio capture, no screen capture, no network connections, no telemetry, no accounts.
- UIA is used to read control names and positions of the Teams window. Only meeting-control vocabulary is kept; nothing else from Teams (chat, people, titles) is stored or logged.
- The only file MuteGlow writes is `%APPDATA%\MuteGlow\settings.json` (your toggles and optional extra labels). The only other persistent change is the optional `Run` registry value for **Launch at sign-in**.
- MuteGlow never presses, focuses or changes Teams controls. It cannot unmute you.

## What is and isn't verified

| Area | Evidence |
| --- | --- |
| Mic-label matching, call detection, status stabilisation, unknown handling, glow geometry/DPI, overlay lifecycle, settings, diagnostics, process-path validation | Unit tests (`MuteGlow.Core.Tests`) over simulated UIA fixtures. They are platform-neutral and were run on macOS during development. |
| Overlay is layered, topmost, tool-window, no-activate, click-through, capture-excluded, moves/resizes/disposes | Real-window tests (`MuteGlow.App.Tests`) that need Windows. They run on a Windows CI runner; they were written on macOS and not run on a developer machine, so check the CI result for their current state. No Teams involved. |
| `--probe` and scanning with Teams not running | Exercised by the Windows CI job (see the CI result). |
| Demo mode | A simulation, labelled as such. It is not Teams evidence. |
| **Real Teams mute / unmute detection** | **Not verified.** Needs a Windows PC with Teams and a live call. |
| ARM64 binary | Cross-compiled, not run. |
| Teams exposing its UIA tree to MuteGlow without a screen reader, classic Teams naming, non-English UI | **Unverified** assumptions. |

If Teams doesn't expose the mic button, MuteGlow will say so (*unknown*) rather than guess. Run **Copy Teams Call-Control Report** during a call and open an issue with it.

## Security notes

- Runs as you with the manifest `asInvoker` and no UI-access flag: no elevation, no services, no scheduled tasks.
- UIA reads are done only against processes whose executable path matches an installed Teams location (`<drive>\[Program Files\]WindowsApps\MSTeams_*_8wekyb3d8bbwe\ms-teams.exe`, or classic `Teams.exe` under Program Files or this user's `%LOCALAPPDATA%\Microsoft\Teams\current`). A look-alike `ms-teams.exe` somewhere else is ignored. This is a path check, not a signature check, so it cannot defend against code that can already write to those protected locations.
- A hung or hostile UIA provider can't freeze the tray: scans run off the UI thread with a time budget, a per-window element cap, a window cap and a name-length cap; overruns become *unknown*. If Teams stops answering UI Automation altogether, scans pause (at most two blocked calls are ever left behind) and the tray says *Teams isn't answering UI Automation*; restarting Teams may clear it, and restarting MuteGlow discards the stuck calls (they live in MuteGlow's own process), though new scans can only succeed once Teams itself is answering again; recovery is otherwise automatic once the stuck calls return.
- Window handles are re-validated against the trusted process set on every scan (about every half second) and the glow is re-checked on every position poll, so a recycled handle that now belongs to a different (non-Teams) process can't keep a glow. A handle recycled by another window of the same Teams process can't be told apart this way; the next scan normally re-frames or removes it (usually within a second or two; a slow scan or the state debounce can stretch that). Process identity is re-checked on each scan, not cached, because Windows recycles process ids.
- `settings.json` is size-limited, validated on load and written atomically; a malformed or oversized file falls back to defaults. MuteGlow's own native calls resolve from the Windows system folder only; the bundled .NET runtime unpacks its own libraries to a per-user temp folder when it starts.
- Releases are not code-signed. Verify the SHA-256 from the release notes, or build from source.
- Report security issues privately through GitHub's private vulnerability reporting for this repository.

## Build from source

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download). The Windows app can be built on Windows, macOS or Linux; only running it needs Windows.

```powershell
cd windows
dotnet build MuteGlow.slnx -c Release
dotnet test tests/MuteGlow.Core.Tests -c Release      # platform-neutral logic, any OS
dotnet test tests/MuteGlow.App.Tests -c Release       # real Win32 windows, Windows only
./scripts/package-release.sh                          # self-contained win-x64 and win-arm64 zips in windows/dist (needs bash and zip)
```

Run in demo mode: `src\MuteGlow\bin\Release\net10.0-windows\MuteGlow.exe --demo`. Other flags: `--probe` prints the diagnostics report to the console; `--capturable` lets screen capture see the glow (for screenshots only).

### Layout

- `src/MuteGlow.Core`: platform-neutral state classification, stabilisation, geometry, overlay lifecycle, settings and diagnostics.
- `src/MuteGlow`: the Windows app: UIA reader (`UiaTeamsSource`), Win32 glow window, tray UI, demo window.
- `tests/MuteGlow.Core.Tests`, `tests/MuteGlow.App.Tests`: unit tests and real-window tests.
- `tools/make-icon.py`: regenerates `app.ico` (standard-library Python).
