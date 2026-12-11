# Input Locker v1 — Ground-Up Rebuild Design

**Date:** 2026-12-11
**Status:** Approved for planning
**Supersedes:** the Python `src/input_locker` application for end-user distribution
(the Python tree remains in-repo as reference only)

---

## 1. Problem

The current app (v0.2.12) works on the developer's machine but on some target
devices shows a **visible PowerShell/console window** and behaves "messily".
Root causes established from the code:

1. **Elevated helper is a PowerShell script started via a scheduled task.**
   `install_touchpad_task.ps1` registers `powershell.exe -File touchpad_helper.ps1`;
   the app starts it with `schtasks /Run`. On machines where Windows Terminal is
   the default console host, or console defaults differ, `-WindowStyle Hidden` is
   not applied until after the window is created, so a console flashes or stays.
2. **UAC fallback re-spawns a visible `powershell.exe`** via
   `Start-Process -Verb RunAs` on every lock whenever the task path fails.
3. **Smart App Control fallback binds shortcuts to `pythonw.exe -m input_locker.main`
   with `PYTHONPATH=src`**, so some devices literally run a dev tree.
4. **No single elevation boundary.** The unelevated app reaches for privilege
   per-operation through PowerShell + file-based IPC (`touchpad_cmd.txt` /
   `touchpad_ack.txt`), which is fragile and spawns consoles.

Every one of these is eliminated by shipping **one native process** that is
elevated once, never spawns a console, and does privileged work in-process.

## 2. Goals / Non-goals

**Goals**
- A single `InputLocker.exe` that can never show a console window.
- One UAC prompt at launch; no per-lock prompts, no scheduled tasks, no `.ps1`.
- Feature parity with the current app's *core*: lock/unlock hotkeys, non-activating
  overlay, tray, password unlock, touchpad/gesture blocking, settings, autostart.
- Runtimes bundled so it runs on any Windows 10/11 x64 with no prerequisites.
- Clean, testable layering; small focused files.

**Non-goals for v1** (explicitly deferred; they were not what broke):
- OSC-over-UDP / JSON-over-TCP show-control servers.
- Multi-language i18n.
- Built-in auto-updater.
- MSIX / winget packaging, code signing.
- C# rewrite of the settings UX beyond what is needed to be usable.

## 3. Architecture

One solution, three projects:

```
InputLocker.sln
├─ src/InputLocker.App          (WinExe, WPF, elevated manifest)  — shell + UI
├─ src/InputLocker.Core         (class library)                   — engine, no UI
└─ tests/InputLocker.Core.Tests (xUnit)
```

`OutputType=WinExe` means the Win32 subsystem type is GUI, so Windows never
creates a console for the process regardless of how it is launched. This is the
structural fix, not a hidden-window trick.

### 3.1 Core library (no UI dependencies — unit-testable)

| Component | Responsibility |
|---|---|
| `HookService` | Installs `WH_KEYBOARD_LL` + `WH_MOUSE_LL` on a dedicated STA message-loop thread. Exposes `IsSwallowing`. Swallows all input when locked (return 1). Evaluates hotkeys inside the filter. |
| `HotkeyBinding` | Immutable value type: parse `"F11"`, `"Ctrl+Alt+Shift+U"`, `"Ctrl+Alt+Shift"` (modifiers-only) into VK + modifier flags; `Matches(vk, activeKeys)` with order-independent activation. |
| `LockerEngine` | Owns the 4-state FSM and orchestrates overlay, cursor, device control, audio. Idempotent `Lock()`/`Unlock()`. Guarantees restore on `ForceReset()`. Raises `StateChanged`. |
| `DeviceControl` | In-process touchpad disable/enable through **SetupAPI + CfgMgr32** (`SetupDiSetClassInstallParams` + `SetupDiCallClassInstaller` with `DICS_DISABLE`/`DICS_ENABLE`), replacing `Disable-PnpDevice` in PowerShell. Tracks the exact device set it disabled so restore is exact. |
| `CursorGuard` | `ClipCursor` to a 1×1 rect at (0,0) + `ShowCursor(false)` while locked; restores saved cursor position/visibility on unlock/exit. |
| `SettingsStore` | JSON at `%APPDATA%\InputLocker\settings.json`. Load/save with atomic replace; corrupt file falls back to defaults. |
| `PasswordHasher` | PBKDF2-HMAC-SHA256 (100,000 iterations, 16-byte random salt), constant-time compare. Only the hash+salt are persisted; plaintext never touches disk. |
| `AutostartService` | Register/unregister current-user Run key `HKCU\...\Run\InputLocker` pointing at the exe with `--minimized`. |

### 3.2 App shell (WPF)

- **Tray icon**: WinForms `NotifyIcon` hosted in the WPF app. Menu: Lock, Unlock,
  Settings, Recover (cursor + touchpad), Exit. Icon swaps locked/unlocked.
