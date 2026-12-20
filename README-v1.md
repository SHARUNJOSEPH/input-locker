# Input Locker (Windows)

Input Locker is a tray application that temporarily isolates keyboard and pointer
input on a Windows show/AV machine, so only the restore path remains. This is a native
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
| Emergency unlock prompt | press **Esc** 4 times quickly while locked |

The lock and unlock hotkeys are configurable in Settings. The Esc sequence is a fallback
path to the *same* password-gated unlock prompt (never a bypass) for when the unlock
hotkey is unusable.

## Password behavior

- With **no password set**, the unlock hotkey / tray **Unlock** releases the lock
  immediately.
- With a **password set** (Settings), unlocking opens a password prompt. The desktop
  stays swallowed while the prompt is up and the pointer is confined to the dialog, so
  nothing else can be clicked or focused until a correct password is entered.
- A wrong password or **Cancel** leaves the machine **locked** (fail-closed).
- Only a PBKDF2 **hash + salt** are stored; the plaintext password is never written to
  disk.
- If the password is forgotten there is no in-app recovery path: the only way out is
  `Ctrl+Alt+Del` → Task Manager → end `InputLocker.exe`. Use a password you can retrieve.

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

The Settings window covers hotkeys, **overlay opacity** (default 90%), **wallpaper** (an
optional image behind the lock badge on the primary monitor), behavior toggles, the
password, and **Launch at startup**. A red **“!”** button in the top-right corner opens
the About / credits window.

**Overlay:** the dimming layer and lock badge cover the **primary monitor only**; a
second display stays clean (e.g. a projector or LED-wall feed).

**Autostart:** enabling **Launch at startup** registers a logon **scheduled task**
(`\InputLocker\InputLockerAutoStart`) that runs the exe with highest privileges. A plain
`HKCU\Run` entry cannot launch this exe, because Windows will not silently elevate a
`requireAdministrator` app at sign-in. The task launches the exe directly — there is no
script or interpreter.

**Anonymous analytics:** on by default and opt-out in Settings. Input Locker sends an
anonymous Aptabase event on launch (`app_installed` once, then `app_started`) carrying only
app version, install channel (`github` / `microsoft_store`), OS family and processor
architecture. **No keystrokes, passwords, device IDs, usernames or file paths are ever
sent.** The request runs off the UI thread with a short timeout and is silently dropped
when offline. See [PRIVACY.md](PRIVACY.md).

**Touchpad blocking:** while locked, matching Precision Touchpad devices are disabled
in-process and re-enabled on unlock.

## Known limitations

- **Input Locker does not modify any lock-workstation policy.** It performs no registry
  writes for Win+L and leaves `DisableLockWorkstation` untouched. `Win+L` is handled
  entirely by Windows: it switches to the **secure desktop**, which a user-mode
  application cannot intercept. Treat Win+L like `Ctrl+Alt+Del` — use a physical key
  cover / operator discipline — and use tray **Recover** if the cursor or touchpad
  feels wrong after returning to your desktop.
- There is **no guaranteed defense** against `Ctrl+Alt+Del` or `Win+L` on modern Windows:
  those paths are owned by the OS, and a user-mode locker cannot reliably block them.
  This is a staging/isolation tool, not a Windows session-lock replacement.

## Software updates

Open **Settings → “!”** → **Check for Updates**. The About window compares your build
against the latest GitHub release (`SHARUNJOSEPH/input-locker`), shows the release notes,
and offers **Install & Restart** when a newer version exists. Updates are downloaded from
GitHub only (redirects are re-validated on every hop), staged in
`%ProgramData%\InputLocker\updates`, checked against the SHA-256 digest GitHub's release
API reports for the asset, then copied over the installed exe by a one-shot script and
the app relaunches (without re-locking). Auto-check on launch is on by default and can
be turned off in **Settings → “!” (About) → Preferences**.

Microsoft Store installs are updated by the Store itself and are shown a "managed by the
Store" message instead.

## Not included

- Network control (OSC / TCP remote).
- Internationalization (i18n / UI localization).
- Multi-monitor overlay coverage (the lock layer covers the primary display only, by
  design).
