# AstraFerry Security Policy

## Scope & Intended Use

AstraFerry (星渡) is designed **exclusively for controlling Windows PCs that you own or have explicit authorization to administer**. Do not deploy or use this software on systems without clear owner consent.

## Security Architecture Highlights

When reviewing an AstraFerry installation, look for the Windows service `RemoteInputHostService` and the dedicated mesh adapter `RemoteInput-EasyTier` if those features are enabled. These identifiers match the [service installer](setup/Install-SystemService.ps1) and [mesh login script](setup/Enable-MeshLogin.ps1).

Because remote desktop and input injection tools operate on a sensitive boundary, this repository enforces the following safeguards:

- **Input isolation & stuck-key recovery:** `remote-input-bridge.exe` runs as an isolated child process with bounded dual-lane binary packets and automatic held-input release on disconnect; abnormal bridge exit quarantines the host against new sessions.
- **Web & signaling defenses:** Strict `Host` authority validation (DNS rebinding defense), `Origin` verification, strict Content Security Policy, bounded JSON/SDP parsing, and single active controller enforcement.
- **Mobile TLS pinning & Keystore protection:** The Android client authenticates the PC via ECDSA P-256 SPKI SHA-256 pinning (not IP trust), consumes one-time 2-minute QR invitations atomically via `os.Rename`, stores per-device tokens encrypted with Android Keystore AES-GCM (bound to the host pin via AAD), and loads web assets strictly from an offline packaged allowlist without exposing native bridges or credentials to scripts.
- **Hardened AstraFerry Windows service:** Optional lock-screen PIN / UAC mode installs all 5 runtime components into a non-inherited ACL-protected directory (`C:\Program Files\RemoteInput\Service\Runtime`), rejects reparse points/symlinks, verifies embedded SHA-256 digests on install and startup, whitelists CLI flags over a SYSTEM/Administrators-only named pipe, and spawns the host suspended inside a `JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE` job object (refusing launch if cleanup binding fails).
- **Scoped dedicated Mesh RDP:** Optional Windows login setup requires NLA, verifies all Windows Firewall profiles default-block inbound traffic, and allows TCP 3389 solely from `10.126.126.2–254` to `10.126.126.1` on the verified `RemoteInput-EasyTier` interface while blocking all other TCP/UDP 3389 traffic.

For detailed internal audit findings and verification records, see [docs/security-review-1.2.2.md](docs/security-review-1.2.2.md).

## Known Limitations

- Self-built Windows executables (`remote-input*.exe`) are currently **not** Authenticode code-signed with a publicly trusted CA certificate.
- LAN browser mode defaults to HTTP on trusted local networks; supply `--tls-cert` and `--tls-key` for HTTPS, or use the pinned-TLS Android client / HTTPS rendezvous server.
- Internal reviews documented in `docs/` do not constitute an independent third-party penetration test or formal security certification.

## Reporting a Vulnerability

If you discover a security vulnerability (such as privilege escalation, authentication bypass, ACL weakness, or remote code execution):

1. **Please do not open a public GitHub issue** with exploit details.
2. Report it privately using **GitHub Security Advisories** ("Report a vulnerability" under the repository's **Security** tab).
3. Include affected component/commit, reproduction steps, and impact assessment.

We aim to acknowledge reports promptly, validate fixes with regression tests, and disclose responsibly once a patch is available.
