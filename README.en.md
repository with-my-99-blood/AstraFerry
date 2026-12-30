![AstraFerry 星渡](brand/banner.png)

# AstraFerry

[简体中文](README.md) · **English** · [Downloads](https://github.com/with-my-99-blood/AstraFerry/releases) · [Code signing policy](CODE_SIGNING.md) · [Privacy and removal](PRIVACY.md) · [Security](SECURITY.md)

Stream a Windows desktop to an Android device or a web browser. Use your phone as a touchscreen, type with its keyboard, or play a PC game with custom controls. You can hold a movement key with one thumb while aiming with the other.

**Start with a Windows x64 PC and a phone browser on the same trusted network.** Standard desktop control needs no administrator mode, system service, virtual display driver or VPN. Windows may ask about firewall access.

**The source tree is a 1.6.0 preview.** The [stable release](https://github.com/with-my-99-blood/AstraFerry/releases/tag/v1.5.2) includes Windows 1.5.2 and Android 1.5.0. The [gamepad and gyro controls](#gamepad-and-gyro-preview) require the new builds. Check [Releases](https://github.com/with-my-99-blood/AstraFerry/releases) for available builds and checksums. [What changed in 1.5.0](docs/release-1.5.0.md) · [Controls and language settings](QuickStart.md#controls-in-152)

[Quick start](#quick-start) · [Android](#pair-an-android-device) · [Remote access](#connect-from-another-network) · [Touch controls](#touch-controls) · [Video settings](#video-settings) · [Troubleshooting](#troubleshooting) · [Build](#build-from-source)

## Quick start

1. Download the [Windows x64 ZIP](https://github.com/with-my-99-blood/AstraFerry/releases). Compare its SHA-256 with the release notes. Extract the entire archive into a new folder and open `remote-input.exe`. Keep the other files alongside it.
2. Choose **LAN (局域网)**. Under **Advanced settings (高级设置)**, select the PC's Wi-Fi or Ethernet address on the network shared with your phone.
3. Start with **Smooth (流畅 · 720p / 60帧)** and **Automatic (自动选择)**. Click **Start host (启动主机)**.
4. Click **Temporary connection (临时连接)**. Open the full address shown by the launcher in your phone's browser and enter the pairing code. Chrome on Android is a good starting point.
5. Tap a desktop icon to check the connection. For a game, bring its window to the foreground on the PC and open the game controls in full screen on the phone. To finish, choose **Disconnect (断开)** or **Stop (停止)** on the host.

> **Before connecting**
> Use only a PC you own or have permission to control. A pairing code grants control of the desktop. Keep it private. The host accepts one controller at a time. LAN pairing uses HTTP by default, so keep it on a trusted network and do not forward the host port to the internet.

**Upgrading?** Stop the old host first. For standard control, leave PIN and UAC unchecked. To continue using the optional Windows service, uninstall the old service and install it again from the new folder. This updates the protected copy of the host and its helpers.

**Windows signing.** The project's Windows executables for 1.5.2 are unsigned. The [signing policy](CODE_SIGNING.md) describes how future signed releases will be built and reviewed.

## Pair an Android device

The Android app remembers a paired PC and includes EasyTier. It requires Android 8 or later on ARM64. For the stable release, keep Android 1.5.0 and update Windows to 1.5.2. This includes the fix for HTTP 400 during registration with a self-hosted pairing service. LAN control skips the built-in VPN. Use a browser for temporary access.

1. Start the host. When it shows **Waiting for a connection (等待连接)**, click **Add phone (添加手机)**.
2. In the app, choose **Scan QR (扫码导入)**. Keep the QR window open until pairing finishes. The code expires after two minutes and works once. It can contain private network settings.
3. For later sessions, start the host and tap **Connect and control (连接并控屏)** on Android.
4. To revoke access, open **Paired devices (已配对设备)** on the PC. Forgetting a PC on the phone clears only the local record.

## Connect from another network

### Use a mesh VPN

Choose **Mesh VPN (异地组网 · 自动选路)** on Windows. For EasyTier, click **Connect and start (组网并启动)** and review the system prompts. Choose **Continue** to remember new public peers on this PC, or set your own under **Advanced**. [Privacy details](PRIVACY.md)

Pair Android as described above and allow the VPN connection when prompted. If you already run EasyTier, check that the network name and secret match on both devices.

EasyTier 2.6.4 for Windows needs `Packet.dll`, which the public Windows ZIP omits. Under **Advanced settings → Component manager (高级设置 → 组件管理)**, select **Download official package (一键下载官方包)** to fetch and verify the files. Alternatively, extract the [upstream release](https://github.com/EasyTier/EasyTier/releases/tag/v2.6.4) and select `easytier-core.exe` with **Choose program (选择程序)**.

You can also connect both devices through Tailscale, ZeroTier or WireGuard and select the corresponding adapter. See the [mesh VPN guide](docs/mesh-vpn.md) (Chinese).

### Host your own pairing service

Run `remote-input-rendezvous.exe` behind HTTPS and configure TURN for connections that need a relay. In **Cross-network pairing (跨网配对)**, enter the service URL and host enrollment key. Open the same URL on the phone and enter the single-use code. The PC connects outward to your service. AstraFerry does not operate a public pairing server.

Supported browsers can install the HTTPS page as a PWA. See the [deployment guide](docs/cross-network.md) (Chinese).

## Touch controls

| To do this | On your phone |
| --- | --- |
| Open a file | In **Touch (触屏)** mode, tap twice quickly at the same spot. Drag to move an item. |
| Move and look around | Turn on **Aim lock (锁视角)**. Hold a movement key and swipe across the picture with another finger. |
| Charge and aim | Hold the attack button, slide the same finger to adjust your aim, then lift it to release. |
| Customize game buttons | In full screen open **⋯ → Edit game layouts**. Add, move or rebind buttons, choose a round or square shape, and adjust **Opacity (不透明度)**. Save when finished. |
| Use keyboard shortcuts | Open **Keyboard (键盘)** and choose **All (全部)** for the full keyboard. Tap a modifier to keep it active. |
| Type with the phone keyboard | Focus a text field on the PC, choose **Type (输入法)** for live input or **Draft (草稿)** to compose and then tap **Send (发送)**. |

Use **Controls and layouts** on Android to edit offline. Keep up to 20 profiles with 18 controls each. Copy a layout code under **Import and export** to move controls between devices. Video keeps its original aspect ratio. Controls can sit in unused margins. Hold a game button and drag to aim, or double-tap to open a desktop item.

Use **⋯ → Lock landscape** where supported. Drag the collapsed toolbar to a corner. **Performance overlay** shows available decode and network metrics. Network round-trip time alone cannot measure touch-to-display latency. Set quality and frame rate on the PC.

Input pauses while you edit a layout. Clearing browser site data removes saved layouts. If a browser blocks full screen, the controls expand to fill the page.

## Gamepad and gyro preview

Build both the 1.6.0 Windows host and Android app, or open the updated host page in a compatible browser. Both features start off.

1. **Try gyro aiming first.** On a paired Android phone, open **⋯ → Gamepad & motion → Gyro aiming**. Tap **Calibrate at rest** with the phone still. Close the menu and hold the right mouse button while turning the phone. The default relative mouse output works without a gamepad or virtual controller driver. Adjust gain, invert Y or turn off **Only while aiming** for continuous aiming.
2. **Pair a controller with the phone** over Bluetooth or USB. On a Windows PC with a compatible ViGEmBus installation, enable **Gamepad forwarding** before starting a normal session. The CLI flag is `--gamepad`. Demo and system service modes disable forwarding. Tap **Forward gamepad**, press and release a button, and center both sticks. Check intermediate LT and RT values and adjust the stick dead zone. Open `joy.cpl` on Windows to inspect the virtual Xbox 360 controller.
3. **Fine-tune in game.** Squeeze LT about a quarter of the way to activate gyro aiming. For games that reject mixed mouse and controller input, enable **Use right stick output**. Web controllers require standard mapping. Browser motion input requires a secure context and may require permission.

[ViGEmBus has reached end of life](https://docs.nefarius.at/projects/ViGEm/End-of-Life/). AstraFerry leaves driver installation to the user and ships no ViGEm components. Other applications can see the virtual controller. Review driver risks and game rules. Hardware and game compatibility still need [device testing](docs/controller-1.6.0.md#device-checklist).

## Video settings

Start with **Smooth**. For sharper text, try **Clear**. If motion stutters, check the actual frame rate and network round trip under **⋯** before increasing the bitrate. In **Advanced settings**, adjust resolution, frame rate, bitrate and encoder independently, then restart the host.

| Preset | CLI name | Maximum frame size/rate | Target video bitrate | Use case |
| --- | --- | --- | --- | --- |
| Smooth | `balanced` (default) | 1280×720 / 60 FPS | 5000 kb/s | Responsive game controls |
| Clear | `quality` | 1920×1080 / 60 FPS | 12000 kb/s | Better text and detail on a good connection |
| Ultra 2K | `ultra` | 2560×1440 / 60 FPS | 20000 kb/s | High-detail 2K streaming over LAN / fast P2P |
| Data saver | `data-saver` | 1280×720 / 30 FPS | 2500 kb/s | Lower bandwidth use |
| Compatible | `compatible` | 1280×720 / 30 FPS | 3000 kb/s | Defaults to VP8 for troubleshooting H.264 compatibility |
| Custom | `custom` | 320–2560 px wide (even) / 1–120 FPS | 100–40000 kb/s | Independently combine resolution, high-refresh FPS, bitrate, and encoder |

The host preserves the desktop aspect ratio. The table gives upper limits. Actual frame rates depend on the game, monitor, encoder, network and receiving device. Allow extra bandwidth for audio and protocol overhead.

- **Automatic (自动选择)** tests available encoders and prefers native H.264 capture using DXGI, D3D11 and Media Foundation. It can fall back to FFmpeg or software encoding.
- **Software (软件编码)** skips hardware encoders. Try it if the GPU encoder fails.
- **VP8 compatibility (VP8 兼容)** uses FFmpeg. Try it if the browser cannot decode the H.264 stream.

Native H.264 video can run without FFmpeg. Audio, VP8 and some fallback paths need it. For a custom build, put `ffmpeg.exe` alongside the host, add it to PATH or specify `--ffmpeg <path>`. See [FFmpeg builds for Windows](https://ffmpeg.org/download.html#build-windows).

## Audio and privacy

### Listen on your phone

Enable **Stream PC audio (同传电脑声音)** before starting the host. On the phone, select **⋯ → Enable phone audio (开启手机声音)** if playback does not start. The host streams system playback and leaves the microphone alone. Video continues while audio buffers.

To silence the PC, enable **Allow phone to mute PC speakers (允许手机静音电脑扬声器)** and then select **⋯ → Mute PC speakers (静音电脑扬声器)**. This affects the default playback device. Streaming while muted requires independent process audio capture on Windows build 20348 or later. An explicit `--audio-device` selection uses endpoint capture and disables this combination.

A normal disconnect restores the previous mute state. If the host crashes or the output device changes, check Windows sound settings.

### Hide the local display

Enable **Allow privacy screen (允许开启隐私屏)** on the PC. On the phone choose **⋯ → Enable PC blackout (开启电脑黑屏) → Confirm (确认开启)**. The default mode covers local displays while preserving the monitor layout. The remote controller still sees the desktop. Check the physical screens before opening sensitive content.

**Press Esc on the physical keyboard to exit privacy mode.** You can also turn it off from the phone.

To disable physical outputs, install the optional virtual display driver under **Advanced settings → Display and sign-in (高级设置 → 显示与登录)**. Enable **停用实体屏 · 仅保留虚拟显示器（可选）** and select **仅使用虚拟显示器** on the phone. Switching displays can move windows or interrupt exclusive full-screen games. See the [display and sign-in guide](docs/mobile-1.2.md) (Chinese).

## Windows permission prompts

Portable mode pauses remote control at the Windows lock screen and secure UAC prompts. Unlock the PC or approve the prompt locally to resume.

The optional **Support lock-screen PIN and UAC (支持锁屏输 PIN 与 UAC（系统服务）)** service runs as `LocalSystem`. It lets an authorized controller see and interact with the secure desktop. Enable it only if you need this access and trust every paired device. Review the [privacy and removal instructions](PRIVACY.md) first.

Once dedicated Mesh RDP sign-in is configured and the phone is paired, you can open **Windows 登录与管理** from the Android home screen or from the **⋯** menu in the remote control view. This uses built-in EasyTier together with [Microsoft Windows App](https://play.google.com/store/apps/details?id=com.microsoft.rdc.androidx) (or another trusted RDP client by copying the address). Windows sign-in and elevated sessions are handled directly by Windows. Enable or disable dedicated Mesh RDP under **高级设置 → 显示与登录** on the PC (requires Administrator approval). See the [Chinese guide](docs/mobile-1.2.md) for details.

A host running with standard permissions cannot control a game running as administrator. Try returning to a standard window first. If elevated control is essential, stop the host and click **Reopen as administrator (以管理员身份重开)** on the PC. Approve locally, start the host again, and re-pair. [Microsoft SendInput permissions](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-sendinput)

Version 1.5.0 removes remote game launch and the `--game` option. Start the game on the PC. Existing layouts still work. Some games may reject simulated input.

## Troubleshooting

Run **Check connection** on Windows or **Connection guide and checks** on Android. The controller shows a stage and a remedy after a failed pairing attempt. Share the safe report with the app version and steps to reproduce. Keep raw logs, QR codes, addresses and network secrets private. Local checks cannot prove the phone can reach the PC.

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

## Command-line usage

These examples run from the repository root. In a packaged application directory, use the corresponding executable names directly.

```powershell
# Local rehearsal: generated video and simulated input; no real keyboard/mouse actions
.\dist\remote-input-host.exe --dry-run --test-pattern

# LAN control: replace the IP with the PC's active private IPv4 address
.\dist\remote-input-host.exe --listen 192.168.1.23:8765 --profile balanced

# Clear preset, with phone audio and permission to mute PC speakers
.\dist\remote-input-host.exe --listen 192.168.1.23:8765 --profile quality --audio --allow-speaker-mute

# Choose width, frame rate, bitrate and encoder separately
.\dist\remote-input-host.exe --listen 192.168.1.23:8765 --profile custom --width 1600 --fps 45 --bitrate 8000 --encoder auto
```

Other useful options: `--encoder auto|software|vp8`, `--ffmpeg <path>`, `--no-video`, `--privacy`, and `--relay <HTTPS service address>`. `--dry-run` alone has no live desktop picture; add `--test-pattern` for generated video. Disable rehearsal mode for real desktop control. Terminal **Ctrl+C** shuts down the host normally.

## Build from source

See the [Windows signing rehearsal](signpath/README.md). Cache modules for both `lan-host` and `scripts/winres` before building offline.

Install Rust/Cargo, Windows C++ build tools and SDK, the .NET Framework 4.x C# compiler, and Go 1.24 or later. Put the tools on PATH and run this in a Visual Studio x64 developer PowerShell:

```powershell
# Build Windows and fetch verified FFmpeg and EasyTier components
.\build.ps1 -FetchComponents
```

Output goes to `dist` by default. Use `-OutputDirectory <directory>` for another destination, `-MirrorPrefix <https://...>` for a GitHub download mirror (all extracted binaries are still strictly SHA-256-verified), `-SkipRendezvous` to omit the pairing service, or `-Clean` to remove stale `remote-input*.exe` files before building (preserving `ffmpeg.exe`). After both Go modules are cached, offline builds continue to work with plain `.\build.ps1`.

For a smaller FFmpeg build, see the manual [FFmpeg build workflow](.github/workflows/build-lean-ffmpeg.yml).

Release signing instructions for Android are in [android-client/README.md](android-client/README.md) (`.\scripts\Fetch-Components.ps1 -AndroidEasyTier` places the SHA-256-verified `libeasytier_android_jni.so` automatically).

```powershell
cargo test --workspace --offline
Push-Location .\lan-host
go test -count=1 ./...
go vet ./...
Pop-Location
node --test lan-host/web/video-offer.test.cjs lan-host/web/input-guard.test.cjs lan-host/web/pointer.test.cjs lan-host/web/layout.test.cjs lan-host/web/connection-check.test.cjs lan-host/web/gamepad.test.cjs lan-host/web/gyro.test.cjs lan-host/web/devices.test.cjs
powershell -NoProfile -ExecutionPolicy Bypass -File .\diagnostics\Test-ServiceProtection.ps1
```

Set `REMOTE_TEST_FFMPEG` to an FFmpeg executable to enable actual synthetic video/audio encoding tests. Native audio, the dedicated clock-window test, and real mute verification have separate opt-in environment variables (the mute test briefly changes device state).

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
    Session -->|"Optional gamepad snapshots"| Pad["ViGEmBus · Virtual Xbox 360 controller"]
    Media --> FFmpeg
    Session --> Privacy
    Service -.->|"Protected Runtime Host (Lock PIN / UAC)"| Host
```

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

Capture defaults to native DXGI Desktop Duplication + D3D11 GPU scaling on the primary monitor (automatically switching to GDI-to-D3D11 on secure desktops), and absolute input maps to the primary monitor. Virtual-only privacy mode switches capture to the virtual monitor and rechecks the primary display on return. Built-in native Opus audio encoding (removing FFmpeg for audio too), other host operating systems, native iOS clients, controller rumble, clipboard synchronization, and file transfer are future work, not implemented features.

## Security and license

- **License:** Source code in this repository is licensed under the [Mozilla Public License Version 2.0 (MPL-2.0)](LICENSE).
- **Third-party notices:** See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) for licenses and upstream links of all dependencies and optional binaries.
- **Security policy:** See [SECURITY.md](SECURITY.md) and the [1.4.0 security audit record](docs/security-review-1.4.0.md) for architecture boundaries, known limitations, and vulnerability reporting.
