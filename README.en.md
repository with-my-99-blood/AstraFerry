![AstraFerry 星渡](brand/banner.png)

# AstraFerry

[简体中文](README.md) · English · [License (MPL-2.0)](LICENSE) · [Security](SECURITY.md) · [Code signing policy](CODE_SIGNING.md) · [Privacy policy](PRIVACY.md)

Use AstraFerry to control an authorized Windows PC from a phone, tablet, or another computer. The project focuses on mobile game controls: hold WASD while swiping directly on the picture to look around, use a full keyboard or the phone's input method, and customize controls in full screen.

The current application provides a **Windows host and launcher, a browser/PWA client, and an all-in-one Android APK with built-in EasyTier Mesh VPN**. Connect directly on a LAN, via Mesh VPN (EasyTier / Tailscale / ZeroTier), or via a self-hosted pairing service and TURN. Native iOS clients and a hosted public service are not provided yet.

The interface currently uses Chinese labels. This guide includes those labels alongside their English meanings.

## Architecture

```mermaid
flowchart LR
    Client["Android App (EasyTier VPN + Offline WebView)\nor Browser / PWA Console"]

    subgraph Signaling["Pairing & Signaling (HTTPS / Pinned TLS / Relay)"]
        LAN["LAN / EasyTier Mesh\nECDSA SPKI Pinning + One-Time QR"]
        Relay["Self-Hosted Rendezvous\nremote-input-rendezvous"]
    end

    subgraph Host["Windows Host (Go · Pion WebRTC)"]
        Conn["connection.go / server.go / mobile.go\nICE Policy · Signaling · Device Auth"]
        Session["session.go / desktop_gate.go\nDual-Lane Input · Secure Desktop Gate"]
        Media["media.go / capture / audio / speakermute\nDecoupled Video Spec · Process Loopback · Mute"]
    end

    subgraph Native["Isolated Windows Components"]
        Bridge["Rust Input Bridge (core + host-win)\nAnti-Stuck State Machine · SendInput"]
        Capture["Rust Native Zero-Copy Capture (capture-win)\nDXGI + D3D11 GPU Scale + MF Zero-Copy H.264"]
        FFmpeg["FFmpeg (Optional)\nOpus Audio / VP8 Compatibility / Fallback"]
        Privacy["Privacy Helper (privacy-win)\nDual-Desktop UIAccess Curtain + Hidden Cursor / Optional Virtual Display"]
        Service["Optional System Service (service-win)\nStrict ACL + SHA-256 + Kill-on-Close Job"]
    end

    Client -->|"TLS / HTTP Signaling"| Signaling
    Signaling --> Conn
    Client <-->|"WebRTC: Reliable Control + Unreliable Motion"| Session
    Media -->|"WebRTC: H.264/VP8 + Independent Opus"| Client
    Session -->|"Private Pipe (Guaranteed Release)"| Bridge
    Media --> FFmpeg
    Session --> Privacy
    Service -.->|"Protected Runtime Host (Lock PIN / UAC)"| Host
```

## Features

- **Simultaneous keyboard and mouse input:** independent touch tracking, multitouch, physical key codes, left/right modifiers, F1–F24, and the numeric keypad.
- **Direct touch and relative aiming:** tap or drag the picture to control the desktop; swipe in aim mode to send relative movement. Desktop browsers also support pointer lock.
- **Full-screen controls:** open the keyboard, phone input method, or game controls without leaving full screen. Move, add, remove, and rebind buttons.
- **Decoupled video & encoder configuration:** choose quick presets or independently combine resolution (`720p / 900p / 1080p / 1440p 2K`), frame rate (`30 / 45 / 60 / 90 / 120 FPS`), bitrate (`2.5–30 Mb/s`), and encoder (`native DXGI/D3D11/MF zero-copy H.264 / FFmpeg NVENC / software H.264 / VP8`).
- **Independent system audio:** video does not wait for audio buffering. Game response takes priority, so sound and picture may differ slightly in timing.
- **Host speaker mute and privacy screen:** control phone playback, host mute, and host blackout separately. Physical Esc on the PC exits the privacy screen.
- **Pairing, hardening, and recovery:** LAN/pinned-TLS pairing, single-use cross-network codes, heartbeats, pause/recovery handling, held-input cleanup on disconnect, and an optional hardened Windows service for lock-screen PIN and UAC.

