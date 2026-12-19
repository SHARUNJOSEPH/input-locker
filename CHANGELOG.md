# Changelog

All notable changes to the **Input Locker** project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.0.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

---

## [0.3.0] - 2026-12-19

### Changed
- **Native rewrite**: Input Locker now ships as a single self-contained `InputLocker.exe` built from `src/InputLocker.App` (.NET 8 / WPF). It is a `WinExe` (`WINDOWS_GUI` subsystem), so it can never open a console window; the elevated PowerShell helper of the Python build is gone (`src/input_locker/` and `dotnet/InputLocker/` remain as legacy reference).
- **One elevation boundary**: the exe carries a `requireAdministrator` manifest. Touchpad blocking runs in-process through SetupAPI; no scheduled-task helper, no `.ps1`, no per-lock UAC prompt.
- **Overlay covers the primary monitor only**; a secondary display stays clean.
- **Overlay opacity** is a single control again (window opacity × tint alpha was applied twice and made the lock layer nearly invisible at the default). Default is 90%.

### Added
- **About & credits window**, opened from a red “!” button in the top-right of Settings (creator card, project links, version, license).
- **Wallpaper**: choose an image to show behind the lock badge on the primary monitor.
- **Emergency unlock path**: press Esc four times quickly while locked to reach the same password-gated unlock prompt.
- **Anonymous, opt-out analytics** (Aptabase): `app_installed` once and `app_started` per launch, carrying only app version, install channel, OS family and processor architecture; toggle in Settings; documented in `PRIVACY.md`.

