# Remote Input

[简体中文](README.md) · English

Current version: **2026.11.08.1**. [Quality, frame-rate, and latency validation](docs/quality-validation-2026-11-08.md) (Chinese).

Control an authorized Windows PC from a phone, tablet, or another computer. The project focuses on mobile game controls: hold WASD while swiping directly on the picture to look around, use a full keyboard or the phone's input method, and customize controls in full screen.

The current application is a **Windows host and launcher with a browser/PWA client**. Connect directly on a LAN, or use a self-hosted pairing service and TURN across networks. Native Android/iOS clients and a hosted public service are not provided yet.

The interface currently uses Chinese labels. This guide includes those labels alongside their English meanings.

## Features

- **Simultaneous keyboard and mouse input:** independent touch tracking, multitouch, physical key codes, left/right modifiers, F1–F24, and the numeric keypad.
- **Direct touch and relative aiming:** tap or drag the picture to control the desktop; swipe in aim mode to send relative movement. Desktop browsers also support pointer lock.
- **Full-screen controls:** open the keyboard, phone input method, or game controls without leaving full screen. Move, add, remove, and rebind buttons.
- **Quality and frame-rate presets:** up to 1080p / 60 FPS, with H.264 encoding and a VP8 compatibility mode.
- **Independent system audio:** video does not wait for audio buffering. Game response takes priority, so sound and picture may differ slightly in timing.
- **Host speaker mute and privacy screen:** control phone playback, host mute, and host blackout separately. Physical Esc on the PC exits the privacy screen.
- **Pairing and recovery:** LAN tokens, single-use cross-network codes, heartbeats, pause/recovery handling, and held-input cleanup on disconnect.

## Quick start

Build the project or obtain a complete Windows package. Keep these components together:

```text
remote-input.exe              Windows launcher
remote-input-host.exe         Video, audio, and session host
remote-input-bridge.exe       Windows input component
remote-input-privacy.exe      Privacy screen component
ffmpeg.exe                   Video/audio encoder (provided separately)
```

1. Connect the PC and phone to the same trusted network. Open `remote-input.exe`, choose **LAN (局域网)**, and select the active Wi-Fi/Ethernet adapter's IPv4 address.
2. Choose a picture preset. Start with **Smooth · 720p / 60 FPS (流畅 · 720p / 60帧)** and **Automatic (自动选择)** encoding.
3. Enable audio streaming, permission to mute the PC, and the privacy screen as needed, then start the host.
4. Open the complete address shown by the launcher in the phone browser and enter the pairing code. Chrome is a useful starting point on the phone.
5. Bring the program you want to control to the foreground on the PC. Finish with **Disconnect (断开)** on the phone or **Stop (停止)** on the PC.

`127.0.0.1` is only for testing on the PC itself; a phone cannot use it to reach the PC. Use the address and port printed by the host. Treat the pairing code as a control credential and share it only with someone you authorize. Each host accepts one controller at a time.

