# 星渡 AstraFerry 1.4.1 快速开始

[Code signing policy](CODE_SIGNING.md) · [隐私政策与卸载说明](PRIVACY.md)

准备一台已授权的 Windows x64 电脑和一部 Android 8 以上的 ARM64 手机。先在同一个可信 Wi-Fi 下试连。

从旧版本升级时，请解压到新目录。已启用系统服务的用户，请先用旧版卸载服务，再在新版中重新安装，以更新受保护的采集组件。

## 先看见电脑画面

1. 在电脑上完整解压 Windows ZIP，打开 `remote-input.exe`。请保留同目录下的其他程序和子目录。
2. 选择「局域网」和「流畅 · 720p / 60帧」，点击「启动主机」。有多个网卡时，在「高级设置」选择连接手机所在 Wi-Fi 的地址。
3. 点「临时连接」，用手机浏览器打开电脑显示的地址，输入配对码。如果打不开，检查两端是否在同一网络、路由器是否隔离设备，以及 Windows 防火墙是否允许主机在该网络通信。
4. 看到桌面后点按测试。想玩游戏时，将游戏切到前台，在手机全屏界面打开游戏按键。结束时点「断开」或在电脑端停止主机。

## 1.4.1 预览版操作

- **语言**　在 Windows「高级设置」里选「语言 / Language」，正常关闭并重启启动器后生效。Android 在首页点「简体中文 / English」，内置操控台随应用切换。用浏览器连接时，可在配对前选择语言。
- **离线配置**　Android 首页点「操控与按键布局 → 管理按键布局」，无需配对即可编辑、导入和保存。灵敏度、准星与方向控制会自动保存。连接时打开游戏键即可使用所选方案。独立浏览器和其他应用版本有各自的存储，可用布局代码转移。
- **横屏**　全屏后点「⋯ → 锁定横屏」。点「跟随系统方向」或退出全屏可解除锁定。浏览器不支持时请手动开启自动旋转。横屏保留原始画面比例。游戏按键可放到屏幕边缘，收起的工具栏可拖至四角。
- **游戏布局**　进入全屏，打开「⋯ → 自定义游戏按键布局 → 布局工具」。可新建、复制、重命名或删除本机方案，最多 20 套，每套最多 18 个控件。开始编辑时会释放已按住的键。点「保存」应用当前选择，点「取消」放弃本次修改。
- **跨设备复用**　在「导入与导出」里生成布局代码，复制到另一端并导入为新方案。预览后保存。代码只含格式版本与按键设置，不含方案名称、主机地址和配对信息。
- **性能**　连接后点「⋯ → 性能悬浮窗」。按浏览器提供的数据展示分辨率、解码帧率、接收码率、网络往返时间、平均每帧解码耗时和丢包率。网络往返时间无法代表从触屏到看见反馈的总延迟。

## Preview controls in 1.4.1

- Choose **语言 / Language** under **高级设置 / Advanced** and restart the Windows launcher. On Android, tap **简体中文 / English** on the home screen. In a browser, choose a language before pairing.
- On the Android home screen, choose **Controls and layouts → Manage layouts** to edit and save before pairing. The paired controller uses these profiles. Transfer layouts to a separate browser with a layout code.
- Select **⋯ → Lock landscape** in full screen. Choose **Use system orientation** or exit full screen to release the lock.
- In full screen, open **⋯ → Edit game layouts → Tools**. Editing releases held keys. Keep up to 20 local profiles with up to 18 controls each. **Import and export** lets you copy a layout code between devices. Preview it and tap **Save** to apply it. **Cancel** discards the edits.
- Open **⋯ → Performance overlay** for live video and network statistics. Available metrics depend on the browser. Round-trip time measures the network portion of input latency.

## 离开宿舍也能连

Windows 版 EasyTier 2.6.4 依赖官方包中的 `Packet.dll`（公开 ZIP 不直接携带该文件）。首次点 **「组网并启动」** 或在 **「高级设置 → 组件管理」** 点 **「一键下载官方包」**，启动器会在确认后拉取 EasyTier v2.6.4 官方包并强制校验 SHA-256 后自动配置（支持填写可选 HTTPS 镜像加速前缀）；也可自行从 [EasyTier 官方发行页](https://github.com/EasyTier/EasyTier/releases/tag/v2.6.4) 下载解压后点「选择程序」指定 `easytier-core.exe`。局域网直连无需 EasyTier。

1. 在手机上安装星渡 APK。电脑端停止当前主机，切换到「异地组网 · 自动选路」，按提示组网并启动。
2. 等电脑显示「等待连接」，待「添加手机」按钮亮起可点击后再扫码。若提示仅临时连接可用，请检查主机端口的下一号端口是否被占用（默认 8767），再重启主机。
3. 电脑点「添加手机」，手机在星渡首页点「扫码导入」，允许 VPN。二维码两分钟内有效，请勿公开。
4. 手机点「连接并控屏」，直到电脑确认授权前都不要关闭二维码窗口。电脑需保持开机、联网且主机运行。连不上时先检查两端组网状态，必要时展开「手动配置网络与主机」核对节点。
5. 手机丢失时在电脑的「已配对设备」撤销授权。手机上的「忘记」只清除本地信息。

## 可选功能

第一次连接无需启用系统服务、锁屏登录或安装虚拟显示驱动。隐私屏默认使用零布局改动的黑屏遮罩（无需安装虚拟屏即可隐藏本机鼠标，启用可选系统服务后可同步覆盖开始菜单、锁屏与 UAC），首次使用请先在电脑旁测试，按电脑实体键盘 Esc 可随时退出。画面卡顿时先试省流档。
