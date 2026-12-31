<div align="center">

<img src="brand/banner.png" alt="AstraFerry 星渡" width="100%" />

# 星渡 AstraFerry

**开源免费的手机控制 Windows 电脑与远程游戏串流工具**  
一边按住 WASD，一边直接滑屏转视角；内置 EasyTier 异地组网、全屏自定义按键、声音同传与电脑隐私黑屏。

<p>
  <a href="https://github.com/with-my-99-blood/AstraFerry/releases/latest">
    <img src="https://img.shields.io/github/v/release/with-my-99-blood/AstraFerry?color=6366f1&label=Release" alt="Latest Release" />
  </a>
  <a href="https://github.com/with-my-99-blood/AstraFerry/releases">
    <img src="https://img.shields.io/github/downloads/with-my-99-blood/AstraFerry/total?color=0ea5e9&label=Downloads" alt="Total Downloads" />
  </a>
  <a href="https://github.com/with-my-99-blood/AstraFerry/stargazers">
    <img src="https://img.shields.io/github/stars/with-my-99-blood/AstraFerry?color=f59e0b&label=Stars" alt="GitHub Stars" />
  </a>
  <a href="LICENSE">
    <img src="https://img.shields.io/badge/License-MPL--2.0-22c55e" alt="License MPL-2.0" />
  </a>
  <img src="https://img.shields.io/badge/Platform-Windows%20%7C%20Android%20%7C%20PWA-1e293b" alt="Platform" />
</p>

<p>
  <b>简体中文</b> ·
  <a href="README.en.md">English</a> ·
  <a href="#立即下载与快速上手">下载与上手</a> ·
  <a href="#核心特性">核心特性</a> ·
  <a href="#安卓常用连接">异地组网</a> ·
  <a href="#160-预览的手柄与陀螺仪">1.6.0 手柄/陀螺仪</a> ·
  <a href="#排查问题">常见问题</a> ·
  <a href="docs/README.md">全部文档</a>
</p>

<p>
  <a href="LICENSE">License (MPL-2.0)</a> ·
  <a href="SECURITY.md">Security</a> ·
  <a href="CODE_SIGNING.md">Code signing policy</a> ·
  <a href="PRIVACY.md">Privacy policy</a>
</p>

</div>

> [!TIP]
> **完全开源免费 · 无广告 · 不限速。** 如果 **星渡 AstraFerry** 帮到你随时随地畅玩电脑游戏，欢迎顺手点击页面右上角的 **⭐ Star** 支持独立开发——你的每一个 Star 都是持续推进 **1.6.0 蓝牙手柄与陀螺仪瞄准**、原生音频等新特性的最大动力！

## 立即下载与快速上手

星渡让你用**手机、平板或另一台电脑**控制一台已授权的 Windows PC，当前提供 **Windows 主机与启动器 + 浏览器/PWA 客户端 + 安卓一体化客户端（内置 EasyTier 异地组网）**。同网可直接连接；异地或校园网可用「异地组网」（EasyTier / Tailscale / ZeroTier）或自建配对服务与 TURN。（原生 iOS 客户端与公网托管服务尚未提供。）