### Fixed
- **Autostart** now registers a logon scheduled task (`\InputLocker\InputLockerAutoStart`, highest privileges). A `HKCU\Run` entry could not launch the elevated exe, so autostart never ran before.
- **Lock hotkey** keydown/keyup is swallowed so it cannot toggle a focused app (e.g. a media app's F11 fullscreen).
- **Password prompt** now forces itself foreground and keeps the desktop swallowed while open; the Esc emergency sequence and rapid-Unlock path are password-gated.
- **Declaration of per-monitor DPI awareness** so cursor-clip rectangles agree with screen coordinates on scaled displays.
- **Release pipeline**: `release.yml` builds the native v1 app via `build.ps1` (previously it built the legacy Python app via PyInstaller into `dist/InputLocker.exe`); `ci.yml` gains a `dotnet` build/test job.

## [0.2.12] - 2026-10-19

### Fixed
- **Windows + L Workstation Lock**: Removed permanent `DisableLockWorkstation = 1` writes from Inno Setup installer and background helper startup that previously blocked Windows from locking (`Win + L` and lock screen) when the app was idle or closed.

### Added
- **C# / .NET Native Engine**: Added native high-performance C# engine in `dotnet/InputLocker` using direct Win32 P/Invoke (`WH_KEYBOARD_LL`, `WH_MOUSE_LL`, `ClipCursor`) with `asInvoker` manifest privilege—eliminating shell run requests and UAC prompts on other devices.
- **Automated E2E Test Suite**: Added `InputLocker.Tests` xUnit automated test harness validating hook installation, cursor clipping, and state transitions.

## [0.2.11] - 2026-10-12

### Added
- **Modifiers-Only (`Ctrl+Alt+Shift`) & Single-Key Unlock Combos**: Added `CAS` (`Ctrl+Alt+Shift` with no letter required) preset in Settings as well as support for single-key unlock triggers (`A`, `K`, `U`, etc.) and space-separated / concatenated hotkey strings.
- **Resolume / PDF-Presenter-Style Software Update Manager**: Unified modal update dialog across Settings, About, and System Tray right-click menu with one-click background download, real-time progress bar, downgrade prevention (`UP TO DATE` comparison badge), and clean Markdown-stripped release highlights.
- **Install-time Win+L policy**: Inno Setup writes `HKLM\...\DisableLockWorkstation = 1` (64-bit view, verified) so Win+L is blocked after the next sign-in. Uninstall clears the value. Helper also applies the policy at start.
- **Tray Recover Mouse / Touchpad**: Emergency restore of cursor visibility + touchpad devices without a full unlock dance.
- **Secure Desktop return recovery**: Watchdog detects Win+L round-trips and re-asserts cursor / overlay / touchpad restore.

### Fixed
- **Password Dialog `Tab` + `Enter` Navigation**: Fixed keyboard focus order (`Tab` from password field focuses **Unlock** first, then **Cancel**), bound `<Return>`, `<KP_Enter>`, and `<space>` on dialog buttons, and prevented periodic topmost checks from stealing focus away from focused buttons.
- **Synthetic Modifier Release & Auto-Repeat Suppression**: Tagged synthetic modifier release events (`0x494C4F4B`) across all left/right modifier virtual keys (`0xA0..0xA5`) and suppressed held modifier auto-repeats after unlock.
- **UTF-8 BOM Config Tolerance**: Updated `LockerConfig.load()` to read `config.json` with `utf-8-sig` so BOM-prefixed files never cause silent config resets.
- **Unlock latency**: PnP touchpad re-enable runs asynchronously; helper `ok|enable` ack is trusted on the happy path (was ~3.6s, now under unlock budget).
- **Stuck touchpad / invisible cursor**: Unlock, rollback, and atexit always force `ClipCursor(NULL)` + `ShowCursor`; crash-recovery and tray Recover remain safety nets.
- **Elevated helper gating**: Helper starts even when used only for Win+L policy (no longer blocked when PnP was misconfigured off).
- **False-positive lockpolicy ack**: Helper no longer reports success under `SilentlyContinue`; writes use the 64-bit registry view with read-back.

### Changed
- **Win+L policy ownership**: Install/uninstall (and helper start) own `DisableLockWorkstation`. Lock/unlock no longer toggle it mid-session (mid-session toggles do not affect Win+L until the next sign-in on Windows 11).
- **Docs**: `docs/WIN_L_LIMITATIONS.md` documents the logon-scoped Win+L policy behavior (confirmed on Windows 11).

## [0.2.10] - 2026-10-09

### Added
- **Install-time elevated touchpad helper**: Inno Setup registers on-demand scheduled task `\InputLocker\InputLockerTouchpadHelper` (RunLevel Highest). After install, Input Locker starts the helper via `schtasks /Run` with **no UAC on launch**. Uninstall removes the task. Helpers live under `installer/helpers/` (including a one-shot `register_touchpad_task_once.bat` / `deploy_no_uac.ps1` for existing installs).

### Fixed
- **Lock overlay latency**: Overlay now shows before Precision Touchpad PnP device disable. Registry gesture cut stays synchronous; device disable runs asynchronously. Startup warms the touchpad device ID cache. Removes the ~9s blank gap before the lock screen appeared.
- **Portable / source fallback**: If the scheduled task is missing, helper start still falls back to a one-shot RunAs (UAC once per session) instead of failing silently.

## [0.2.9] - 2026-10-09

### Added
- **Precision Touchpad Hardware Guard**: New `TouchpadGuard` disables user-scoped PTP multi-finger gesture toggles (3-/4-/5-finger slide & tap) via HKCU registry + `WM_SETTINGCHANGE` while locked, with atexit fail-safe restore.
- **Task View Watchdog**: Narrow-class dismisser for `XamlExplorerHostIslandWindow` / `MultitaskingViewFrame` so residual 3-finger swipe-up cannot expose staging apps.
- **Raw Touch / Edge-Gesture Hardening**: Stronger overlay raw-input registration, edge-gesture property suppression, and anti-hide protection while locked.

### Fixed
- **Single-Owner Touchpad Lifecycle**: `LockerController` now exclusively owns cut/restore; `OverlayManager` no longer double-toggles PTP state.
- **Watchdog Focus Safety**: Dropped broad `ApplicationFrameWindow` / empty-title `CoreWindow` matching that could disrupt UWP staging apps or password entry.
- **Injected Escape Passthrough**: Injected `VK_ESCAPE` used to dismiss Task View is no longer swallowed by the keyboard hook.

## [0.2.8] - 2026-10-07

### Added
- **Precision Touchpad & Multi-Finger Gesture Suppression**: Intercepts and swallows 3-finger and 4-finger touchpad gestures (Win+Tab, Alt+Tab, Ctrl+Win+Arrows, Win+D, Win+A, Win+S, Win+Arrows) during lock state and password entry mode.
- **Physical Touchscreen Tap & Drag Absorption**: Registers overlay window with Windows touch architecture (`RegisterTouchWindow`), captures pointer and touch events, and eliminates event pass-through to underlying background windows.
- **Resilient In-App Updater**: Added smooth 302 HTTP redirect resolution for direct GitHub release asset downloads, robust 10.0s network timeout, and clear user-facing error reporting with fallback to browser releases page.

### Fixed
- **Overlay Hit Testing & Zero Focus Disruption**: Removed `WS_EX_TRANSPARENT` style while retaining `WS_EX_NOACTIVATE`, returning `HTCLIENT` and `MA_NOACTIVATEANDEAT` to consume clicks and taps without stealing focus from active AV staging engines.

---

## [0.2.7] - 2026-10-01

### Added
- **Anonymous Install & Open Analytics**: Integrated privacy-first Aptabase telemetry to distinguish Microsoft Store vs GitHub installations with zero PII.
- **Store Packaging Update**: Bumped MSIX package identity to 0.2.7.0 for Microsoft Store certification.

### Fixed
- **Settings & Dynamic Wallpaper Persistence**: Resolved settings persistence bug and added explicit "Save Changes" button.

---

## [0.2.6] - 2026-10-01

### Added
- **Explicit "Save Changes" Button**: Added a prominent "Save Changes" button with green toast notification feedback to the Settings UI across all 7 supported languages.
- **Dynamic Wallpaper Switching**: Added thread-safe `set_wallpaper` pipeline through `PyQtOverlay`, `OverlayBridge`, and `OverlayManager` to apply lock screen wallpaper updates immediately without restarting the app.
- **Dynamic Settings Sync Unit Tests**: Added comprehensive test suite (`tests/unit/test_settings_sync.py`) validating wallpaper and password hot-reloading.

### Fixed
- **Settings & Wallpaper Persistence**: Fixed bug where wallpaper changes in Settings did not update the live lock screen overlay or save across sessions.
- **Password Persistence**: Resolved password update flow ensuring hashes and salts are written and retained correctly.
- **Dialog Auto-Save**: Settings automatically save on dialog close in companion mode, and reload fresh state upon re-opening.

---

## [0.2.5] - 2026-09-29

### Added
- **Microsoft Store Identity Alignment**: Synchronized AppxManifest with official Microsoft Store Publisher and Package Family Name.
- **Packaging Pipeline Enhancements**: MSIX bundling and multi-monitor overlay hardening.

---

## [0.2.4] - 2026-09-22

### Added
- **Companion Background Architecture**:
  - Re-architected the Settings GUI to use a persistent lifecycle (`standalone=False` mode).
  - Closing the Settings window via "X" or "Run in Background" minimizes to the system tray (`withdraw()`) without terminating the process.
  - Re-opening from the system tray icon (single/double click) or launching the desktop/start menu shortcut instantly restores the existing instance (`deiconify()`).
- **One-Click Local Launcher**: Added `Run-InputLocker.bat` for seamless local testing via Python GUI mode (`pythonw.exe`), bypassing Smart App Control false positives on dev builds.

### Fixed
- **Win32 64-bit IPC Single-Instance Signaling**:
  - Added explicit ctypes `argtypes` and `restypes` for all 64-bit Win32 handles (`CreateMutexW`, `CreateEventW`, `OpenEventW`, `SetEvent`, `WaitForSingleObject`, `CloseHandle`).
  - Resolved `ERROR_INVALID_NAME` (Win32 Error 123) pointer truncation when secondary instances notify the running background instance.
- **Mouse Cursor Disappearing on Restore**:
  - Resolved cursor invisibility when hovering over the restored Settings window.
  - Added unconditional Win32 `ClipCursor(None)` release and restored the thread cursor display counter (`while ShowCursor(True) < 0: pass`).
  - Explicitly loaded and applied the Windows standard arrow cursor (`IDC_ARROW = 32512`) via `SetCursor` on window restore, `<Enter>`, and `<FocusIn>` events.
  - Updated PyQt6 overlay widgets to default to standard arrow cursor when hidden and only switch to `BlankCursor` when actively locked and visible.
- **Settings & Password Persistence UX**:
  - Resolved bound-method conditional check (`if not controller.is_locked()`) preventing Settings from opening.
  - Ensured entered password hashes and customized hotkeys remain intact and properly displayed when re-entering Settings.

---

## [0.2.3] - 2026-09-22

### Added
- **Microsoft Store MSIX Packaging**: Complete packaging specification and assets for Windows Store distribution.
- **Enhanced Update Checker**: Asynchronous release checking against GitHub releases with in-app notification.

---

## [0.2.2] - 2026-09-20

### Added
- **Multi-language Localization**: Support for English, German, French, Spanish, and Japanese.
- **Winget Package Manifests**: Official package manifests submitted to Windows Package Manager repository.

---

## [0.2.1] - 2026-09-19

### Fixed
- **Settings Reopening**: Fixed window focus detection with Win32 class matching.
- **Password UI Indicator**: Masked asterisks indication for active password protection.

---

## [0.2.0] - 2026-09-17

### Added
- **Multi-Monitor Semi-Transparent Glass Overlay**: Hardware-accelerated PyQt6 overlay rendering across primary and secondary displays.
- **OSC UDP & JSON TCP Remote Control**: Network show control listener for professional AV staging integration.
- **Audio Feedback**: Subtle auditory confirmations for state transitions.

---

## [0.1.0] - 2026-09-09

### Added
- **Core Input Locker Engine**: Low-level Windows OS keyboard and mouse hook interception via `pynput`.
- **Atomic State Machine**: Sub-millisecond transition latency between LOCKED and UNLOCKED states.
