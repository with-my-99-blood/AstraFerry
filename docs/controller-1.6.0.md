# 星渡 1.6.0 预览 · 实体手柄与体感瞄准

本页对应 1.6.0 源码，Android 版本码 12。公开下载仍为 1.5.0。需要同步更新主机和配对 APK，浏览器使用新版主机提供的页面。预览包使用独立应用数据，需要重新配对。请保留原来的正式版。

## 选择输入方式

| 想做什么 | 手机 | Windows |
| --- | --- | --- |
| 配合触屏微调准星 | 开启「陀螺仪辅助瞄准」，按住鼠标右键转动手机 | 使用相对鼠标移动，无需手柄驱动 |
| 用蓝牙或 USB 手柄 | 系统配对后打开「实体手柄转发」，按一下按键再松开 | 普通模式下先勾选「允许手柄转发」，再启动主机 |
| 在纯手柄游戏中用体感 | 连接手柄后同时开启陀螺仪和「输出到右摇杆」 | 游戏应能识别虚拟 Xbox 360 手柄 |

Windows 手柄输出需要已有的兼容 ViGEmBus，命令行可用 `--gamepad`。该驱动[已结束维护](https://docs.nefarius.at/projects/ViGEm/End-of-Life/)，星渡不下载、不安装，也不附带驱动或客户端 DLL。请自行评估风险，遵守游戏规则。无驱动时可继续使用触屏、键鼠与体感鼠标。演示模式和支持锁屏输 PIN 与 UAC 的系统服务模式关闭手柄转发。虚拟手柄对其他应用也可见。

## 操作和排障

1. 打开「⋯ → 手柄与体感」。只转发一只标准手柄。先让两根摇杆、按键和扳机全部回中。切到 Windows 的 `joy.cpl` 检查按钮、方向、摇杆和扳机，再进游戏。部分游戏只在启动时枚举手柄。
2. 摇杆轻微漂移时，可将死区从默认 12% 略微调高。系统只提供数字扳机时，读数只有 0% 和 100%。先在手机菜单检查两个扳机各自的中间读数。使用 [DirectInput](https://learn.microsoft.com/en-us/windows/win32/xinput/xinput-and-directinput) 的部分测试界面会把两个扳机合并为一条轴，需要在支持独立扳机的游戏复核。
3. 体感使用手机陀螺仪。按「静置校准」后静置约一秒，收起菜单再转动手机。默认按住鼠标右键或 LT 达 64/255 时生效，关闭「仅按住瞄准时启用」即可常开。可调整 0.1–4.0 倍灵敏度及反转纵轴。右摇杆模式与实际摇杆相加并限幅，不会自动识别目标。
4. 手柄无法连接时依次检查主机开关、两端版本、驱动状态和空闲槽位。中断后松开全部按键和扳机，等待摇杆回中。蓝牙手柄重新连接后可再按一下按键唤醒。
5. 浏览器需提供 [标准手柄映射](https://www.w3.org/TR/gamepad/) 和相应权限。[体感事件](https://www.w3.org/TR/orientation-event/)需要安全上下文。临时 HTTP 地址读不到传感器时优先使用已配对 Android 客户端。可打开[本地检测页](../diagnostics/input-check.html)单独排查浏览器输入能力。

## 技术边界

- [Android 输入适配](../android-client/app/src/main/java/com/remoteinput/android/ControllerSensors.kt)使用系统分发的手柄事件，支持 Z/RZ、RX/RY、LTRIGGER/RTRIGGER、BRAKE/GAS 和方向帽。模拟扳机优先于同一控制器的数字事件。系统蓝牙配对无需星渡扫描设备。
- [手柄编码](../lan-host/web/gamepad.js)和[体感转换](../lan-host/web/gyro.js)在控制端运行。体感处理屏幕旋转、静置偏移和小幅噪声，超过 80 毫秒的采样间隙不累计位移。失焦、后台、连接中断或编辑布局时停止输出。会话结束后开关重置。
- [输入协议](input-protocol-v1.md)沿用两条 WebRTC 通道。Windows 主机验证能力、代次和帧格式，按[设备会话](../lan-host/gamepad.go)的超时规则回中并断开。暂不支持多人手柄、震动回传或手柄内置陀螺仪。

## Device checklist

Automated tests cover simulated input. The following checks require real hardware. Record the phone, Android version, controller, connection type, driver version and game. Leave untested rows open.

| 待验证项目 | Expected result |
| --- | --- |
| 蓝牙及 USB 各一轮 | Both sticks track direction, center and diagonals. D-pad, face buttons, shoulder buttons, stick clicks, Start and Back work. |
| LT、RT 单独和同时半按 | Both triggers retain intermediate values in the phone menu and an XInput game. |
| 正反横屏、竖屏和静置 | The same physical turn aims in the same screen direction. A stationary phone stays still after calibration. |
| 右键、LT、常开和右摇杆模式 | Gating, sensitivity, inversion, saturation and release work without switching input modes unexpectedly. |
| 后台、蓝牙断开、桌面暂停、短时断网 | The controller releases. A held button cannot reactivate the old state after a stall. |
| 驱动缺失、旧版主机、未授权、服务模式 | No gamepad is created. Touch and keyboard controls remain usable. |
| 退出后查看 Windows | The session's virtual controller disappears. Existing devices remain available. |

[English setup](../README.en.md#gamepad-and-gyro-preview) · [隐私说明](../PRIVACY.md) · [安全限制](../SECURITY.md)