## Everyday Android connection

The Windows EasyTier 2.6.4 build depends on `Packet.dll` (not redistributed inside AstraFerry's public ZIP). On first click of **组网并启动**—or under **高级设置 → 组件管理 → 一键下载官方包**—the launcher asks before downloading the official EasyTier v2.6.4 archive directly, verifies exact SHA-256 digests for all required binaries (optional HTTPS mirror prefix supported), and binds it automatically. You can also extract the [complete upstream x64 package](https://github.com/EasyTier/EasyTier/releases/tag/v2.6.4) manually and select its `easytier-core.exe` via **高级设置 → 选择程序**. LAN connections do not require EasyTier.

Select **异地组网 · 自动选路** for isolated networks. Start the host and choose **添加手机**. Scan the single-use, two-minute invitation from the Android app. The phone pins the PC public key and stores a device credential protected by Android Keystore. Use **已配对设备** on the PC to revoke a device. Browser and legacy clients use **临时连接**. Network and encoder options are under **高级设置**. The native listener uses the next TCP port (default 8767). LAN and EasyTier endpoints are probed when both were included at enrollment. The controller can retry the other path after ICE or video failure.

To black out physical displays or unlock a locked PC from your phone, see the [privacy screen and Windows sign-in guide](docs/mobile-1.2.md) (Chinese).

## Quick start

The AstraFerry launcher is `remote-input.exe`. For compatibility with existing installations, filenames keep the `remote-input` prefix and some installation paths contain `RemoteInput`. Keep these names so the launcher can locate its components.

Build the project or obtain a complete Windows package. Keep these components together:

```text
remote-input.exe              Windows launcher
remote-input-host.exe         Video, audio, and session host
remote-input-bridge.exe       Windows input component
remote-input-capture.exe      Native DXGI/D3D11/MF zero-copy capture & H.264 encoder (video needs no FFmpeg)
remote-input-privacy.exe      Privacy screen component
remote-input-rendezvous.exe   Self-hosted cross-network pairing server (optional)
ffmpeg.exe                    Opus audio & VP8 compatibility encoder (required only for audio/VP8)
easytier/                     Windows Mesh VPN core and companion DLL (optional)
remote-input-android.apk      All-in-one Android client with EasyTier VPN (optional)
```

1. Connect the PC and phone to the same trusted network. Open `remote-input.exe`, choose **LAN (局域网)**, and select the active Wi-Fi/Ethernet adapter's IPv4 address.
2. Choose a picture preset. Start with **Smooth · 720p / 60 FPS (流畅 · 720p / 60帧)** and **Automatic (自动选择)** encoding.
3. Enable audio streaming, permission to mute the PC, and the privacy screen as needed, then start the host.
4. Open the complete address shown by the launcher in the phone browser and enter the pairing code. Chrome is a useful starting point on the phone.
5. Bring the program you want to control to the foreground on the PC. Finish with **Disconnect (断开)** on the phone or **Stop (停止)** on the PC.

`127.0.0.1` is only for testing on the PC itself; a phone cannot use it to reach the PC. Use the address and port printed by the host. Treat the pairing code as a control credential and share it only with someone you authorize. Each host accepts one controller at a time.

FFmpeg is absent from the repository. The optional `-FetchComponents` switch and the signing candidate build verify downloaded binaries. For all modes, choose a Windows build from the [official FFmpeg download page](https://ffmpeg.org/download.html#build-windows) with `gdigrab`, `libx264`, `libvpx`, and `libopus`. NVIDIA encoding also needs `h264_nvenc` and a compatible driver. You can put FFmpeg on PATH or select it with `--ffmpeg <path>`.

## Higher frame rates and picture quality

Choose a quick preset in the PC launcher, or open **Advanced Settings (高级设置)** to independently configure **Resolution (`720p / 900p / 1080p / 1440p 2K`)**, **Frame rate (`30 / 45 / 60 / 90 / 120 FPS`)**, **Target bitrate (`2.5–30 Mb/s`)**, and **Encoder (`Automatic / Software / VP8`)**. Editing any individual field automatically updates the top preset selector to a matching preset or **Custom (自定义)** without locking the encoder. Restart the host to apply changes; already-paired phones do not need to re-scan.

| Preset | CLI name | Maximum frame size/rate | Target video bitrate | Use case |
| --- | --- | --- | --- | --- |
| Smooth | `balanced` (default) | 1280×720 / 60 FPS | 5000 kb/s | Responsive game controls |
| Clear | `quality` | 1920×1080 / 60 FPS | 12000 kb/s | Better text and detail on a good connection |
| Ultra 2K | `ultra` | 2560×1440 / 60 FPS | 20000 kb/s | High-detail 2K streaming over LAN / fast P2P |
| Data saver | `data-saver` | 1280×720 / 30 FPS | 2500 kb/s | Lower bandwidth use |
| Compatible | `compatible` | 1280×720 / 30 FPS | 3000 kb/s | Defaults to VP8 for troubleshooting H.264 compatibility |
| Custom | `custom` | 320–2560 (even) / 1–120 FPS | 100–40000 kb/s | Independently combine resolution, high-refresh FPS, bitrate, and encoder |

The desktop's aspect ratio is preserved; these are upper bounds. Ultrawide, multiple-monitor, and portrait desktops can produce different frame sizes. Bitrates exclude audio and protocol overhead. A 60/90/120 FPS setting is a target, not a guarantee: the monitor refresh rate, game frame rate, network, and receiver hardware decode capabilities (verified via `decodingInfo()` before advertising H.264 Level 5.1/5.2) all matter.

**Automatic** encodes test frames and prefers the **native zero-copy GPU pipeline (`remote-input-capture.exe`: DXGI Desktop Duplication + D3D11 GPU scaling/NV12 conversion + Windows Media Foundation GPU H.264 across NVIDIA / AMD / Intel GPUs, requiring no FFmpeg for video)**, falling back automatically to FFmpeg `h264_nvenc` / `h264_mf`, software H.264 (native MF software / `libx264`), and VP8. **Software (软件编码)** skips hardware encoders and prefers native software H.264 or `libx264` (with VP8 fallback); **VP8 compatibility (VP8 兼容)** forces FFmpeg VP8.

The receiver's codec and decoding capabilities also participate in negotiation. If the browser does not support the requested H.264 preset, a verified VP8 path can be selected. An active H.264 session can also try its verified software H.264 fallback after a hardware encoder failure. On `WinSta0\Winlogon` secure desktop, the native capturer automatically switches to GDI-to-D3D11 capture while keeping GPU scaling/encoding and remote cursor overlay active.

If a higher preset causes stutter, return to Smooth and check the actual frame rate and network information under **⋯** on the phone. A relayed cross-network connection also depends on server bandwidth. Use the frame rate your PC, connection, and phone can sustain.

## Full screen and input

- **Touch (触屏):** tap and drag directly on the picture. Coordinate mapping excludes letterboxed areas around it.
- **Aim lock (锁视角):** a center reticle stays fixed while swipes anywhere on the picture send relative movement. Hold WASD at the same time; the phone does not require a separate look pad. Desktop browsers can use pointer lock.
- **Layout (布局):** in full screen, move, add, remove, or rebind game buttons. Save the layout in the current browser or restore its defaults. Input pauses while editing.
- **Keyboard (键盘):** starts with common keys and shortcuts. **All (全部)** expands the full key set. Modifier keys support sticky operation.
- **Text (文字):** first tap the target text field in the PC picture, then choose **Keyboard → Text (键盘 → 文字)** to open the phone keyboard. Finish composing text and press **Send (发送)**. Text entry and game key events are handled separately.

The full-screen toolbar retains keyboard and mode controls. When the browser rejects system full screen, the interface fills the page instead. Layouts belong to the current browser and are removed when you clear its site data.

## Audio, host mute, and privacy screen

### Play PC audio on the phone

Enable **Stream PC audio (同传电脑声音)** in the launcher. If the browser blocks autoplay, select **⋯ → Enable phone audio (开启手机声音)**. The host captures PC playback, not the phone or PC microphone.

Audio and video share one WebRTC connection but use separate media streams, synchronization groups, and players. Interactive video is shown without additional waiting for audio buffering.

### Listen only on the phone

Enable **Allow phone to mute PC speakers (允许手机静音电脑扬声器)** in the launcher. Once audio streaming is ready, use **⋯ → Mute PC speakers (静音电脑扬声器)** on the phone. This is independent of phone playback. It mutes only the Windows default playback device, without changing its volume or the default output route.

Windows build 20348 and later use independent process-mix capture, which continues receiving audio when the playback endpoint is muted. Games launched by the host remain included. When audio streaming and host mute are enabled together, the host requires fresh independent audio data first; capture pauses or failures request restoration of PC sound. Older Windows versions and explicit `--audio-device` endpoint capture cannot guarantee this, so the host rejects enabling both permissions together. [Microsoft application audio capture](https://learn.microsoft.com/en-us/samples/microsoft/windows-classic-samples/applicationloopbackaudio-sample/)

Disabling mute, a normal disconnect, or a normal host exit restores the previous mute state. An already-muted PC remains muted afterward; a local manual unmute takes precedence over the remote option. Forced termination, removed devices, or an audio-service failure can prevent restoration. Check Windows sound settings in that case. Applications using a non-default output need that device checked separately.

### Display privacy

By default, AstraFerry uses a **zero-topology-change blackout curtain** (preserving native resolution, DPI scaling, multi-monitor window layout, and borderless/Flip-Model games without switching display adapters). Enable **Allow privacy screen (允许开启隐私屏)** in the launcher, then choose **⋯ → Enable PC blackout (开启电脑黑屏) → Confirm (确认开启)** on the phone. The host verifies capture exclusion (`WDA_EXCLUDEFROMCAPTURE`), covers every local monitor, and hides the physical cursor via `Magnification.dll` while keeping the cursor visible in the remote stream. [Microsoft window capture exclusion](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setwindowdisplayaffinity)

- **With the protected system service (recommended):** When **Support lock-screen PIN & UAC (支持锁屏输 PIN 与 UAC（系统服务）)** is enabled, the host launches its SHA-256-verified privacy helper directly with the service's inherited `TokenUIAccess`, enabling `ZBID_UIACCESS` above the Windows 11 Start Menu and Taskbar with no self-signed certificate. It also pre-arms synchronized curtains on both `WinSta0\Default` and `WinSta0\Winlogon`, keeping physical monitors black across UAC prompts and lock screens while the phone still views UAC or manually enters the Windows PIN (no credentials are stored).
- **Portable / non-service mode:** Covers ordinary desktops and hides the physical cursor with zero layout disruption. To also cover the Windows 11 Start Menu and Taskbar without installing the system service, run `.\privacy-win\install-uiaccess.ps1` once as Administrator (`.\privacy-win\uninstall-uiaccess.ps1` removes it). Non-service mode safely exits the curtain upon entering the secure desktop.
- **Virtual display cutout (optional):** If you specifically want to cut physical monitor signal (for example, to turn off monitor backlight), manually check **停用实体屏 · 仅保留虚拟显示器（可选）** in the launcher and use **仅使用虚拟显示器** on the phone. This requires installing the optional signed virtual display driver under **高级设置 → 显示与登录** and extending to one active virtual output; switching display topology may reflow multi-monitor windows or interrupt legacy exclusive-fullscreen games. See the [Chinese guide](docs/mobile-1.2.md) for virtual display and dedicated Mesh RDP details.

Turn off the privacy screen on the phone or press physical **Esc** on the PC (effective on both `Default` and `Winlogon` desktops in service mode). Disconnects, normal host exit, or sustained capture failures automatically remove the curtain and restore the local cursor. Unsupported Windows/capture environments refuse activation. Windowed or borderless games are recommended.

## Windows permission prompts

Once dedicated Mesh RDP sign-in is configured and the phone is paired, you can open **Windows 登录与管理** from the Android home screen or from the **⋯** menu in the remote control view. This uses built-in EasyTier together with [Microsoft Windows App](https://play.google.com/store/apps/details?id=com.microsoft.rdc.androidx) (or another trusted RDP client by copying the address). Windows sign-in and elevated sessions are handled directly by Windows. Enable or disable dedicated Mesh RDP under **高级设置 → 显示与登录** on the PC (requires Administrator approval). See the [Chinese guide](docs/mobile-1.2.md) for details.

Behavior on the Windows UAC prompt (“Do you want to allow this app to make changes to your device?”) and the lock screen (`WinSta0\Winlogon` secure desktop) depends on the host mode:

- **Portable / standard mode (without the system service):** Phone control pauses on the secure desktop and cannot display or confirm those prompts. Approve or unlock locally on the PC, or trigger elevated operations inside the dedicated Mesh RDP session above. After returning to the ordinary desktop, the host clears previous held input and recovers the session. [Microsoft UAC overview](https://learn.microsoft.com/en-us/windows/security/identity-protection/user-account-control/how-user-account-control-works)
- **Protected system service mode (with 支持锁屏输 PIN 与 UAC（系统服务） enabled):** The hardened `LocalSystem` host and input bridge follow the active desktop across `WinSta0\Default` and `WinSta0\Winlogon`, allowing the phone to view/confirm UAC prompts or manually enter the Windows PIN on the lock screen (no system passwords or PINs are stored; when the privacy curtain is active, physical displays stay black throughout).

A normal-permission host cannot control an administrator-level game. If the picture works but input pauses, stop the host and click **Reopen as administrator (以管理员身份重开)** on the PC. Approve locally, start the host again, and re-pair. [Microsoft SendInput permissions](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-sendinput)

The administrator launcher can **Choose game (选择游戏)** to authorize one executable locally. The phone can then confirm **⋯ → Launch authorized game (启动已授权游戏)**. It cannot supply another path or arguments. Any additional Windows prompt from the game or updater still needs local approval. Some games may reject simulated input.

## Cross-network connections and PWA

**The devices do not have to share a network.** Cross-network access requires a self-hosted HTTPS pairing service reachable by both devices, with TURN for paths that cannot connect directly. The repository includes the pairing service; it does not provide a hosted public address.

Select **Cross-network pairing (跨网配对)** in the launcher and enter the service address and host enrollment key. Open that service address on the phone and enter the host's single-use code. The host connects outward to the service, so you do not need to expose the PC listener directly to the internet. Codes expire or become invalid after use; obtain a new code after disconnecting.

Where supported, install the HTTPS page or add it to the home screen as a PWA. System keyboard access, pointer lock, full screen, and background behavior remain subject to browser restrictions. See the [deployment and local-only rehearsal guide](docs/cross-network.md) (Chinese).

### Without a public server: Mesh VPN mode (异地组网)

If you do not host a pairing server, select **Mesh VPN (异地组网)** in the launcher and connect both devices via **EasyTier**, **Tailscale**, **ZeroTier**, or **WireGuard**. The launcher automatically detects Mesh VPN adapters, generates a scannable QR code, and accepts CGNAT (`100.64.0.0/10`), private IPv4, and IPv6 ULA (`fc00::/7`) peers. On Android, install `dist/remote-input-android.apk` to scan/import EasyTier settings in one step. If a proxy TUN adapter (such as Clash/Mihomo) is active on the PC, turn it off or bypass the mesh subnet. See the [Mesh VPN guide](docs/mesh-vpn.md) (Chinese).

LAN mode uses HTTP by default for trusted networks. Supply `--tls-cert` and `--tls-key` for trusted HTTPS. WebRTC encrypts media and input, but the pairing page and signaling still need a trusted connection environment.

## Command-line usage

These examples run from the repository root. In a packaged application directory, use the corresponding executable names directly.

```powershell
# Local rehearsal: generated video and simulated input; no real keyboard/mouse actions
.\dist\remote-input-host.exe --dry-run --test-pattern

# LAN control: replace the IP with the PC's active private IPv4 address
.\dist\remote-input-host.exe --listen 192.168.1.23:8765 --profile balanced

# Clear preset, with phone audio and permission to mute PC speakers
.\dist\remote-input-host.exe --listen 192.168.1.23:8765 --profile quality --audio --allow-speaker-mute

# Fully decoupled custom video parameters
.\dist\remote-input-host.exe --listen 192.168.1.23:8765 --profile custom --width 1600 --fps 45 --bitrate 8000 --encoder auto
```

Other useful options: `--encoder auto|software|vp8`, `--ffmpeg <path>`, `--no-video`, `--privacy`, and `--relay <HTTPS service address>`. `--dry-run` alone has no live desktop picture; add `--test-pattern` for generated video. Disable rehearsal mode for real desktop control. Terminal **Ctrl+C** shuts down the host normally.

## Build from source

See the [Windows signing rehearsal](signpath/README.md). Cache modules for both `lan-host` and `scripts/winres` before building offline.

Install Rust/Cargo, Windows C++ build tools and SDK, the .NET Framework 4.x C# compiler, and Go 1.24 or later. Put the tools on PATH and run this in a Visual Studio x64 developer PowerShell:

```powershell
# Fetch & SHA-256-verify all external build components (FFmpeg, EasyTier Windows, Android JNI)
.\scripts\Fetch-Components.ps1 -All

# Build Windows components (or pass -FetchComponents directly)
.\build.ps1 -FetchComponents
```

Output goes to `dist` by default. Use `-OutputDirectory <directory>` for another destination, `-MirrorPrefix <https://...>` for a GitHub download mirror (all extracted binaries are still strictly SHA-256-verified), `-SkipRendezvous` to omit the pairing service, or `-Clean` to remove stale `remote-input*.exe` files before building (preserving `ffmpeg.exe`). After both Go modules are cached, offline builds continue to work with plain `.\build.ps1`.

To build a minimal pure-LGPL `ffmpeg.exe` (containing only `gdigrab`, `h264_mf`, `h264_nvenc`, `libvpx`, and `libopus`, avoiding GPL-3.0), trigger the manual GitHub Actions workflow `.github/workflows/build-lean-ffmpeg.yml`.

Release signing instructions for Android are in [android-client/README.md](android-client/README.md) (`.\scripts\Fetch-Components.ps1 -AndroidEasyTier` places the SHA-256-verified `libeasytier_android_jni.so` automatically).

```powershell
cargo test --workspace --offline
Push-Location .\lan-host
go test -count=1 ./...
go vet ./...
Pop-Location
node --test lan-host/web/video-offer.test.cjs lan-host/web/input-guard.test.cjs
powershell -NoProfile -ExecutionPolicy Bypass -File .\diagnostics\Test-ServiceProtection.ps1
```

Set `REMOTE_TEST_FFMPEG` to an FFmpeg executable to enable actual synthetic video/audio encoding tests. Native audio, the dedicated clock-window test, and real mute verification have separate opt-in environment variables (the mute test briefly changes device state).

## Troubleshooting

| Symptom | Check first |
| --- | --- |
| Phone cannot open the page | Use the active PC adapter's address, not `127.0.0.1`; check Windows Firewall (`Allow Firewall` in launcher), proxy TUN adapters, and Wi-Fi client isolation |
| Timeout on campus, hotel, or corporate Wi-Fi | Many public/campus Wi-Fi networks enforce AP client isolation. Try the **IPv6** address in the launcher dropdown, enable PC **Mobile Hotspot** (built-in shortcut in launcher), or switch to **Mesh VPN (异地组网)** ([guide](docs/mesh-vpn.md)) |
| Colored test pattern instead of the desktop | Disable rehearsal mode, restart the real host, and pair again |
| Stutter or fewer frames than requested | Lower the preset and check actual FPS, network round trip, and receive buffering under **⋯** |
| Game picture works but controls do not | Check administrator permissions and whether the game accepts simulated input |
| No phone sound | Press **Enable phone audio (开启手机声音)**; check phone media volume and PC playback |
| Host mute is unavailable | Wait for independent audio capture to be ready; check the OS version, devices, and host messages |

After updating, stop the old host, start the new build, refresh the phone page, and pair again. **⋯ → Copy connection diagnostics (复制连接诊断)** produces diagnostics without pairing codes, tokens, or IP addresses. Receive-buffer time is only one part of end-to-end picture latency.

## Repository and future work

| Directory | Contents |
| --- | --- |
| `core` | Rust input protocol, deduplication, held state, and disconnect cleanup |
| `host-win` | Windows scan-code, relative mouse, text injection, and active-desktop tracking |
| `capture-win` | Zero-dependency Rust native capture & encoder (DXGI Desktop Duplication + D3D11 VideoProcessor GPU scale + Media Foundation zero-copy H.264 + privacy cursor overlay + Winlogon GDI fallback) |
| `lan-host` | Modular Go/Pion host (`connection`, `server`, `session`, `desktop_gate`, `media`, `capture`, `audio`, `speakermute`, `rendezvous`) and modular web console (`web/app-*.js`) |
| `launcher` | Modular Windows launcher (UI, decoupled video settings, network/firewall, EasyTier, verified component downloader, QR pairing, and service pipe client) |
| `scripts` | SHA-256-verified external component fetcher (`Fetch-Components.ps1`) |
| `service-win` | Hardened Windows `LocalSystem` service (strict ACLs, SHA-256 verification, and kill-on-close JobObject) |
| `privacy-win` | Local privacy screen helper (default dual-desktop UIAccess curtain + cursor hiding / optional virtual display cutout) and UIAccess install/uninstall scripts |
| `setup` | Virtual display driver, dedicated mesh RDP firewall, and protected system service installer |
| `android-client` | All-in-one Android client with built-in EasyTier VPN, pinned TLS, Keystore credentials, and offline WebView console |
| `diagnostics` | Service protection, crash-cleanup, and secure-desktop verification scripts |
| `docs` | Networking, deployment, security review, and protocol documentation ([index](docs/README.md)) |

Keys, buttons, and wheel events use a reliable channel. Mouse motion uses a separate unreliable low-latency channel, keeping release events reliable without accumulating old movement. [Input protocol v1](docs/input-protocol-v1.md) (Chinese)

Capture defaults to native DXGI Desktop Duplication + D3D11 GPU scaling on the primary monitor (automatically switching to GDI-to-D3D11 on secure desktops), and absolute input maps to the primary monitor. Virtual-only privacy mode switches capture to the virtual monitor and rechecks the primary display on return. Built-in native Opus audio encoding (removing FFmpeg for audio too), other host operating systems, native iOS clients, gamepads, clipboard synchronization, and file transfer are future work, not implemented features.

## Security and license

- **License:** Source code in this repository is licensed under the [Mozilla Public License Version 2.0 (MPL-2.0)](LICENSE).
- **Third-party notices:** See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) for licenses and upstream links of all dependencies and optional binaries.
- **Security policy:** See [SECURITY.md](SECURITY.md) and the [1.4.0 security audit record](docs/security-review-1.4.0.md) for architecture boundaries, known limitations, and vulnerability reporting.
