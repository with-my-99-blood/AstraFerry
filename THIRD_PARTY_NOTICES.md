# Third-Party Notices

This project (**AstraFerry / 星渡**) is licensed under the **Mozilla Public License Version 2.0 (MPL-2.0)**. See [LICENSE](LICENSE) for the full text.

This inventory covers bundled components and optional external programs. The Windows signing candidate includes Go module license texts in `licenses/Go-dependencies.txt`. Each component remains subject to its own license terms.

---

## Go Dependencies (`lan-host/go.mod`)

| Component | License | Upstream |
| --- | --- | --- |
| Pion WebRTC (`github.com/pion/webrtc/v4`, `interceptor`, `rtp`, `datachannel`, `dtls/v3`, `ice/v4`, `logging`, `mdns/v2`, `randutil`, `rtcp`, `sctp`, `sdp/v3`, `srtp/v3`, `stun/v4`, `transport/v5`, `turn/v5`) | MIT | https://github.com/pion/webrtc |
| `github.com/google/uuid` | BSD-3-Clause | https://github.com/google/uuid |
| `github.com/wlynxg/anet` | MIT | https://github.com/wlynxg/anet |
| Go `golang.org/x/sys`, `golang.org/x/crypto`, `golang.org/x/net`, `golang.org/x/time` | BSD-3-Clause | https://cs.opensource.google/go/x |

## Android Dependencies (`android-client/app/build.gradle.kts`)

| Component | License | Upstream |
| --- | --- | --- |
| AndroidX (`core-ktx`, `appcompat`, `activity-ktx`) | Apache-2.0 | https://source.android.com/ |
| Material Components for Android (`com.google.android.material`) | Apache-2.0 | https://github.com/material-components/material-components-android |
| Kotlinx Coroutines (`kotlinx-coroutines-android`) | Apache-2.0 | https://github.com/Kotlin/kotlinx.coroutines |
| ZXing (`com.google.zxing:core`) & `zxing-android-embedded` | Apache-2.0 | https://github.com/zxing/zxing · https://github.com/journeyapps/zxing-android-embedded |

## Windows build-only dependencies

The isolated [resource tool](https://github.com/with-my-99-blood/AstraFerry/blob/main/scripts/winres/go.mod) uses [tc-hib/winres](https://github.com/tc-hib/winres/tree/v0.3.1) (0BSD), nfnt/resize (ISC) and golang.org/x/image (BSD-3-Clause). Only the generated version resource is linked into the Go programs.

## Rust core, Windows input bridge and capture

The Rust workspace (`remote-input-core`, `remote-input-win`, `remote-input-capture`) uses only the Rust standard library and direct Win32 FFI bindings, with zero third-party crates.

## Bundled or Optional Native / System Components

### 1. Virtual Display Driver (`setup/vdd-x64-26.12.3.zip`, v26.12.3)
- **License:** MIT License
- **Upstream:** https://github.com/VirtualDrivers/Virtual-Display-Driver
- **Usage:** Embedded as an optional x64 driver archive in `remote-input-setup.exe`, installed only when explicitly requested by the user under Administrator approval, with SHA-256 and SignPath Foundation Authenticode signature verification.

- **Original archive:** [VirtualDisplayDriver-x64.Driver.Only.zip](https://github.com/VirtualDrivers/Virtual-Display-Driver/releases/download/26.12.3/VirtualDisplayDriver-x64.Driver.Only.zip), renamed without modification.
- **SHA-256:** `9238068c6288e05445381e7bfb111d71e1a554d44f5f9293d5156d181c83c066`. Verify with `Get-FileHash setup/vdd-x64-26.12.3.zip -Algorithm SHA256`.
- [MIT license and copyright notice](licenses/Virtual-Display-Driver.txt)

### 2. EasyTier (`easytier-core.exe`, `libeasytier_android_jni.so`, v2.6.4)
- **License:** GNU Lesser General Public License v3.0 (LGPL-3.0)
- **Upstream & Corresponding Source:** https://github.com/EasyTier/EasyTier (release tag `v2.6.4`)
- **Usage:**
  - On Windows, `easytier-core.exe` is an optional external binary invoked out-of-process by the launcher and is not committed to this source repository.
  - On Android, `libeasytier_android_jni.so` is dynamically loaded via JNI at runtime and is excluded from this Git repository (place the unmodified upstream `arm64-v8a` library at `android-client/app/src/main/jniLibs/arm64-v8a/libeasytier_android_jni.so` when building an APK locally).
  - Any release package that distributes EasyTier binaries must accompany them with this notice, the LGPL-3.0 license text, and the upstream source reference above.

### 3. Wintun (`wintun.dll`)
- **License:** The prebuilt DLL uses the WireGuard LLC Prebuilt Binaries License.
- **Upstream:** https://www.wintun.net/ · https://git.zx2c4.com/wintun
- **Usage:** Optional companion DLL used exclusively by `easytier-core.exe` on Windows. Not committed to this source repository. The legacy v1.4.0 Windows package includes the unmodified amd64 DLL from [Wintun 0.14.1](https://www.wintun.net/builds/wintun-0.14.1.zip) and its LICENSE.txt. DLL SHA-256: `e5da8447dc2c320edc0fc52fa01885c103de8c118481f683643cacc3220dafce`.

The Windows signing workflow omits EasyTier, Wintun and Packet.dll. The optional component manager retrieves the upstream package separately with user confirmation.

### 4. FFmpeg (`ffmpeg.exe`)
- **License:** GNU General Public License v2.0+ or LGPL-2.1+ (depending on the user's chosen build; builds containing `libx264` are GPL-2.0+)
- **Upstream:** https://ffmpeg.org/
- **Usage:** Invoked as an external child process for desktop/audio encoding. FFmpeg is **not** included in this source repository and can be fetched with `build.ps1 -FetchComponents` or in the signing workflow. Users obtain FFmpeg directly from official builds, and any redistribution bundling `ffmpeg.exe` must comply with the license of that specific FFmpeg build. When the Windows release package bundles `ffmpeg.exe` (gyan.dev `9.0.2-essentials_build`, built with `--enable-gpl --enable-version3`), it is accompanied by `licenses/GPL-3.0.txt` (GPL-3.0) and upstream source links at https://ffmpeg.org/download.html.

### 5. ViGEmBus (optional, user-installed, 1.6.0 preview)

The Windows host can communicate directly with an existing [ViGEmBus](https://github.com/nefarius/ViGEmBus) installation using its [published device interface](https://github.com/nefarius/ViGEmClient/blob/master/include/ViGEm/km/BusShared.h). No ViGEm driver, installer or client library is bundled or downloaded by AstraFerry. The upstream project has [ended maintenance](https://docs.nefarius.at/projects/ViGEm/End-of-Life/). This dependency applies only to virtual Xbox controller output.

### Packet.dll (Windows local tests only)
The verified EasyTier 2.6.4 x64 core imports Packet.dll. The local build option -LocalEasyTier copies the signed Npcap 1.79 DLL from an existing installation. Keep that output separate from public releases. See [Npcap redistribution terms](https://npcap.com/oem/redist).
