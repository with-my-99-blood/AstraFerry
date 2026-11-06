# 远程互联

这是一个 Windows 局域网远程控制原型。画面栏的 **触屏** 模式可以直接点按或拖动主机鼠标，**视角** 模式可以在画面上滑动以转动镜头。手机横屏时可以左手按住 WASD、Shift 或空格，右手用画面或独立触控区转动视角。平板和 PC 使用同一个网页，桌面浏览器还可以锁定鼠标。屏幕键盘包含 F1–F24、小键盘、左右修饰键和常用组合键。

## 启动 Windows 主机

两个程序必须放在同一目录。终端打印控制页面地址和 32 位配对码。每次启动都会生成新的配对码。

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

## 从源码构建

需要 Rust/Cargo、Windows C++ 构建工具和 SDK，以及 Go 1.24 或更新版本。打开 Visual Studio 的 x64 开发者 PowerShell，在项目根目录运行：

```powershell
.\build.ps1
```

构建产物在 `dist`。Rust 测试运行 `cargo test --workspace --offline`。Go 测试在 `lan-host` 内运行 `go test ./...`。设置 `REMOTE_TEST_FFMPEG` 为 FFmpeg 路径可额外测试合成视频，不会采集桌面。

## 结构和范围

| 目录 | 作用 |
| --- | --- |
| `core` | 共享的输入协议、鼠标移动去重、按键状态和断线清理 |
| `host-win` | Windows 扫描码和相对鼠标注入，以及连接 Rust 核心的本地输入桥 |
| `lan-host` | Go/Pion 配对与 WebRTC 主机、手机优先网页、FFmpeg 视频采集 |

按键、按钮和滚轮走可靠控制通道，相对移动走独立的低延迟通道。会话启动、失焦和退出指针锁定时使用 Reset 清理输入。连接中断后，主机根据通道状态或心跳超时释放输入。字节格式见 [输入协议 v1](docs/input-protocol-v1.md)。

当前视频使用软件 VP8，默认最高约 1280×720、30 FPS、1800 kb/s，参数可用 `--width`、`--fps`、`--bitrate` 调整。建议用窗口化或无边框模式试游戏。独占全屏采集和目标游戏对 `SendInput` 的支持需分别验证。本版的配对和信令默认通过局域网 HTTP，媒体和输入通过 WebRTC。可用 `--tls-cert`、`--tls-key` 为信令配置客户端信任的 HTTPS 证书。本版范围是单控制端和同一局域网。
