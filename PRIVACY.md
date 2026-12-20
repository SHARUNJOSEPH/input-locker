# Privacy Policy & Telemetry Commitment

**Effective Date**: December 2026  
**Applicability**: All releases of Input Locker

## Our Privacy Commitment

Input Locker is built to respect user confidentiality, operational security, and production privacy in mission-critical staging environments.

### 1. Anonymous Usage Analytics (Aptabase) — opt-out

Input Locker sends **anonymous, aggregate** usage analytics to [Aptabase](https://aptabase.com) so we can see roughly how many installs exist and which versions are in use.

**What is sent** (one short HTTPS POST per launch, at most):

| Field | Example | Notes |
|---|---|---|
| `eventName` | `app_installed` / `app_started` | `app_installed` is sent once per install |
| `timestamp` | `2026-12-19T12:00:00.000000Z` | UTC |
| `sessionId` | random GUID | Fresh per launch; not stored on disk |
| `systemProps.osName` | `Windows` | |
| `systemProps.osVersion` | `10.0.xxxxx` | Windows build number only |
| `systemProps.deviceModel` | `AMD64` | Processor architecture only |
| `systemProps.locale` | `en-US` | |
| `systemProps.appVersion` | `0.3.3` | |
| `props.source` | `github` or `microsoft_store` | Install channel |
| `props.version` | `0.3.3` | |

**What is never sent**:
- No keystrokes, passwords, hotkey combinations, or anything typed into the app.
- No device IDs, MAC addresses, machine names, usernames, email addresses, IP addresses, or file paths.
- No settings contents, wallpaper images, or window/password state.

**Opt-out**: Settings → “!” (About) → *Send anonymous usage analytics*. Turning it off stops all analytics immediately; no further requests are made. Core features work identically either way.

**Offline-safe**: the request runs in the background with a 3.5 s timeout. When the machine is offline or the endpoint is unreachable, the request is silently dropped and retried never. Analytics can never slow down or crash the app.

### 2. No Keystroke Logging
Keystrokes are intercepted exclusively in memory to evaluate the unlock hotkey, the emergency Esc sequence, or password entry. No keystrokes are ever logged, cached to disk, or transmitted over any network socket.

### 3. Offline-First
Input Locker does not require an active internet connection to execute any core feature (input suppression, wallpaper rendering, cursor locking, password verification). Apart from the opt-out analytics above, the app makes no outbound network requests.

### 4. Local Data Storage
- Settings are stored locally at `%APPDATA%\InputLocker\settings.json`.
- Unlock passwords are stored exclusively as non-reversible salted cryptographic hashes (PBKDF2-HMAC-SHA256, 100,000 iterations).
- All configuration data remains strictly on the local filesystem and is never synchronized to cloud servers by Input Locker.

### 5. Enterprise & AV Show Compliance
For deployments that must not generate any outbound analytics traffic, turn the analytics checkbox off and, if needed, block `us.aptabase.com` at the firewall. Locker functions are unaffected.
