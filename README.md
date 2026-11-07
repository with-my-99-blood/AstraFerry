# 远程互联

远程互联可在手机、平板或电脑上控制一台已授权的 Windows 主机。同一网络可直接连接，异地连接使用自建配对服务和 WebRTC。

## 启动 Windows 主机

双击 `remote-input.exe`，选择 **局域网**，选中 Windows 当前使用的 IPv4 后启动。窗口会显示控制页面和配对码，用手机浏览器打开页面并输入配对码。只在电脑本机演练时可选 `127.0.0.1`。请将启动器、主机、输入桥和 FFmpeg 放在同一目录。

也可以从 PowerShell 启动主机。终端会打印控制页面地址和 32 位配对码。每次启动都会生成新的配对码。

- **先演练**。以下命令仅监听本机，页面可以配对和接收操作，终端记录输入，不会移动真实鼠标或按下真实按键。

  ```powershell
  .\dist\remote-input-host.exe --dry-run
  ```

- **用手机控制**。让手机和电脑连同一可信局域网。用 `ipconfig` 找到电脑正在使用的网络适配器的 IPv4，把示例地址换成它。用手机浏览器打开终端打印的地址，粘贴配对码。

  ```powershell
  .\dist\remote-input-host.exe --listen 192.168.1.23:8765
  ```

  视频需要带 `gdigrab` 采集和 `libvpx` 编码的 FFmpeg。将 `ffmpeg.exe` 放在主机程序旁边、加入 PATH，或用 `--ffmpeg <路径>` 指定。仅使用键鼠时，添加 `--no-video`。`--dry-run --test-pattern` 会显示彩色测试图。要看实时桌面，请按上面的命令启动。[FFmpeg 官方下载页](https://ffmpeg.org/download.html#build-windows)

配对后，把 Windows 上要操控的程序切到前台。网页上的 **断开** 或主机终端的 **Ctrl+C** 会结束会话并释放远程按住的键和按钮。若手机无法打开页面，先确认使用的是电脑的 Wi-Fi 或有线网卡地址，再检查 Windows 专用网络防火墙和路由器的设备隔离设置。屏幕录制会采集 Windows 虚拟桌面，可能包含多台显示器。

### Windows 权限确认

当 Windows 显示「是否允许此应用对你的设备进行更改」或锁屏时，手机会暂停控制并显示提示。请在电脑上完成确认或解锁。回到普通桌面后，主机释放之前按住的键和按钮，再恢复输入和画面。默认的 UAC 确认发生在 Windows 安全桌面上，普通桌面采集无法显示该确认框。[Microsoft UAC 说明](https://learn.microsoft.com/en-us/windows/security/identity-protection/user-account-control/how-user-account-control-works)

如果确认后游戏画面正常，但页面提示当前窗口需要管理员权限，先停止远程主机，再在电脑启动器点 **以管理员身份重开**。在电脑上确认启动器提权，重新启动主机并配对。这样主机能向同等权限的游戏发送输入。UAC 确认仍由电脑本地处理。[Microsoft SendInput 说明](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-sendinput)

如果希望异地启动一款游戏，可以在电脑上先确认并打开管理员模式，然后用 **选择游戏** 授权一个可执行文件。开启主机后，已配对手机可以通过画面栏的 **⋯ → 启动已授权游戏** 确认启动。手机不能提供其他程序路径或参数。该游戏继承主机已获批准的权限。如果游戏或更新程序另外弹出 Windows 确认，仍需本机处理。

## 全屏和输入

- **触屏** 模式可直接点按、拖拽。点 **锁视角** 后，准星固定在画面中央，直接滑动画面的任意位置就能发送相对位移，可配合 WASD 使用。全屏时也可切换，桌面浏览器还可锁定鼠标。
- 点画面栏的全屏图标。全屏工具栏仍可切换模式、展开游戏按键或打开键盘。浏览器限制系统全屏时，会使用铺满页面的模式。
- 全屏点 **布局** 可移动、添加、删除和重新绑定按键。保存后布局留在当前浏览器，编辑时暂停向主机发送输入，也可还原默认布局。
- **键盘** 默认显示常用键和快捷键。点 **全部** 展开 F1–F24、小键盘和左右修饰键等完整键位。
- 打字前先点中 Windows 上的输入框，再打开 **键盘 → 文字**。手机会唤起系统键盘。中文选词完成后点 **发送**，整段文字才会传到电脑。回车、制表符会作为 Enter、Tab 按键发送。游戏操作和快捷键使用按键面板。

## 声音和隐私屏

- 在电脑启动器勾选 **同传电脑声音**。配对后手机会播放主机声音。如果浏览器拦截自动播放，点画面栏 **⋯ → 开启手机声音**。程序采集 Windows 输出而非麦克风。声音与画面使用同一 WebRTC 连接中的独立媒体流、同步分组和播放器；游戏画面优先显示，不等待音频缓冲，声音可能有少量时间差。
- 电脑启动器勾选 **允许手机静音电脑扬声器**，手机可在 **⋯ → 静音电脑扬声器** 切换。此开关独立于手机声音：只静音 Windows 默认播放设备，不改变音量和默认设备；关闭选项、正常断线或退出主机时恢复原来的静音状态。电脑原本已静音时，恢复后仍保持静音。手动在电脑取消静音优先于远程开关。命令行授权参数为 `--allow-speaker-mute`。
- Windows 11 等 build 20348 及以后版本默认使用独立的进程音频混音采集，避免设备驱动在扬声器静音时同时清空手机声音。主机启动的游戏也在采集范围内。启用声音同传和电脑静音时，必须先有独立声音数据；采集故障或暂停会恢复电脑声音。旧系统或指定 `--audio-device` 的端点采集不能保证这一点，会拒绝同时授权静音。[Microsoft 应用音频采集](https://learn.microsoft.com/en-us/samples/microsoft/windows-classic-samples/applicationloopbackaudio-sample/) 静音仍只作用于默认播放设备；播放设备故障或强制结束进程可能阻止自动恢复，此时在 Windows 声音设置检查静音状态。
- 在电脑启动器勾选 **允许开启隐私屏**，配对后从手机 **⋯ → 开启电脑隐私屏** 操作。主机先确认当前采集能排除遮罩，再让本机显示器变黑。手机可关闭，电脑上的物理 **Esc** 也可退出。断线、主机退出、进入安全桌面或采集故障会撤掉遮罩。Windows 或当前采集方式不支持时会拒绝开启。[Microsoft 窗口采集排除](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setwindowdisplayaffinity)

## 跨网连接

跨网需要两端都能访问同一个配对服务。启动器选 **跨网配对**，填服务地址和主机登记密钥。手机打开该服务地址并输入主机显示的一次性码。WebRTC 会尝试直连，配置了 TURN 时，直连失败可以中继。电脑主机无需向公网开放端口。

公网服务上线后，Android Chrome 可从 HTTPS 页面安装或添加到主屏幕。[本机演练和公网部署说明](docs/cross-network.md)

## 从源码构建

需要 Rust/Cargo、Windows C++ 构建工具和 SDK、.NET Framework 4.x 的 C# 编译器，以及 Go 1.24 或更新版本。打开 Visual Studio 的 x64 开发者 PowerShell，在项目根目录运行：

```powershell
.\build.ps1
```

构建产物默认在 `dist`，包括 Windows 启动器、主机、输入桥、隐私屏组件和配对服务。Rust 测试运行 `cargo test --workspace --offline`。Go 测试在 `lan-host` 内运行 `go test ./...`。设置 `REMOTE_TEST_FFMPEG` 为 FFmpeg 路径可额外测试合成视频和声音。

## 结构和范围

| 目录 | 作用 |
| --- | --- |
| `core` | 共享的输入协议、鼠标移动去重、按键状态和断线清理 |
| `host-win` | Windows 扫描码和相对鼠标注入，以及连接 Rust 核心的本地输入桥 |
| `lan-host` | Go/Pion 主机、配对服务、手机优先网页、FFmpeg 视频采集 |
| `launcher` | Windows 启动窗口 |

按键、按钮和滚轮走可靠控制通道，相对移动走独立的低延迟通道。会话启动、失焦和退出指针锁定时使用 Reset 清理输入。连接中断后，主机根据通道状态或心跳超时释放输入。字节格式见 [输入协议 v1](docs/input-protocol-v1.md)。

当前视频使用软件 VP8，默认最高约 1280×720、30 FPS、1800 kb/s，参数可用 `--width`、`--fps`、`--bitrate` 调整。建议用窗口化或无边框模式试游戏。独占全屏采集和目标游戏对 `SendInput` 的支持需分别验证。局域网信令默认用 HTTP，可用 `--tls-cert`、`--tls-key` 配置受信任的 HTTPS。每台主机同时接受一个控制端。

接收端会请求尽量少的缓冲，发送端向支持的浏览器协商视频即时显示请求；旧浏览器仍可接收正常画面。在 **⋯** 菜单可查看帧率、网络往返与接收缓冲，并 **复制连接诊断**。诊断不含配对码、令牌和 IP 地址。接收缓冲不等于从电脑到手机的全部画面延迟；它不包含采集、编码、网络单程和屏幕显示时间。[WebRTC 缓冲目标](https://www.w3.org/TR/webrtc/#dom-rtcrtpreceiver-jitterbuffertarget)、[发送端播放延迟请求](https://webrtc.googlesource.com/src/+/main/docs/native-code/rtp-hdrext/playout-delay)