| 端 | 推荐版本 | 说明 | 获取方式 |
| --- | --- | --- | --- |
| **Windows 电脑主机（必装）** | `v1.5.3` | 完整解压到新目录，双击 `remote-input.exe` 即可启动 | [下载 Windows 1.5.3 (Releases)](https://github.com/with-my-99-blood/AstraFerry/releases/tag/v1.5.3) |
| **Android 手机端（推荐）** | `v1.5.3` | Android 8+ ARM64，内置 EasyTier 异地组网，扫码直连 | [下载 Android 1.5.3 (Releases)](https://github.com/with-my-99-blood/AstraFerry/releases/tag/v1.5.3) |
| **浏览器 / PWA（免装 App）** | 内置网页端 | 手机、平板或轻薄本打开网址直接控屏，无需安装客户端 | 启动主机后点 **「临时连接」** |

> 完整图文说明：[快速开始](QuickStart.md) · [1.5.0 更新和排障](docs/release-1.5.0.md) · [所有发行版本](https://github.com/with-my-99-blood/AstraFerry/releases)

### 3 步开始玩

1. **先在同一个可信网络试用。** 解压后打开 `remote-input.exe`，选择「局域网 → 启动主机」。普通控屏无需管理员模式、系统服务、虚拟屏驱动或 EasyTier；首次联网时可能需要确认防火墙提示。
2. **手机连上电脑。**
   - **安卓 App（推荐）**：电脑点 **「添加手机」**，手机端点 **「扫码导入」**，保持邀请窗口打开直到授权成功；
   - **浏览器免装**：电脑点 **「临时连接」**，用手机浏览器打开显示的地址并输入配对码（仅在可信网络使用临时 HTTP 连接，不要把主机端口暴露到公网）。
3. **打开游戏，调出顺手的按键。** 电脑切到游戏窗口，手机全屏打开「游戏键」默认就是 8 方向虚拟轮盘（顶部控制栏提供 **`按键 | 轮盘`** 胶囊一键切换），左手移动、右手滑屏转视角；画面保留原比例，自定义按键可摆在两侧留白处，画质、帧率和码率在电脑端随时调整。

<details>
<summary><b>下载校验、v1.5.3 更新说明与连接自检提示</b></summary>

- **v1.5.3** 默认采用 8 方向虚拟轮盘移动，并在全屏控制栏（打开「游戏键」后）与布局编辑器中新增 **`按键 | 轮盘`** 胶囊开关；同时包含 1.5.2 EasyTier 公共节点首次隐私提醒与 1.5.1 自建跨网配对修复。请同步更新 Windows 与 Android 1.5.3。
- Windows x64 自研程序目前未签名，下载后请核对发行页提供的 `SHA-256`，并把 ZIP 完整解压到新目录（勿直接覆盖旧目录残留文件）。
- 连接不顺时，电脑点 **连接自检**，手机首页点 **连接引导与自检**。如果已进入控制页但配对失败，可复制脱敏诊断结果。提 Issue 反馈时请附版本、连接方式和失败步骤，**切勿贴完整日志、二维码或地址**。

</details>

> [!NOTE]
> **1.6.0 源码预览（尚未正式打包）**：当前源码新增手机蓝牙手柄转发（双摇杆 / 模拟扳机）与陀螺仪辅助瞄准，详见 [设备要求与真机验收](docs/controller-1.6.0.md) 与 [下方 1.6.0 预览说明](#160-预览的手柄与陀螺仪)。普通玩家直接下载上方 **v1.5.3 正式版** 即可。

## 核心特性

- **专为游戏打造的多点触控与键鼠并发**：每个触点独立跟踪，支持边按 WASD 边滑屏转视角、完整物理键位、左右修饰键、F1–F24 和小键盘。
- **直接触屏与锁视角**：点按/拖拽画面控制桌面；锁视角后滑动画面任意位置发送相对移动，桌面浏览器还支持指针锁定。
- **全屏自定义按键布局**：全屏时仍可呼出键盘、手机输入法和游戏按键，自由移动、添加、删除、重绑并导入导出布局方案。
- **原生零拷贝硬编与解耦画质**：Rust 原生 DXGI + D3D11 + Media Foundation 零拷贝 H.264 管线（兼容 FFmpeg NVENC / 软编 / VP8 自动回退），支持快捷档位及独立组合分辨率（720p / 900p / 1080p / 1440p 2K）、帧率（30–120 FPS）与码率（2.5–30 Mb/s）。
- **独立声音同传、电脑静音与隐私黑屏**：视频不等待音频缓冲，优先保证游戏操作响应；手机可独立控制播放声音、静音电脑扬声器及开启电脑黑屏遮罩（电脑物理 `Esc` 随时退出隐私屏）。
- **异地组网与安全加固**：支持同网 ECDSA 公钥钉扎配对、内置 EasyTier 异地组网、跨网一次性码、连接心跳、断线防卡键释放，以及可选受保护系统服务支持锁屏输 PIN 与 UAC。

## 安卓常用连接

Windows 版 EasyTier 2.6.4 依赖官方包中的 `Packet.dll`（公开 ZIP 不二次分发该文件）。首次点击 **组网并启动**，或在 **高级设置 → 组件管理** 中点击 **一键下载官方包**，启动器会在确认后拉取 EasyTier v2.6.4 官方包、强制核对全部文件的 SHA-256 指纹并完成绑定（支持选填 HTTPS 加速前缀）；也可自行从 [EasyTier 官方发行页](https://github.com/EasyTier/EasyTier/releases/tag/v2.6.4) 获取完整包并在「高级设置 → 选择程序」指定 `easytier-core.exe`。局域网直连无需 EasyTier。

1. 同一网络先选 **局域网**。异地或校园网设备隔离时可选 **异地组网 · 自动选路**。没有虚拟网卡时，点 **组网并启动**，在电脑确认系统提示。首次使用已知公共节点时，点「继续启动」即可记住这些节点。也可在高级设置中换成自己的节点。若已手动启动 EasyTier，请确保网络名称和密钥与实际运行的网络一致。[了解公共节点能看到什么](PRIVACY.md)
2. 等主机启动并显示 **等待连接** 后，点 **添加手机**，在安卓 App 点 **扫码导入**。只有使用内置 EasyTier 时需要授权 VPN。保持二维码窗口打开直到授权完成。二维码两分钟有效，只能使用一次，内含组网信息，请勿分享。
3. 再次使用时，电脑需已启动主机，手机点 **连接并控屏**。撤销某部手机请在电脑打开 **已配对设备**。手机的“忘记”只清理本地配置。若更换电脑、丢失主机密钥或两条地址都变化，请重新添加。
4. 浏览器、旧版 App 和演练模式请点 **临时连接**。网卡、端口、编码和防火墙选项在 **高级设置**。

要让实体屏停用，或从手机登录已锁定的电脑，请先看 [1.2 隐私屏与 Windows 登录](docs/mobile-1.2.md)。

## 详细上手与组件说明

星渡的 Windows 启动器是 `remote-input.exe`。为兼容已有安装，程序文件仍使用 `remote-input` 前缀，部分安装路径仍包含 `RemoteInput`。请保留这些名称，以便启动器找到各组件。

先构建项目，或准备完整的 Windows 程序包。将以下组件放在同一目录：

```text
remote-input.exe              Windows 启动器
remote-input-host.exe         屏幕、声音和会话主机
remote-input-bridge.exe       Windows 输入组件
remote-input-capture.exe      原生 DXGI/D3D11/MF 零拷贝采编组件（视频无需 FFmpeg）
remote-input-privacy.exe      隐私屏组件
remote-input-rendezvous.exe   自建跨网配对服务（可选）
ffmpeg.exe                    声音编码、VP8 兼容及备用视频采编组件
easytier/                     Windows 组网核心及其配套 DLL（可选）
remote-input-android.apk      安卓一体化客户端（内置 EasyTier 异地组网，可选）
```

1. 让电脑和手机连接同一可信网络。打开 `remote-input.exe`，选择 **局域网** 和电脑正在使用的 Wi-Fi/有线网卡 IPv4。
2. 选择画面档位。第一次建议使用 **流畅 · 720p / 60帧** 和 **自动选择** 编码。
3. 按需要勾选声音同传、允许静音电脑和允许隐私屏，然后启动主机。
4. 点 **临时连接**，在手机浏览器打开启动器给出的完整地址，输入配对码。手机端建议先使用 Chrome。
5. 把电脑上要操作的程序切到前台。结束时点手机 **断开** 或电脑 **停止**。

`127.0.0.1` 仅供电脑本机测试，手机不能通过这个地址访问电脑。请以主机显示的地址和端口为准。配对码是控制凭据，只交给你允许控制这台电脑的人。每台主机同时接受一个控制端。

源码仓库不包含 FFmpeg。构建时可用 `-FetchComponents` 获取并校验，签名候选包流程仅下载经过校验的 FFmpeg。为使用全部模式，建议从 [FFmpeg 官方下载页](https://ffmpeg.org/download.html#build-windows)选择包含 `gdigrab`、`libx264`、`libvpx` 和 `libopus` 的 Windows 构建；使用 NVIDIA 硬件编码还需要 `h264_nvenc` 及兼容驱动。也可把 FFmpeg 加入 PATH，或使用 `--ffmpeg <路径>`。

## 提高帧率和画质

在电脑启动器顶部可一键选择快捷档位，也可在 **高级设置** 中独立调整 **分辨率（720p / 900p / 1080p / 1440p 2K）、帧率（30 / 45 / 60 / 90 / 120 帧）、目标码率（2.5–30 Mb/s）和视频编码（自动选择 / 软件编码 / VP8 兼容）**。修改任意单项后，顶部档位会自动同步为对应的预设或 **自定义**，不再把兼容档位与编码器强制绑定。修改后重启主机生效，已授权手机通常无需再次扫码。

| 档位 | 命令行名称 | 画面上限 | 目标视频码率 | 适用情况 |
| --- | --- | --- | --- | --- |
| 流畅 | `balanced`（默认） | 1280×720 / 60 FPS | 5000 kb/s | 优先操作手感 |
| 清晰 | `quality` | 1920×1080 / 60 FPS | 12000 kb/s | 网络较好，想看清文字和细节 |
| 超清 | `ultra` | 2560×1440 / 60 FPS | 20000 kb/s | 局域网 / 高速直连，2K 细腻画面 |
| 省流 | `data-saver` | 1280×720 / 30 FPS | 2500 kb/s | 降低带宽需求 |
| 兼容 | `compatible` | 1280×720 / 30 FPS | 3000 kb/s | 默认使用 VP8，排查 H.264 兼容问题 |
| 自定义 | `custom` | 320–2560（偶数）/ 1–120 FPS | 100–40000 kb/s | 完全独立组合分辨率、高刷帧率、码率与编码器 |

尺寸保持原桌面比例，表中是上限；宽屏、多显示器或竖屏桌面的实际尺寸可能不同。码率不含声音及协议开销。设置 60/90/120 FPS 只是目标，实际帧率仍取决于电脑屏幕刷新率、游戏帧率、网络和手机硬解能力（手机端会通过 `decodingInfo()` 实测确认支持 H.264 Level 5.1/5.2 才会协商对应高规格）。

**自动选择** 会实际编码测试图，优先使用 **原生零拷贝采集编码（`remote-input-capture.exe`：DXGI Desktop Duplication + D3D11 GPU 显存内缩放/NV12 转换 + Windows Media Foundation GPU H.264，通吃 NVIDIA / AMD / Intel 显卡，视频路径不依赖 FFmpeg）**，不可用时自动回退至 FFmpeg `h264_nvenc` / `h264_mf`、软件 H.264（原生软件 MF / `libx264`）与 VP8。**软件编码** 跳过显卡硬编，优先使用原生软件 H.264 或 `libx264`，不可用时回退 VP8；**VP8 兼容** 固定使用 FFmpeg VP8。

接收端的格式与解码能力也会参与协商，浏览器不支持目标 H.264 档位时可选择已验证的 VP8 路径。硬编初始化成功后，同一 H.264 会话发生编码故障时还可自动回退至已验证的软件 H.264 路径。在锁屏/UAC 安全桌面（`WinSta0\Winlogon`）下原生采编器会自动切至 GDI→D3D11 路径，并继续通过隐私屏光标叠绘保证手机端可见鼠标。

如果提高清晰度后出现卡顿，先回到流畅档位，再检查手机 **⋯** 中的实际帧率和网络信息。跨网经过中继时，还要考虑服务器带宽。最终以当前电脑、网络和手机实际能持续播放的帧率为准。

## 全屏和输入

- **触屏**：点按、双击和拖拽电脑画面；长按游戏键可同时滑动瞄准；坐标换算会避开画面周围的留黑区域。
- **锁视角**：准星固定在画面中央，滑动画面任意位置发送相对移动，可同时按住 WASD。手机不需要始终使用单独的视角区域。桌面浏览器可使用指针锁定。
- **布局与分享**　在全屏「⋯ → 自定义游戏按键布局」管理最多 20 套方案，每套最多 18 个控件，可调整形状和透明度。用「导入与导出」复制布局代码。Android 首页「操控与按键布局」可离线编辑。编辑期间暂停输入。
- **横屏和性能**　在全屏「⋯」锁定横屏或恢复系统方向，收起的工具栏可拖到角落。「性能悬浮窗」展示可用的解码帧率、分辨率、接收码率、网络往返时间、解码耗时与丢包率。网络往返时间不能代表触控到画面响应的总延迟。
- **语言**　Windows 在高级设置切换并重启启动器，Android 从首页切换，浏览器在配对前选择。
- **键盘**：默认显示常用键和快捷键，点 **全部** 展开完整键位。修饰键支持粘滞操作。
- **文字**：先在电脑画面点中输入框，点 **输入法** 实时打字，或用 **草稿** 编辑后点 **发送**。文字输入与游戏物理按键分别处理。

全屏工具栏保留键盘和模式切换入口；浏览器不允许系统全屏时，使用铺满网页的模式。布局只保存在当前浏览器中，清除站点数据后需要重新设置。

## 1.6.0 预览的手柄与陀螺仪

请同步构建 Windows 主机和 Android 客户端。浏览器可直接加载新版主机的控制页。两项功能默认关闭。

1. **先试体感。** 配对连接后点「⋯ → 手柄与体感 → 陀螺仪辅助瞄准」。手机静置时点「静置校准」，收起菜单，按住鼠标右键再转动手机。默认输出相对鼠标移动，单独使用时无需手柄或虚拟手柄驱动。可调灵敏度、反转纵轴，或关闭「仅按住瞄准时启用」。
2. **连接实体手柄。** 手机先通过系统蓝牙或 USB 连接一只手柄。Windows 普通模式需已有兼容的 ViGEmBus。启动前勾选「允许手柄转发」，命令行对应 `--gamepad`。演示和锁屏服务模式不支持。打开手机「实体手柄转发」，按一下按键后松开，让两根摇杆回中。检查 LT、RT 的半按读数，按需调整摇杆死区。电脑可用 `joy.cpl` 查看虚拟 Xbox 360 手柄。
3. **在游戏中微调。** 左扳机按到约四分之一也能激活体感。游戏无法同时接受鼠标和手柄时，打开「输出到右摇杆」。浏览器需要标准手柄映射，部分环境还要求安全连接与传感器授权。

[ViGEmBus 已结束维护](https://docs.nefarius.at/projects/ViGEm/End-of-Life/)。星渡不附带或自动安装该驱动。虚拟手柄对系统中的其他应用也可见。请评估驱动风险及游戏规则，具体机型与游戏兼容性待真机验证。

## 声音、电脑静音和隐私屏

### 手机播放电脑声音

在启动器勾选 **同传电脑声音**。如果浏览器拦截自动播放，点手机 **⋯ → 开启手机声音**。程序采集电脑播放的声音，不使用手机或电脑麦克风。

音频和视频通过同一个 WebRTC 连接传输，但使用独立媒体流、同步分组和播放器。游戏画面优先显示，不为音频缓冲额外等待。

### 只在手机听声音

在启动器勾选 **允许手机静音电脑扬声器**，等声音同传就绪后，在手机 **⋯ → 静音电脑扬声器** 切换。它与手机声音开关独立，只静音 Windows 默认播放设备，不改变音量或默认输出设备。

Windows build 20348 及以后版本使用独立进程混音采集，电脑扬声器静音时仍可采集声音，可包含游戏音频。启用声音同传和电脑静音时，主机必须先收到新鲜的独立音频数据；采集暂停或故障时会要求恢复电脑声音。旧系统或指定 `--audio-device` 的端点采集不能保证这一点，因此会拒绝同时授权静音。[Microsoft 应用音频采集说明](https://learn.microsoft.com/en-us/samples/microsoft/windows-classic-samples/applicationloopbackaudio-sample/)

关闭静音选项、正常断线或退出主机时，会恢复本次操作前的静音状态。电脑原本静音时，恢复后仍保持静音；电脑手动取消静音优先于远程选项。强制结束进程、设备移除或音频服务故障可能阻止恢复，此时在 Windows 声音设置中检查。应用输出到非默认设备时，需要单独检查该设备。

### 让电脑屏幕变黑

默认采用 **黑屏遮罩**（零显示拓扑改动、零分辨率/DPI/多屏布局变化）：勾选 **允许开启隐私屏** 启动主机，在手机点 **⋯ → 开启电脑黑屏 → 确认开启**。主机会先验证采集穿透（`WDA_EXCLUDEFROMCAPTURE`），随后覆盖全部本机显示器，并通过 `Magnification.dll` 隐藏本机硬件光标（手机端仍正常可见鼠标），同时不打断运行中的无边框 / Windows 11 窗口化优化游戏。[Microsoft 窗口采集排除说明](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setwindowdisplayaffinity)

- **配合受保护系统服务（推荐）**：在启动器勾选 **支持锁屏输 PIN 与 UAC（系统服务）** 时，主机自动以服务继承的 `TokenUIAccess` 直接启用 `ZBID_UIACCESS` 高层遮罩（无需自签证书即可覆盖 Win11 开始菜单、任务栏和搜索框），并同时在 `WinSta0\Default` 与 `WinSta0\Winlogon` 双桌面常驻预挂黑幕——触发 UAC 或锁屏期间物理屏无缝保持全黑，手机端仍可正常查看 UAC 并手动输入 PIN 解锁（不保存任何系统凭据）。
- **便携/普通模式（未启用系统服务）**：不改拓扑即可覆盖普通桌面并隐藏本机鼠标；若未安装系统服务而希望覆盖 Windows 11 开始菜单与任务栏，也可管理员运行一次 `.\privacy-win\install-uiaccess.ps1`（本地签名安装至 `C:\Program Files\RemoteInput\remote-input-privacy.exe`，卸载运行 `.\privacy-win\uninstall-uiaccess.ps1`）。普通模式下切到锁屏或 UAC 安全桌面时会安全退出遮罩。
- **停用实体屏 · 仅保留虚拟显示器（可选）**：若需要彻底断开实体显示器信号（如消除屏幕背光），可手动勾选 **停用实体屏 · 仅保留虚拟显示器（可选）**，手机菜单将显示 **仅使用虚拟显示器**。该模式需在 **高级设置 → 显示与登录** 安装虚拟显示驱动并配置活动虚拟屏；切换显示拓扑可能影响多屏窗口布局或正在运行的传统独占全屏游戏，首次请在电脑旁测试。

手机可随时关闭隐私屏，电脑实体键盘按 **Esc**（在系统服务双桌面模式下，无论普通桌面还是锁屏/UAC 界面均生效）也会立即同步退出黑屏并恢复本机光标。断线、正常退出或持续采集异常时会自动撤除遮罩并兜底恢复光标。不支持的 Windows/采集环境会拒绝开启。建议游戏使用窗口化或无边框模式。

## Windows 权限确认

已配置专用登录并完成扫码配对后，可直接点安卓首页的 **Windows 登录与管理**，也可从控屏页的 **⋯** 菜单进入。需使用内置 EasyTier 和[微软 Windows App](https://play.google.com/store/apps/details?id=com.microsoft.rdc.androidx)，也可复制地址交给可信的 RDP 客户端。Windows 登录和管理员操作由系统处理。电脑端 **高级设置 → 显示与登录** 提供启用和关闭专用远程桌面的选项，配置需管理员确认。详情见 [1.2 操作说明](docs/mobile-1.2.md)。

Windows 的「是否允许此应用对你的设备进行更改」（UAC）和锁屏运行在安全桌面（`WinSta0\Winlogon`），行为取决于主机运行模式：

- **普通便携模式（未启用系统服务）**：切入安全桌面时手机会暂停控制，无法显示或确认该窗口。请在本机处理，或通过上述专用远程桌面会话发起需要提权的操作（原桌面已弹出的提示可能仍需本机处理）。回到普通桌面后，主机会清理旧按键状态并尝试恢复连接。[Microsoft UAC 说明](https://learn.microsoft.com/en-us/windows/security/identity-protection/user-account-control/how-user-account-control-works)
- **受保护系统服务模式（勾选「支持锁屏输 PIN 与 UAC（系统服务）」）**：由受保护 `LocalSystem` 服务托管的主机与输入桥会自动跟随活跃桌面切换，可在手机端直接查看并确认 UAC 提示，或在锁屏界面手动输入 PIN 解锁（程序不保存任何系统密码或 PIN；开启隐私屏时物理屏可同步保持全黑）。

普通权限主机不能控制管理员权限的游戏。如果画面可见但键鼠暂停，请先尝试切回普通窗口。确实需要控制管理员窗口时，停止主机，在电脑点 **以管理员身份重开**，本地确认后再启动、重新配对。[Microsoft SendInput 权限说明](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-sendinput)

1.5.0 已移除一键启动游戏和主机 `--game` 参数。请在电脑上打开游戏并切到前台。已有游戏按键布局仍可用，部分游戏可能拒绝模拟输入。

## 跨网络连接与 PWA

异地可用[虚拟组网](docs/mesh-vpn.md)。选择自建跨网时，需要双方都能访问的 HTTPS 配对服务，以及直连失败时使用的 TURN。仓库包含配对服务实现，当前不提供托管公网地址。

在电脑启动器选择 **自建跨网**，填写服务地址与主机登记密钥。手机打开同一服务地址，输入主机显示的一次性码。主机主动连接服务，无需把电脑监听端口直接开放到公网。一次性码使用或过期后失效，断线重连请取新码。

HTTPS 页面在浏览器支持时可安装或添加到主屏幕，作为 PWA 使用。手机系统键盘、指针锁定、全屏与后台行为仍受浏览器限制。部署步骤和仅限本机的演练见 [跨网部署说明](docs/cross-network.md)。

### 没有公网服务时：使用「异地组网」模式（推荐）

还没有自建公网配对服务器时，启动器内置了 **「异地组网」** 模式，配合 **EasyTier**（国内及校园网友好）、**Tailscale**、**ZeroTier** 或 **WireGuard** 把电脑和手机放进同一个虚拟私网，双方在不同网络下也能直接屏幕共享与远程操作。

电脑和手机加入同一个虚拟网络后，在启动器选择 **「异地组网」**（会自动识别 EasyTier / Tailscale / ZeroTier 等组网网卡并放行 `100.64.0.0/10`、私网 IPv4 及 IPv6 ULA），启动主机后可用手机扫码或打开地址连接；安卓端可直接安装 `dist/remote-input-android.apk` 扫码一键导入 EasyTier 配置。如已开启代理软件的 TUN 模式，请暂时关闭或绕过组网网段。详细步骤见 [异地组网使用说明](docs/mesh-vpn.md)。

局域网模式默认使用 HTTP，适用于可信网络；可用 `--tls-cert`、`--tls-key` 配置信任的 HTTPS 证书。WebRTC 会加密媒体和输入，配对页面及信令本身仍需要可信的连接环境。

## 系统架构

```mermaid
flowchart LR
    Client["Android App (EasyTier VPN + 离线 WebView)\n或 浏览器 / PWA 客户端"]

    subgraph Signaling["配对与信令 (HTTPS / 证书钉扎 / 自建中继)"]
        LAN["局域网 / EasyTier 虚拟网\nECDSA 公钥钉扎 + 一次性二维码"]
        Relay["自建跨网配对服务\nremote-input-rendezvous"]
    end

    subgraph Host["Windows 主机 (Go · Pion WebRTC)"]
        Conn["connection.go / server.go / mobile.go\nICE 策略 · 信令校验 · 设备授权"]
        Session["session.go / desktop_gate.go\n双通道输入路由 · 安全桌面门控"]
        Media["media.go / capture / audio / speakermute\n解耦视频配置 · 独立回环音频 · 可逆静音"]
    end

    subgraph Native["Windows 本地隔离组件"]
        Bridge["Rust 输入桥 (core + host-win)\n防卡键状态机 · SendInput · 桌面跟随"]
        Capture["Rust 原生零拷贝采编 (capture-win)\nDXGI + D3D11 GPU 缩放 + MF 零拷贝 H.264"]
        FFmpeg["FFmpeg（可选）\nOpus 音频 / VP8 兼容 / 兜底编码"]
        Privacy["隐私屏组件 (privacy-win)\n双桌面 UIAccess 黑屏遮罩 + 隐鼠标 / 可选虚拟屏"]
        Service["可选受保护系统服务 (service-win)\nACL + SHA-256 + Kill-on-Close JobObject"]
    end

    Client -->|"TLS / HTTP 信令"| Signaling
    Signaling --> Conn
    Client <-->|"WebRTC: 可靠控制 + 不可靠鼠标位移"| Session
    Media -->|"WebRTC: H.264/VP8 + 独立 Opus 流"| Client
    Session -->|"私有管道 (防卡键释放)"| Bridge
    Session -->|"可选手柄快照"| Pad["ViGEmBus · 虚拟 Xbox 360 手柄"]
    Media --> FFmpeg
    Session --> Privacy
    Service -.->|"受保护 Runtime 托管 (锁屏 PIN / UAC)"| Host
```

## 命令行使用

在仓库根目录运行以下示例。实际发布包中可直接在程序所在目录使用对应文件名。

```powershell
# 本机演练：测试图 + 模拟输入，不操作真实键鼠
.\dist\remote-input-host.exe --dry-run --test-pattern

# 同网控制：把 IP 换成电脑正在使用的私网 IPv4
.\dist\remote-input-host.exe --listen 192.168.1.23:8765 --profile balanced

# 清晰档位，同时启用手机声音和电脑静音授权
.\dist\remote-input-host.exe --listen 192.168.1.23:8765 --profile quality --audio --allow-speaker-mute

# 自定义解耦参数（独立指定分辨率、帧率、码率与编码器）
.\dist\remote-input-host.exe --listen 192.168.1.23:8765 --profile custom --width 1600 --fps 45 --bitrate 8000 --encoder auto
```

其他常用参数：`--encoder auto|software|vp8`、`--ffmpeg <路径>`、`--no-video`、`--privacy`、`--relay <HTTPS 服务地址>`。`--dry-run` 单独使用时没有实时桌面，添加 `--test-pattern` 才显示测试图；真实桌面控制请关闭演练模式。终端 **Ctrl+C** 会正常关闭主机。

## 从源码构建

Windows 签名候选包另见[构建演练与审批流程](signpath/README.md)。公开的旧版本签名状态以发行说明为准。

需要 Rust/Cargo、Windows C++ 构建工具和 SDK、.NET Framework 4.x C# 编译器，以及 Go 1.24 或更新版本。将工具加入 PATH，在 Visual Studio x64 开发者 PowerShell 中运行：

```powershell
# 一键拉取并 SHA-256 校验全部外部构建组件（FFmpeg + EasyTier Windows + Android JNI）
.\scripts\Fetch-Components.ps1 -All

# 构建 Windows 组件（也可直接传 -FetchComponents 自动准备 FFmpeg 与 EasyTier）
.\build.ps1 -FetchComponents
```

默认产物在 `dist`。可用 `-OutputDirectory <目录>` 指定其他目录，用 `-MirrorPrefix <https://...>` 为 GitHub 下载源配置加速镜像（仍强制校对固定 SHA-256），用 `-SkipRendezvous` 跳过配对服务，用 `-Clean` 在构建前清理目标目录中的旧 `remote-input*.exe`（保留 `ffmpeg.exe`）。待 Go 主机和 `scripts/winres` 构建工具的依赖均缓存后，离线构建可运行 `.\build.ps1` 即可。

如需分发体积更小且无 GPL-3.0 约束的纯 LGPL 极简 `ffmpeg.exe`（仅含 `gdigrab`、`h264_mf`、`h264_nvenc`、`libvpx`、`libopus`），可在 GitHub Actions 手动触发 `.github/workflows/build-lean-ffmpeg.yml` 自动构建并获取校验产物。

安卓发行签名步骤见 [android-client/README.md](android-client/README.md)（运行 `.\scripts\Fetch-Components.ps1 -AndroidEasyTier` 即可自动校验就位 `libeasytier_android_jni.so`）。

```powershell
cargo test --workspace --offline
Push-Location .\lan-host
go test -count=1 ./...
go vet ./...
Pop-Location
node --test lan-host/web/video-offer.test.cjs lan-host/web/input-guard.test.cjs lan-host/web/pointer.test.cjs lan-host/web/layout.test.cjs lan-host/web/connection-check.test.cjs lan-host/web/gamepad.test.cjs lan-host/web/gyro.test.cjs lan-host/web/devices.test.cjs
powershell -NoProfile -ExecutionPolicy Bypass -File .\diagnostics\Test-ServiceProtection.ps1
```

设置 `REMOTE_TEST_FFMPEG` 为 FFmpeg 路径可启用实际合成视频/声音编码测试。原生音频、专用时钟窗口和真实静音测试有单独的可选环境变量开关（其中静音测试会短暂改变设备状态）。

## 排查问题

| 现象 | 先检查 |
| --- | --- |
| 手机打不开页面 | 使用了电脑实际网卡地址而非 `127.0.0.1`；检查专用网络防火墙、访客 Wi-Fi 和设备隔离 |
| 校园网、酒店或公司 Wi-Fi 下手机打不开页面 | 这类网络常启用客户端隔离，两台设备互相看不到，属于网络侧限制；打开电脑「移动热点」让手机连热点，列表会把它排在最前并标注「热点」 |
| 看到彩色测试图 | 关闭演练模式，启动真实主机并重新配对 |
| 画面卡顿或达不到设定帧率 | 先降低画面档位，查看 **⋯** 中的实际帧率、网络往返和接收缓冲 |
| 游戏画面正常但无法操作 | 检查主机是否需要管理员权限，以及游戏是否接受模拟输入 |
| 手机没有声音 | 点击 **开启手机声音**，检查手机媒体音量及电脑是否有声音输出 |
| 电脑静音暂不可用 | 等待独立声音采集就绪；检查系统版本、设备状态和主机提示 |

更新后请停止旧主机，启动新版，并在手机刷新页面后重新配对。**⋯ → 复制连接诊断** 可生成不含配对码、令牌和 IP 地址的诊断信息。接收缓冲不是完整端到端延迟，不能仅凭这个数值判断全部画面延迟。

### 校园网和公共 Wi-Fi

校园网、酒店 Wi-Fi 和部分公司网络会启用客户端隔离（AP Isolation），同一网络内的两台设备互相看不到，也不会返回连接被拒绝，只是超时。此外，如果电脑开启了 Clash / Mihomo 等代理软件的 **TUN 模式**，跨网段回包也可能被劫持导致超时。

遇到这类情况，按以下顺序处理：
1. 在启动器地址列表中先尝试切换到 **IPv6** 地址（支持不停机刷新切换），并检查是否需要关闭代理 TUN 模式；
2. 点击启动器中的 **「开启热点」** 打开电脑「移动热点」让手机连热点（热点网段 `192.168.137.0/24` 仍共享校园网，且启动器会将其排在最前）；
3. 或改用启动器的 **「异地组网」** 模式（推荐 EasyTier / Tailscale，详见 [异地组网使用说明](docs/mesh-vpn.md)）。

## 项目结构与后续方向

| 目录 | 内容 |
| --- | --- |
| `core` | Rust 输入协议、去重、按住状态和断线清理 |
| `host-win` | Windows 扫描码、相对鼠标、文字注入与安全桌面跟随 |
| `capture-win` | 零外部依赖 Rust 原生采集编码器（DXGI Desktop Duplication + D3D11 VideoProcessor GPU 缩放 + Media Foundation 零拷贝 H.264 + 隐私屏光标叠绘 + Winlogon GDI 回退） |
| `lan-host` | Go/Pion 模块化主机（`connection` / `server` / `session` / `desktop_gate` / `media` / `capture` / `audio` / `speakermute` / `rendezvous`）与模块化网页前端（`web/app-*.js`） |
| `launcher` | 模块化 Windows 启动器（界面、独立视频配置、网卡/防火墙、内置 EasyTier、组件校验下载管理、配对二维码与服务管道客户端） |
| `scripts` | 一键组件拉取与 SHA-256 校验脚本（`Fetch-Components.ps1`） |
| `service-win` | 受保护 Windows `LocalSystem` 系统服务（ACL、SHA-256 校验与 JobObject 进程清理） |
| `privacy-win` | 本机隐私屏组件（默认双桌面 UIAccess 黑屏遮罩 + 隐鼠标 / 可选虚拟屏停用实体屏）及 UIAccess 安装卸载脚本 |
| `setup` | 虚拟显示驱动、专用组网 RDP 防火墙与受保护系统服务安装器 |
| `android-client` | 安卓一体化客户端（内置 EasyTier VPN 核心、证书钉扎、Keystore 凭据保护与离线 WebView 控屏） |
| `diagnostics` | 服务安全防护、崩溃清理与安全桌面诊断验证脚本 |
| `docs` | 组网部署、安全复核与输入协议说明（见 [文档索引](docs/README.md)） |

按键、按钮和滚轮走可靠通道，鼠标移动走独立的不可靠低延迟通道，避免键位释放丢失与移动积压互相影响。[输入协议 v1](docs/input-protocol-v1.md)

星渡默认通过原生 DXGI Desktop Duplication + D3D11 GPU 管线采集主屏（安全桌面自动切 GDI→D3D11），触控坐标映射到主屏。开启「仅使用虚拟显示器」后跟随虚拟屏，退出后重新读取主屏尺寸。内置原生 Opus 音频编码（彻底去除声音侧 FFmpeg）、其他主机系统、原生 iOS 客户端、手柄震动回传、剪贴板和文件传输属于后续方向，尚未实现。

## 安全与开源协议

- **许可证**：本项目源码采用 [Mozilla Public License Version 2.0 (MPL-2.0)](LICENSE) 开源。
- **第三方声明**：所使用或可选调用的第三方开源组件许可信息见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。
- **安全政策**：安全边界、已知限制与漏洞反馈渠道见 [SECURITY.md](SECURITY.md) 及 [1.4.0 阶段安全审计记录](docs/security-review-1.4.0.md)。

## 反馈与支持

- 遇到连接或游戏兼容问题？欢迎提 [Issue](https://github.com/with-my-99-blood/AstraFerry/issues) 反馈（可附带手机 **⋯ → 复制连接诊断** 生成的脱敏信息）。
- 如果这个项目帮你实现用手机畅玩电脑游戏，欢迎点亮右上角的 **⭐ Star**，也欢迎分享给一起玩 PC 游戏的朋友！
