# Input Locker — Windows AV Staging Input Locker

[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0078D6.svg)](https://microsoft.com/windows)
[![Release](https://img.shields.io/github/v/release/SHARUNJOSEPH/input-locker?color=0A84FF)](https://github.com/SHARUNJOSEPH/input-locker/releases/latest)
[![CI Build](https://github.com/SHARUNJOSEPH/input-locker/actions/workflows/ci.yml/badge.svg)](https://github.com/SHARUNJOSEPH/input-locker/actions/workflows/ci.yml)
[![Security Audit](https://img.shields.io/badge/security%20scan-passing-success.svg)](https://github.com/SHARUNJOSEPH/input-locker/actions/workflows/security.yml)
[![Downloads](https://img.shields.io/github/downloads/SHARUNJOSEPH/input-locker/total.svg?style=flat&color=success)](https://github.com/SHARUNJOSEPH/input-locker/releases)
[![Roadmap](https://img.shields.io/badge/Roadmap-Releases%20%26%20Backlog-7C3AED.svg?logo=github)](https://github.com/users/SHARUNJOSEPH/projects/3)

> ## ⚠️ v0.3 is a native rewrite
>
> **Input Locker is now a single self-contained `InputLocker.exe`** built from
> `src/InputLocker.App` (.NET 8 / WPF). It runs elevated once, installs OS-level input
> hooks in-process, and **can never open a console window** (PE subsystem `WINDOWS_GUI`).
> The elevated PowerShell helper and per-lock prompts of the old Python build are gone.
>
> The Python application under `src/input_locker/` and the prototype under
> `dotnet/InputLocker/` remain in the repository as legacy reference only.

<p align="center">
  <img src="assets/branding/github_hero_banner.jpg" alt="Input Locker Hero Banner" width="100%" />
</p>

<p align="center">
  <a href="https://github.com/SHARUNJOSEPH/input-locker/releases/download/v0.3.3/InputLocker.exe">
    <img src="https://img.shields.io/badge/⬇️%20Download-Input%20Locker%20v0.3.3%20(exe)-0A84FF?style=for-the-badge&logo=windows&logoColor=white" alt="Download Input Locker v0.3.3" />
  </a>
  <a href="https://github.com/SHARUNJOSEPH/input-locker/releases/download/v0.3.3/InputLocker-Windows-x64.zip">
    <img src="https://img.shields.io/badge/📦%20Download-Portable%20Zip%20(v0.3.3)-1E293B?style=for-the-badge&logo=windows&logoColor=white" alt="Download Portable Zip v0.3.3" />
  </a>
  <a href="https://github.com/SHARUNJOSEPH/input-locker/releases">
    <img src="https://img.shields.io/badge/🏷️%20All%20Releases-v0.3.3-312E81?style=for-the-badge&logo=github&logoColor=white" alt="All Releases" />
  </a>
</p>

---

## 🎬 Live Demo & Staging Workflow

<p align="center">
  <img src="assets/branding/input_locker_demo.gif" alt="Input Locker Staging Demo" width="100%" style="border-radius: 8px; box-shadow: 0 4px 20px rgba(0,0,0,0.5);" />
</p>

A high-performance background utility for Windows live audiovisual (AV) staging and event
production environments (Resolume Arena, Dataton WATCHOUT, QLab, grandMA, DAWs, PowerPoint
presentations).

Input Locker intercepts and swallows global keyboard and mouse input at the Windows
low-level hook layer to create a tamper-resistant **locked** state, while keeping background
rendering engines visible and running through a non-activating, semi-transparent overlay.

---

## 📥 Download & Install

**Latest release: [v0.3.3](https://github.com/SHARUNJOSEPH/input-locker/releases/tag/v0.3.3)**

| Package | Format | Architecture | Download |
| :--- | :---: | :---: | :--- |
| **Input Locker Standalone** | `.exe` (self-contained) | Windows 10 / 11 x64 | [⬇️ **`InputLocker.exe` (v0.3.3)**](https://github.com/SHARUNJOSEPH/input-locker/releases/download/v0.3.3/InputLocker.exe) |
| **Input Locker Portable Zip** | `.zip` | Windows 10 / 11 x64 | [📦 **`InputLocker-Windows-x64.zip` (v0.3.3)**](https://github.com/SHARUNJOSEPH/input-locker/releases/download/v0.3.3/InputLocker-Windows-x64.zip) |
| **Versioned Portable Zip** | `.zip` | Windows 10 / 11 x64 | [📦 **`InputLocker-v0.3.3-Windows-x64.zip`**](https://github.com/SHARUNJOSEPH/input-locker/releases/download/v0.3.3/InputLocker-v0.3.3-Windows-x64.zip) |
| **All versions & release notes** | Web | Any browser | [🏷️ **Browse all releases**](https://github.com/SHARUNJOSEPH/input-locker/releases) |

**No runtime is required** — the exe is self-contained (.NET 8 bundled). Windows shows
**one UAC prompt** at launch (the app requires administrator rights to install the
low-level hooks and disable the touchpad). The app starts in the system tray.

---

## 🚀 How to Use

| Action | Default | Notes |
| --- | --- | --- |
| **Lock** | <kbd>F11</kbd> | Configurable in Settings |
| **Unlock** | <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>Shift</kbd>+<kbd>U</kbd> | Configurable in Settings |
| **Emergency unlock prompt** | <kbd>Esc</kbd> ×4 quickly while locked | Reaches the same password gate |

- **Launch**: double-click `InputLocker.exe` (or run from a shortcut). It starts in the
  tray; **Lock on launch** is on by default. Settings is opened from the tray menu or on
  second launch.
- **Password**: optional. With a password set, unlocking opens a prompt; the desktop stays
  swallowed and the pointer is confined to the dialog until the correct password is
  entered. Wrong password or Cancel stays locked. Only a PBKDF2 hash + salt is stored.
- **Tray menu**: Lock · Unlock · Settings… · Recover · Exit. Double-click toggles lock.
- **Recover**: unconditional restore of cursor, touchpad and swallowing — use it after
  returning from the Windows lock screen if anything feels wrong.
- **Settings**: hotkeys, overlay opacity (default 90%), wallpaper, behavior toggles,
  password, Launch at startup, and the analytics/update-check toggles. A red **“!”** in the
  top-right opens **About & credits**.
- **Single instance**: launching again signals the running copy and opens Settings rather
  than starting a duplicate.

---

## 🔐 Privacy

- **Anonymous, opt-out analytics**: one Aptabase event on launch (`app_installed` once,
  `app_started` each launch) with only app version, install channel and OS/CPU family.
  Toggle off in **Settings → “!” (About) → Preferences**. No keystrokes, passwords, device IDs or personal
  data are ever sent.
- **No keystroke logging**: input is evaluated in memory only for the unlock hotkey /
  prompt.
- Everything else is offline. See [PRIVACY.md](PRIVACY.md) for the full disclosure and
  [SECURITY.md](SECURITY.md) for the threat model.

---

## 🔁 In-App Updates

- **Auto-check on launch** (toggle in **Settings → “!” (About) → Preferences**, on by
  default): when a newer GitHub release exists, a tray notification points to
  **Settings → “!” → Check for Updates**.
- The About window shows the current build, latest release notes, and offers
  **Install & Restart** when a newer version exists.
- The download is HTTPS-only (GitHub release hosts only, redirects re-validated), staged
  in `%ProgramData%\InputLocker\updates`, checked against the SHA-256 digest GitHub reports
  for the asset, applied by a one-shot script after the app exits, and the app relaunches
  with `--no-lock`.
- Microsoft Store installs are managed by the Store and are told so instead.
- Release notes for each version live in [`docs/releases/`](docs/releases/).

---

## ⚙️ Architecture & Principles

<p align="center">
  <img src="assets/branding/security_workflow_infographic.jpg" alt="Input Locker Security Architecture Workflow" width="100%" />
</p>

1. **One process, one elevation boundary.** The exe carries a `requireAdministrator`
   manifest; privileged work (touchpad disable via SetupAPI) runs in-process. No helper
   scripts, no scheduled-task helpers, no per-lock UAC prompts.
2. **No console, by construction.** `OutputType=WinExe` → PE subsystem `WINDOWS_GUI`;
   Windows never allocates a console.
3. **Zero focus disruption.** The overlay is `WS_EX_NOACTIVATE | WS_EX_LAYERED |
   WS_EX_TOOLWINDOW | WS_EX_TOPMOST`, shown with `SWP_NOACTIVATE`, and answers
   `WM_MOUSEACTIVATE` with `MA_NOACTIVATEANDEAT`. Background video keeps focus.
4. **Deterministic swallowing.** `WH_KEYBOARD_LL` / `WH_MOUSE_LL` hooks run on a dedicated
   message-loop thread; returning 1 discards the event. Hotkeys are matched inside the
   filter.
5. **4-state FSM.** `Unlocked → Locking → Locked → Unlocking` with idempotent transitions;
   `ForceReset()` restores cursor, devices and swallowing from any state.
6. **Cursor confinement.** While locked `ClipCursor(0,0,0,0)` + `ShowCursor(false)`;
   restored on unlock, exit and unhandled-exception teardown.
7. **Primary-monitor overlay.** The dim layer and badge cover the primary monitor; a second
   display stays clean (e.g. projector / LED-wall feed).
8. **Touchpads.** Matching Precision Touchpad devices are disabled in-process while locked
   and re-enabled on unlock.

Source layout:
- `src/InputLocker.Core` — hooks, engine/FSM, cursor guard, SetupAPI device control,
  settings, password hashing, update service, telemetry.
- `src/InputLocker.App` — elevated WPF shell: tray, overlay, settings window, About
  window, password dialog.
- `tests/InputLocker.Core.Tests` — xUnit suite (`dotnet test`).

---

## 🔨 Building from Source

Prerequisites: .NET 8 SDK, Windows 10/11 x64.

```powershell
# Publish the self-contained single-file exe to dist\InputLocker.exe
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1

# Optionally stamp a version
.\build.ps1 -Version 0.3.3

# Run the unit tests
dotnet test tests/InputLocker.Core.Tests -c Release
```

`build.ps1` fails if the publish fails, if any extra `.exe` lands in `dist\`, or if the
built exe is not a GUI-subsystem image.

---

## ⚠️ Known Limitations

- **`Win+L` and `Ctrl+Alt+Del` are owned by Windows.** Input Locker does not write any
  lock-workstation policy; `Win+L` switches to the secure desktop, which a user-mode app
  cannot intercept. Treat it like `Ctrl+Alt+Del` (physical key cover / operator
  discipline); use tray **Recover** if the cursor or touchpad feels wrong after returning.
- **Forgotten password**: no in-app recovery — end the process from Task Manager. Use a
  password you can retrieve.
- **Autostart** registers a logon scheduled task (`\InputLocker\InputLockerAutoStart`,
  highest privileges); a `HKCU\Run` entry cannot start an elevated exe.
- **Unsigned exe**: Windows SmartScreen may warn the first time a downloaded build runs
  (“More info → Run anyway”).
- **Not included**: network OSC/TCP show control, UI localization, multi-monitor overlay
  coverage.

---

## 📜 Legacy Python build (archived in this repo)

The previous Python application still lives under `src/input_locker/` and its installer
and helpers under `installer/`, `packaging/` and `scripts/`. It had OSC/TCP show control,
i18n and the Inno Setup installer; the v0.3.0 native rewrite intentionally drops those and
replaces the elevated PowerShell helper with in-process SetupAPI. The last Python release
is **v0.2.12** ([release page](https://github.com/SHARUNJOSEPH/input-locker/releases/tag/v0.2.12)).

---

## 👤 Author & Open Source

- **Creator & Maintainer**: **Joseph Sharun**
- **Profile**: [LinkedIn](https://www.linkedin.com/in/joseph-sharun/) • [GitHub](https://github.com/SHARUNJOSEPH)
- **Role**: Software Engineer & AV Tech Creator
- **License**: [MIT License](LICENSE). Contributions, bug reports and pull requests are
  welcome.
- **Issues**: https://github.com/SHARUNJOSEPH/input-locker/issues
