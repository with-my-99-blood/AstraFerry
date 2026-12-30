# 星渡 AstraFerry 快速开始

[正式版](https://github.com/with-my-99-blood/AstraFerry/releases/tag/v1.5.2) 为 Windows 1.5.2 和 Android 1.5.0。使用「1.6.0 预览」中的手柄和体感功能，需要配套的预览版主机和控制端。

[Code signing policy](CODE_SIGNING.md) · [隐私政策与卸载说明](PRIVACY.md)

准备一台已授权的 Windows x64 电脑和手机浏览器。安装 App 需要 Android 8 及以上 ARM64 设备。先在同一个可信 Wi-Fi 下试连。

从旧版本升级时，请解压到新目录。若此前使用系统服务，普通控屏可取消「支持锁屏输 PIN 与 UAC」。仍需服务时请先用旧版卸载服务，再从新版安装。Windows 程序未签名，使用前请核对发行校验值。

## 先看见电脑画面

1. 在电脑上完整解压 Windows ZIP，打开 `remote-input.exe`。请保留同目录下的其他程序和子目录。
2. 选择「局域网」和「流畅 · 720p / 60帧」，点击「启动主机」。有多个网卡时，在「高级设置」选择连接手机所在 Wi-Fi 的地址。
3. 点「临时连接」，用手机浏览器打开电脑显示的地址，输入配对码。如果打不开，检查两端是否在同一网络、路由器是否隔离设备，以及 Windows 防火墙是否允许主机在该网络通信。
4. 看到桌面后点按测试。想玩游戏时，将游戏切到前台，在手机全屏界面打开游戏按键。结束时点「断开」或在电脑端停止主机。

也可在电脑点「添加手机」，用 Android 首页的「扫码导入」扫描。保持邀请窗口打开至授权完成，二维码只用一次、两分钟有效。同一路由器下选局域网，无需内置 VPN。请勿将临时 HTTP 连接开放到公网。

## 连不上时

- **电脑**　点「连接自检」。H 类检查组件，N 类检查网卡和端口，P 类显示配对或控制阶段。默认主端口为 8766，手机服务用下一端口。自检不会修改防火墙或安装组件。
- **Android**　首页点「连接引导与自检」。待确认授权时保持电脑二维码窗口打开，过期就重新扫码。异地时确认网络名与密钥一致，并检查是否已有其他 VPN 占用。
- **浏览器或控制页**　配对失败后查看具体阶段。可以复制脱敏结果，剪贴板不可用时长按复制。反馈请补充两端版本和复现步骤，勿分享二维码、密钥、地址或原始日志。

## 1.5.2 操作

游戏请先在电脑上启动。触控支持双击和长按游戏按键滑动瞄准。画质和帧率由电脑控制。

- **语言**　在 Windows「高级设置」里选「语言 / Language」，正常关闭并重启启动器后生效。Android 在首页点「简体中文 / English」，内置操控台随应用切换。用浏览器连接时，可在配对前选择语言。
- **离线配置**　Android 首页点「操控与按键布局 → 管理按键布局」，无需配对即可编辑、导入和保存。灵敏度、准星与方向控制会自动保存。连接时打开游戏键即可使用所选方案。独立浏览器和其他应用版本有各自的存储，可用布局代码转移。
- **横屏**　全屏后点「⋯ → 锁定横屏」。点「跟随系统方向」或退出全屏可解除锁定。浏览器不支持时请手动开启自动旋转。横屏保留原始画面比例。游戏按键可放到屏幕边缘，收起的工具栏可拖至四角。
- **游戏布局**　进入全屏，打开「⋯ → 自定义游戏按键布局 → 布局工具」。可新建、复制、重命名或删除本机方案，最多 20 套，每套最多 18 个控件。开始编辑时会释放已按住的键。点「保存」应用当前选择，点「取消」放弃本次修改。
- **跨设备复用**　在「导入与导出」里生成布局代码，复制到另一端并导入为新方案。预览后保存。代码只含格式版本与按键设置，不含方案名称、主机地址和配对信息。
- **性能**　连接后点「⋯ → 性能悬浮窗」。按浏览器提供的数据展示分辨率、解码帧率、接收码率、网络往返时间、平均每帧解码耗时和丢包率。网络往返时间无法代表从触屏到看见反馈的总延迟。

## 1.6.0 预览

- **陀螺仪**　配对后点「⋯ → 手柄与体感 → 陀螺仪辅助瞄准」。手机静置时点「静置校准」，收起菜单，按住右键或已连接手柄的 LT 转动手机。默认用相对鼠标，可独立使用。只接受手柄的游戏可选「输出到右摇杆」。
- **实体手柄**　手机通过蓝牙或 USB 连接手柄。电脑在普通模式勾选「允许手柄转发」再启动。手机开启「实体手柄转发」，按一下按键再松开，确认摇杆回中、两个扳机有中间读数。电脑用 `joy.cpl` 复核。需要另行配置兼容的 ViGEmBus，该驱动已停止维护，星渡不附带。系统服务模式和演示模式关闭手柄转发。
- 浏览器需支持标准手柄映射。体感要求安全上下文和相应授权。临时 HTTP 连接读不到设备时可用已配对的 Android 客户端。

## First connection

1. Check the Windows x64 ZIP checksum against the release. The Windows binaries are unsigned. Extract everything to a fresh directory and open `remote-input.exe`. Standard control needs no service or display driver.
2. On a trusted network, select **LAN → Start host**. For a browser, open **Temporary connection** and enter the code at the displayed URL. For Android 8+ ARM64, select **Add phone → Scan QR** and leave the window open until paired. The invitation expires in two minutes.
3. Away from home, join the same mesh on both devices. Built-in EasyTier needs VPN consent on Android. Run **Check connection** on Windows or **Connection guide and checks** on Android if setup stalls. Share only the safe report and reproduction steps.
4. Start games on the PC. Double-tap for desktop actions or hold a game button and drag to aim. Set video quality on Windows. The picture keeps its aspect ratio and controls can use the margins.

When you start EasyTier from Windows, **Continue** remembers the listed public peers on this PC. After pairing, a relay cannot see your screen, hear the audio or read your keystrokes. It may see your IP address, connection times and traffic volume. To use your own peers, choose **Cancel** and open **Advanced**, or use LAN. [Privacy details](PRIVACY.md)

## Controls in 1.5.2

- Choose **语言 / Language** under **高级设置 / Advanced** and restart the Windows launcher. On Android, tap **简体中文 / English** on the home screen. In a browser, choose a language before pairing.
- On the Android home screen, choose **Controls and layouts → Manage layouts** to edit and save before pairing. The paired controller uses these profiles. Transfer layouts to a separate browser with a layout code.
- Select **⋯ → Lock landscape** in full screen. Choose **Use system orientation** or exit full screen to release the lock.
- In full screen, open **⋯ → Edit game layouts → Tools**. Editing releases held keys. Keep up to 20 local profiles with up to 18 controls each. **Import and export** lets you copy a layout code between devices. Preview it and tap **Save** to apply it. **Cancel** discards the edits.
- Open **⋯ → Performance overlay** for live video and network statistics. Available metrics depend on the browser. Round-trip time measures the network portion of input latency.

## Controls in the 1.6.0 preview

Use matching preview builds. In **⋯ → Gamepad & motion**, enable **Gyro aiming**, calibrate at rest and close the menu. Hold the right mouse button or LT to aim. Mouse output works without a driver. Select right stick output for controller-only games.

Pair a Bluetooth or USB controller with the phone. On Windows, opt into **Gamepad forwarding** before starting a normal session. In the phone menu, enable **Forward gamepad**, release all controls and check analog LT and RT in `joy.cpl`. This requires a separately installed compatible ViGEmBus driver, which has reached end of life. Forwarding is disabled in demo and system service modes. Browsers need standard mapping and a secure context for motion input.

## 离开宿舍也能连

Windows 版 EasyTier 2.6.4 依赖官方包中的 `Packet.dll`（公开 ZIP 不直接携带该文件）。首次点 **「组网并启动」** 或在 **「高级设置 → 组件管理」** 点 **「一键下载官方包」**，启动器会在确认后拉取 EasyTier v2.6.4 官方包并强制校验 SHA-256 后自动配置（支持填写可选 HTTPS 镜像加速前缀）；也可自行从 [EasyTier 官方发行页](https://github.com/EasyTier/EasyTier/releases/tag/v2.6.4) 下载解压后点「选择程序」指定 `easytier-core.exe`。局域网直连无需 EasyTier。

1. 在手机上安装星渡 APK。电脑端停止当前主机，切换到「异地组网 · 自动选路」，点「组网并启动」。
   - 配对后，公共节点看不到你的电脑画面，听不到声音，也不知道你按了什么键。它可能看到 IP 地址、连接时间和流量大小。
   - 首次使用已知公共节点时，选「继续启动」，这台电脑就会记住这些节点。想换成自己的节点，选「暂不连接」，再打开「高级设置」。左下角的[隐私说明](PRIVACY.md)可离线查看。
2. 等电脑显示「等待连接」，待「添加手机」按钮亮起可点击后再扫码。若提示仅临时连接可用，请检查主机端口的下一号端口是否被占用（默认 8767），再重启主机。
3. 电脑点「添加手机」，手机在星渡首页点「扫码导入」，允许 VPN。二维码两分钟内有效，请勿公开。
4. 手机点「连接并控屏」，直到电脑确认授权前都不要关闭二维码窗口。电脑需保持开机、联网且主机运行。连不上时先检查两端组网状态，必要时展开「手动配置网络与主机」核对节点。
5. 手机丢失时在电脑的「已配对设备」撤销授权。手机上的「忘记」只清除本地信息。

## 可选功能

第一次连接无需启用系统服务、锁屏登录或安装虚拟显示驱动。隐私屏默认使用零布局改动的黑屏遮罩（无需安装虚拟屏即可隐藏本机鼠标，启用可选系统服务后可同步覆盖开始菜单、锁屏与 UAC），首次使用请先在电脑旁测试，按电脑实体键盘 Esc 可随时退出。画面卡顿时先试省流档。