- **OverlayWindow**: `WindowStyle=None`, `AllowsTransparency=True`, `Topmost`,
  `ShowInTaskbar=False`. HWND styles applied via `SetWindowLong`:
  `WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_LAYERED | WS_EX_TOPMOST`, shown with
  `SWP_NOACTIVATE`. `WM_MOUSEACTIVATE` returns `MA_NOACTIVATEANDEAT`; it spans the
  virtual desktop so nothing behind it changes focus. Centered lock badge with the
  active unlock-combo hint.
- **PasswordDialog**: WPF modal, only shown when a password is set; Enter submits,
  Esc cancels, wrong password shakes and stays.
- **SettingsWindow**: dark card layout carried over from the current palette;
  hotkey capture fields, opacity slider, lock-on-launch, audio cue, password
  set/clear, touchpad-block toggle, autostart toggle. Saves via `SettingsStore`.
- **SingleInstance**: named mutex `Global\InputLocker.SingleInstance`; a second
  launch signals the first to foreground its Settings window and exits.

### 3.3 Elevation

`app.manifest` with `requestedExecutionLevel level="requireAdministrator"` and
`uiAccess="false"`. One UAC prompt at launch. All privileged operations
(`DeviceControl`, `DisableLockWorkstation` policy) run in the already-elevated
process — no child process, no task scheduler.
Autostart uses the HKCU Run key, which runs the exe under its manifest and
therefore prompts at login only if the user is not already an admin context —
documented; a scheduled task with `HighestAvailable` is the fallback if needed,
but is *not* required for v1.

## 4. State model

```
UNLOCKED --Lock()--> LOCKING --(overlay shown, device cut)--> LOCKED
LOCKED   --Unlock()--> UNLOCKING --(device restored, overlay hidden)--> UNLOCKED
```

- `IsSwallowing` is true in `LOCKING` and `LOCKED`.
- Transitions are idempotent (calling `Lock()` while `LOCKED` is a no-op).
- `ForceReset()` unconditionally restores cursor, re-enables devices, hides overlay,
  returns to `UNLOCKED`. Called on tray "Recover", on `AppDomain.UnhandledException`,
  and on `DispatcherUnhandledException`.

## 5. Data flows

- **Hotkey down** → `HookService` filter sees event on the hook thread → if state
  swallowing and binding matches → posts one `Lock`/`Unlock` action to the UI
  dispatcher (never runs UI work on the hook thread) → filter returns 1 (swallowed).
- **Unlock with password** → engine requests password from UI → only on verified
  hash does it transition to `UNLOCKING`.
- **Exit** → `ForceReset()` → uninstall hooks → dispose tray → `Shutdown()`.

## 6. Security

- Password stored only as PBKDF2-SHA256 hash + salt; constant-time compare.
- Settings file written atomically; never contains plaintext.
- Only local, same-user files touched; no network in v1.
- Elevated process does not load remote content; no `Process.Start` of scripts.

## 7. Testing strategy

**xUnit (Core), runs in CI on Windows:**
- Hotkey: parse all named keys + modifiers; reject garbage; match order-independent;
  modifiers-only matching; wrong-modifier rejection.
- FSM: every legal transition; illegal transition rejected; idempotence; `ForceReset`.
- Password: hash then verify true/false; empty password behavior; no plaintext in
  serialized settings.
- SettingsStore: round-trip; corrupt JSON → defaults; unknown fields ignored.
- DeviceControl / CursorGuard: interface-level unit tests with an injected fake
  backend (real PnP exercised only in manual smoke).

**Manual smoke on this machine (documented checklist in README):**
1. Launch → single UAC → tray appears, **no console window** anywhere.
2. F11 → overlay visible, background video keeps playing, typing/mouse do nothing.
3. Ctrl+Alt+Shift+U → password prompt → correct password unlocks; wrong stays.
4. Open Settings → change hotkey, opacity, password; restart → persisted.
5. Tray → Recover after a forced strand restores cursor + touchpad.
6. Exit → cursor + touchpad restored, no residual process.

**No-console assertion:** launch the exe and verify no `conhost.exe` /
`WindowsTerminal.exe` child is spawned, and the process has no console
(`GetConsoleWindow() == 0` surfaced via a debug self-check).

## 8. Packaging

- `dotnet publish src/InputLocker.App -c Release -r win-x64 --self-contained true
   -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true`
  → single `InputLocker.exe` (~60–80 MB).
- `build.ps1` wrapper with version stamping; README install/use section.
- Installer, MSIX, winget, OSC/TCP, i18n, updater: **later**, not in v1.

## 9. Migration / safety

- Old Python tree is left intact; new code lives in `src/InputLocker.*` and
  `tests/InputLocker.Core.Tests`. No deletion of existing files.
- The dotnet prototype at `dotnet/InputLocker` is superseded; its hook logic and
  overlay XAML are the reference the rebuild ports from. It may be removed once
  the new solution builds and passes tests (separate, explicit step).

## 10. Open decisions (resolved)

- Runtime: **C# .NET 8 WPF** ✔
- Elevation: **whole app elevated** ✔
- Distribution: **self-contained single exe** ✔
- Scope: **core parity** ✔