FFmpeg is not included in the source repository or downloaded by the build script. For all modes, choose a Windows build from the [official FFmpeg download page](https://ffmpeg.org/download.html#build-windows) with `gdigrab`, `libx264`, `libvpx`, and `libopus`. NVIDIA encoding also needs `h264_nvenc` and a compatible driver. You can put FFmpeg on PATH or select it with `--ffmpeg <path>`.

## Higher frame rates and picture quality

Choose a preset in the PC launcher, restart the host, and pair the phone again to apply it.

| Preset | CLI name | Maximum frame size/rate | Target video bitrate | Use case |
| --- | --- | --- | --- | --- |
| Smooth | `balanced` (default) | 1280×720 / 60 FPS | 5000 kb/s | Responsive game controls |
| Clear | `quality` | 1920×1080 / 60 FPS | 12000 kb/s | Better text and detail on a good connection |
| Data saver | `data-saver` | 1280×720 / 30 FPS | 2500 kb/s | Lower bandwidth use |
| Compatible | `compatible` | 1280×720 / 30 FPS | 3000 kb/s | VP8, for troubleshooting H.264 compatibility |

The desktop's aspect ratio is preserved; these are upper bounds. Ultrawide, multiple-monitor, and portrait desktops can produce different frame sizes. Bitrates exclude audio and protocol overhead. A 60 FPS setting is a target, not a guarantee: the source refresh rate, capture/encoding load, network, and phone decoder all matter.

**Automatic** encodes test frames and prefers NVIDIA NVENC H.264, followed by software H.264 and VP8 when unavailable. **Software (软件编码)** prefers CPU H.264, with VP8 fallback if no usable H.264 encoder is available. **VP8 compatibility (VP8 兼容)** forces VP8. NVIDIA NVENC is the current hardware path; other GPUs can use the software path.

The receiver's codec and decoding capabilities also participate in negotiation. If the browser does not support the requested H.264 preset, a verified VP8 path can be selected. An active H.264 session can also try its verified software H.264 fallback after a hardware encoder failure. Startup probing may take a few seconds; an encoder appearing in FFmpeg's list does not by itself prove the driver works. Hardware encoding reduces encoding CPU load, while capture still uses GDI rather than an entirely zero-copy pipeline.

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

### Black out the PC display

Enable **Allow privacy screen (允许开启隐私屏)** in the launcher, then use **⋯ → Enable PC privacy screen (开启电脑隐私屏)**. The host first verifies that its capture can exclude the black overlay, then covers the local monitors while leaving the remote picture visible.

Turn it off on the phone or press physical **Esc** on the PC. Disconnects, normal host exit, a switch to the secure desktop, or video capture failures remove the overlay. Unsupported Windows/capture environments refuse activation. Windowed or borderless games are recommended. [Microsoft window capture exclusion](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setwindowdisplayaffinity)

## Windows permission prompts

The Windows “Do you want to allow this app to make changes to your device?” prompt and the lock screen use the secure desktop. Phone control pauses there; this capture path cannot display or confirm those windows. Approve or unlock locally on the PC. The host clears previous held input and recovers after returning to the ordinary desktop. [Microsoft UAC overview](https://learn.microsoft.com/en-us/windows/security/identity-protection/user-account-control/how-user-account-control-works)

A normal-permission host cannot control an administrator-level game. If the picture works but input pauses, stop the host and click **Reopen as administrator (以管理员身份重开)** on the PC. Approve locally, start the host again, and re-pair. [Microsoft SendInput permissions](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-sendinput)

The administrator launcher can **Choose game (选择游戏)** to authorize one executable locally. The phone can then confirm **⋯ → Launch authorized game (启动已授权游戏)**. It cannot supply another path or arguments. Any additional Windows prompt from the game or updater still needs local approval. Some games may reject simulated input.

## Cross-network connections and PWA

**The devices do not have to share a network.** Cross-network access requires a self-hosted HTTPS pairing service reachable by both devices, with TURN for paths that cannot connect directly. The repository includes the pairing service; it does not provide a hosted public address.

Select **Cross-network pairing (跨网配对)** in the launcher and enter the service address and host enrollment key. Open that service address on the phone and enter the host's single-use code. The host connects outward to the service, so you do not need to expose the PC listener directly to the internet. Codes expire or become invalid after use; obtain a new code after disconnecting.

Where supported, install the HTTPS page or add it to the home screen as a PWA. System keyboard access, pointer lock, full screen, and background behavior remain subject to browser restrictions. See the [deployment and local-only rehearsal guide](docs/cross-network.md) (Chinese).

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

# Override individual preset targets
.\dist\remote-input-host.exe --listen 192.168.1.23:8765 --profile balanced --width 1600 --fps 60 --bitrate 8000
```

Other useful options: `--encoder auto|software|vp8`, `--ffmpeg <path>`, `--no-video`, `--privacy`, and `--relay <HTTPS service address>`. `--dry-run` alone has no live desktop picture; add `--test-pattern` for generated video. Disable rehearsal mode for real desktop control. Terminal **Ctrl+C** shuts down the host normally.

## Build from source

Install Rust/Cargo, Windows C++ build tools and SDK, the .NET Framework 4.x C# compiler, and Go 1.24 or later. Put the tools on PATH and run this in a Visual Studio x64 developer PowerShell:

```powershell
.\build.ps1
```

Output goes to `dist` by default. Use `-OutputDirectory <directory>` for another destination or `-SkipRendezvous` to omit the pairing service. The build script does not download or copy FFmpeg; provide it separately.

```powershell
cargo test --workspace --offline
Push-Location .\lan-host
go test ./...
go vet ./...
Pop-Location
```

Set `REMOTE_TEST_FFMPEG` to an FFmpeg executable to enable actual synthetic video/audio encoding tests. Native audio, the dedicated clock-window test, and real mute verification have separate opt-in switches. The mute test briefly changes device state; see the [validation notes](docs/validation-2026-11-07.md) (Chinese).

The browser video-capability selection tests can run with Node.js 20 or later, without installing frontend dependencies:

```powershell
node --test lan-host/web/video-offer.test.cjs
```

## Troubleshooting

| Symptom | Check first |
| --- | --- |
| Phone cannot open the page | Use the active PC adapter's address, not `127.0.0.1`; check the private-network firewall, guest Wi-Fi, and client isolation |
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
| `host-win` | Windows scan-code, relative mouse, and text injection |
| `lan-host` | Go/Pion sessions, video/audio, pairing service, and web/PWA client |
| `launcher` | Windows launcher |
| `privacy-win` | Local privacy screen component |
| `docs` | Protocol, deployment, and validation notes |

Keys, buttons, and wheel events use a reliable channel. Mouse motion uses a separate unreliable low-latency channel, keeping release events reliable without accumulating old movement. [Input protocol v1](docs/input-protocol-v1.md) (Chinese)

The host currently captures through Windows GDI and may include the whole multiple-monitor virtual desktop. DXGI/WGC capture, other host operating systems, native mobile clients, gamepads, clipboard synchronization, and file transfer are future work, not implemented features.
