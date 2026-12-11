# Input Locker v1 (Windows)

Input Locker is a tray application that temporarily isolates keyboard and pointer
input on a Windows show/AV machine, so only the restore path remains. v1 is a native
C# / .NET 8 WPF rebuild that ships as **one self-contained `InputLocker.exe`** and can
never open a console window (PE subsystem `WINDOWS_GUI`).

---

## Prerequisites

- Windows 10 or Windows 11, **x64**.
- **No .NET runtime install required** — the build is self-contained (`win-x64`).
- Administrator rights: the exe carries a `requireAdministrator` manifest, so Windows
  shows **one UAC prompt** at launch.

## Build

From the repository root:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

The script publishes to `dist\` and fails if the publish fails, if `dist\InputLocker.exe`
is missing, if any **other** `.exe` exists in `dist`, or if the built exe is not a GUI
subsystem image. Debug symbols are suppressed, so `dist\` holds exactly one file — the exe.
On success it prints the exe size in MB and the file count.

Optional version stamp:

```powershell
.\build.ps1 -Version 1.0.1
```

## Run

```powershell
.\dist\InputLocker.exe
```

Accept the single UAC prompt. The app starts in the **notification area** (no main
window). By default it **locks immediately on launch**; unlock it from the tray or with
the unlock hotkey.

## Default hotkeys

| Action | Hotkey |
| --- | --- |
| Lock | **F11** |
| Unlock | **Ctrl+Alt+Shift+U** |

Both are configurable in Settings.

## Password behavior

- With **no password set**, the unlock hotkey / tray **Unlock** releases the lock
  immediately.
- With a **password set** (Settings), unlocking opens a password prompt. The desktop
  stays swallowed while the prompt is up and the pointer is confined to the dialog, so
  nothing else can be clicked or focused until a correct password is entered.
- A wrong password or **Cancel** leaves the machine **locked** (fail-closed).
- Only a PBKDF2 **hash + salt** are stored; the plaintext password is never written to
  disk.

## Tray actions

Right-click the tray icon:

- **Lock** — engage the input lock.
- **Unlock** — release it (password prompt if one is configured).
- **Settings…** — open the settings window.
- **Recover** — unconditional restore of cursor, touchpad and input swallowing if
  anything feels wrong (e.g. after returning from the Windows lock screen).
- **Exit** — quit; state is restored before the process exits.

Double-clicking the tray icon toggles lock/unlock.

## Settings

Settings persist at:

```
%APPDATA%\InputLocker\settings.json
```

Writes are atomic (temp file + replace); a corrupt file falls back to defaults.

**Autostart:** enabling **Launch at login** registers the exe in your own `HKCU`
`Run` key. Because the exe carries a `requireAdministrator` manifest, Windows
elevates it through UAC, so **enabling autostart means a UAC prompt at each
sign-in**. The app then starts minimized in the tray.

## Known limitations

- **v1 does not modify any lock-workstation policy.** It performs no registry
  writes for Win+L and leaves `DisableLockWorkstation` untouched. `Win+L` is handled
  entirely by Windows: it switches to the **secure desktop**, which a user-mode
  application cannot intercept. Treat Win+L like `Ctrl+Alt+Del` — use a physical key
  cover / operator discipline — and use tray **Recover** if the cursor or touchpad
  feels wrong after returning to your desktop.
- There is **no guaranteed defense** against `Ctrl+Alt+Del` or `Win+L` on modern Windows:
  those paths are owned by the OS, and a user-mode locker cannot reliably block them.
  This is a staging/isolation tool, not a Windows session-lock replacement.

## Not included in v1

- Network control (OSC / TCP remote).
- Internationalization (i18n / UI localization).
- Auto-update.
