# 星渡 AstraFerry 1.5.0

[快速开始 / Quick start](../QuickStart.md) · [English guide](../README.en.md) · [GitHub Releases](https://github.com/with-my-99-blood/AstraFerry/releases)

## 这次更新

- Windows 首页按连接阶段提示下一步。手机与电脑连同一路由器时，普通控屏无需安装服务、虚拟屏驱动或内置 VPN。异地可用已有组网或按需启用 EasyTier。
- Android 区分「待确认授权」和「已绑定电脑」。手动选择对端时，默认用 Windows 启动器端口 8766，保留已指定端口。命令行主机默认 8765，请以实际地址为准。
- 三端支持中英文。手机可双击、长按游戏键滑动瞄准、横屏锁定和拖动折叠工具栏。全屏按键可放到留白处，画面保持原比例。画质和目标帧率由电脑设置。
- Android 可离线编辑按键。最多保存 20 套布局，每套最多 18 个控件。用布局代码在设备间分享。性能浮窗可查看解码和网络指标。
- 删除了远程启动游戏的按钮、授权入口和主机 `--game` 参数。请先在电脑打开游戏。已有按键方案仍可使用。

## 连接卡在哪一步

| 在哪里看到 | 先做什么 |
| --- | --- |
| 电脑「连接自检」显示 H01–H03 | 检查 ZIP 是否完整、所选组件是否可用。仅需普通控屏时取消系统服务选项 |
| N02–N04 | 刷新并选择正确网卡。仅本机地址不能用于手机。异地时检查双方是否加入同一组网 |
| N05、N06、N08 | 检查旧主机和监听端口。手机配对服务还需要主端口加一，主端口不能选 65535 |
| N00、N07、N09 | N00 只代表本机有此地址。N07 提示检查代理路由。N09 表示网络信息不可读 |
| P00–P05 | 按提示启动、重新获取邀请或处理 Windows 弹窗。P04 只表示控制通道已连接 |
| Android 首页「连接引导与自检」 | 看本地配置和 VPN 状态。若仍待确认，请保持电脑邀请窗口打开，过期后重新添加 |
| 控制页显示 host、code、claim 或 offer | 核实网络和当前配对方式。确认电脑身份，检查授权是否过期、是否有其他控制端 |
| gather、transport、input、live 或 video | 依次排查 WebRTC、网络隔离、电脑提示、休眠或采集。无画面时在电脑尝试兼容编码并重连 |

反馈请提供版本、场景、操作步骤与自检的脱敏结果。请勿公开原始日志、配对页或含地址的截图。Windows 和 Android 首页的自检不代替实际连通性测试。

## 升级与限制

Windows x64 自研程序未签名。核对发布页 SHA-256 后完整解压到新目录。停止旧主机；仅当继续使用锁屏和 UAC 服务时才需更新已安装的服务组件。Windows 包不内置 EasyTier，可在「高级设置 → 组件管理」按需获取。

Android 8+ ARM64 正式包名为 `com.remoteinput.android`，版本码 11。请使用同发行证书的正式 APK 升级。独立调试包 `.preview` 的授权和布局不会自动迁移。旧 APK 使用内置控制页，只升级电脑不会更新手机界面。

暂无原生 iOS、手柄转发和托管公网服务。实际帧率、延迟和游戏兼容性依设备与网络而定。下载以发行页列出的附件为准。

## English release notes

- Start on the same trusted LAN with a standard Windows account. No VPN, service or display driver is needed for ordinary control. For remote access, use your existing mesh or opt into EasyTier.
- Run **Check connection** on Windows or **Connection guide and checks** on Android. A failed controller session shows its stage and a safe report. Share the report and reproduction steps, keeping raw logs, addresses and codes private.
- English and Chinese interfaces, offline Android layouts, layout codes, a draggable collapsed toolbar, landscape lock and performance metrics are available. Use both thumbs to move and aim. Place controls in the margins while preserving the picture. Adjust stream quality on the PC.
- Start games on the PC. Remote game launch and `--game` were removed. Android peer suggestions now use the launcher port 8766 unless a custom port is specified. CLI users should check the actual host address.
- Windows x64 binaries are unsigned. Check the release SHA-256 and extract to a fresh folder. Refresh the optional Windows service only if you still use it. The Windows ZIP omits EasyTier. Update the Android 8+ ARM64 app as well to get the bundled controller. Preview and production data are separate.
