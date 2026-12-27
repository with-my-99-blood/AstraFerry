# AstraFerry Security Policy

[Code signing policy](CODE_SIGNING.md) · [Privacy policy](PRIVACY.md)

## Scope & Intended Use

AstraFerry (星渡) is designed **exclusively for controlling Windows PCs that you own or have explicit authorization to administer**. Do not deploy or use this software on systems without clear owner consent.

## Optional controller input in the 1.6.0 preview

- Gamepad forwarding requires host opt-in and a separate controller action. Demo and system service modes cannot create a virtual gamepad. The normal host validates the channel, length, button mask and current epoch. A new attachment requires centered input. Disconnect, desktop pause, a new epoch or expired reports release the slot.
- A virtual Xbox controller is visible to Windows applications across the desktop. Focus changes and session resets can interrupt play. Use trusted peers and confirm that the game permits virtual input.
- [ViGEmBus is retired](https://docs.nefarius.at/projects/ViGEm/End-of-Life/). The preview interacts with an existing compatible kernel driver. It ships no driver or client DLL for this feature. Keep forwarding disabled if that dependency is unacceptable. Gyro mouse output uses the existing movement channel.
- Native Android sensor commands require the paired, bundled controller origin and a main-frame gesture to enable. Losing focus unregisters the native listeners. Raw sensor readings stay on the controller.

## Reporting connection issues

For troubleshooting, use the safe copy in the Windows connection check, the Android guide or the failed controller session. Omit raw logs, invitation codes, QR images, addresses and credentials from public issues. The host no longer accepts a configured game executable or a remote launch command. An authorized controller still has interactive access to the desktop.

## Security Architecture Highlights

When reviewing an AstraFerry installation, look for the Windows service `RemoteInputHostService` and the dedicated mesh adapter `RemoteInput-EasyTier` if those features are enabled. These identifiers match the [service installer](setup/Install-SystemService.ps1) and [mesh login script](setup/Enable-MeshLogin.ps1).

Because remote desktop and input injection tools operate on a sensitive boundary, this repository enforces the following safeguards:

- **Input isolation & stuck-key recovery:** `remote-input-bridge.exe` runs as an isolated child process with bounded dual-lane binary packets and automatic held-input release on disconnect; abnormal bridge exit quarantines the host against new sessions.
- **Web & signaling defenses:** Strict `Host` authority validation (DNS rebinding defense), `Origin` verification, strict Content Security Policy, bounded JSON/SDP parsing, and single active controller enforcement.
- **Mobile TLS pinning & Keystore protection:** The Android client authenticates the PC via ECDSA P-256 SPKI SHA-256 pinning (not IP trust), consumes one-time 2-minute QR invitations atomically via `os.Rename`, stores per-device tokens encrypted with Android Keystore AES-GCM (bound to the host pin via AAD), and loads web assets strictly from an offline packaged allowlist without exposing native bridges or credentials to scripts.
- **Hardened AstraFerry Windows service:** Optional lock-screen PIN / UAC mode installs all 6 runtime components (including `remote-input-capture.exe`) into a non-inherited ACL-protected directory (`C:\Program Files\RemoteInput\Service\Runtime`), rejects reparse points/symlinks, enforces strict sibling-only binary resolution without `PATH` fallback, verifies embedded SHA-256 digests on install and startup, whitelists CLI flags over a SYSTEM/Administrators-only named pipe, pins native/P/Invoke DLL loading to `System32`, and spawns the host suspended inside a `JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE` job object (refusing launch if cleanup binding fails).
- **Verified component downloads:** Optional Launcher/script component fetches enforce HTTPS-only transfers with manual anti-SSRF redirect checks, reject reparse points, and verify pinned SHA-256 digests before atomic installation.
- **Scoped dedicated Mesh RDP:** Optional Windows login setup requires NLA, verifies all Windows Firewall profiles default-block inbound traffic, and allows TCP 3389 solely from `10.126.126.2–254` to `10.126.126.1` on the verified `RemoteInput-EasyTier` interface while blocking all other TCP/UDP 3389 traffic.

For detailed internal audit findings and verification records, see [docs/security-review-1.4.0.md](docs/security-review-1.4.0.md) (and historical baseline [docs/archive/security-review-1.2.2.md](docs/archive/security-review-1.2.2.md)).

## Known Limitations

- Self-built Windows executables (`remote-input*.exe`) are currently **not** Authenticode code-signed with a publicly trusted CA certificate.
- Android temporary connections accept HTTP only for literal RFC 1918 or shared 100.64.0.0/10 IPv4 targets. Other hosts require HTTPS. Use HTTP only on trusted networks. The OS cleartext setting remains enabled for dynamic LAN addresses. This restriction is enforced in the client.
- LAN browser mode defaults to HTTP on trusted local networks; supply `--tls-cert` and `--tls-key` for HTTPS, or use the pinned-TLS Android client / HTTPS rendezvous server.
- Internal reviews documented in `docs/` do not constitute an independent third-party penetration test or formal security certification.

## Reporting a Vulnerability

If you discover a security vulnerability (such as privilege escalation, authentication bypass, ACL weakness, or remote code execution):

1. **Please do not open a public GitHub issue** with exploit details.
2. Report it privately using **GitHub Security Advisories** ("Report a vulnerability" under the repository's **Security** tab).
3. Include affected component/commit, reproduction steps, and impact assessment.

We aim to acknowledge reports promptly, validate fixes with regression tests, and disclose responsibly once a patch is available.
