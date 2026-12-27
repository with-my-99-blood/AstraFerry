# 1.5.0 控制端技术说明

参阅[更新与排障](release-1.5.0.md)、[真机验收](acceptance-1.5.0.md)和[输入协议](input-protocol-v1.md)。

## 先确认页面来自哪一端

| 连接方式 | 控制页面来源 | 修改后需要更新 |
| --- | --- | --- |
| 手机浏览器访问主机或配对服务 | [Go 内嵌资源](../lan-host/web/assets.go) | 对应的 Windows 程序 |
| Android 保存设备后连接 | APK 内的同一套 HTML、CSS 和 JS | Android APK |

两端共用 [lan-host/web](../lan-host/web)。添加脚本时同步检查 [index.html](../lan-host/web/index.html) 的加载顺序、[MobileLink.kt](../android-client/app/src/main/java/com/remoteinput/android/MobileLink.kt) 的资源白名单与 MIME 类型。配对模式从 `https://controller.invalid/` 加载本地资源。若电脑端更新后手机仍显示旧菜单，先核对 APK 的构建批次。

## 语言与横屏

- Windows 在 [Launcher.cs](../launcher/Launcher.cs) 启动时读取 `launcher.cfg` 中的 `ui_language`，重启生效。修改显示文案时保留主机日志中由启动器解析的前缀及协议字段。
- Android 通过 AppCompat 选择应用语言。内置页面由应用传入 `lang`。普通浏览器按 `remote-input.ui-language.v1` 或系统语言选择。[locale.js](../lan-host/web/locale.js) 负责界面文字，用户输入与方案名保持原样。部分底层日志仍为中文。
- [controls.js](../lan-host/web/controls.js) 只在全屏菜单提供横屏开关。浏览器调用 Screen Orientation API，失败时提示手动旋转。退出时取消锁定，并忽略晚到的锁定结果。
- [RemoteWebActivity.kt](../android-client/app/src/main/java/com/remoteinput/android/RemoteWebActivity.kt) 在配对模式下处理内置页的主框架导航。用户手势触发 `remoteinput://rotation/landscape`，请求传感器横屏。解除时通过 `remoteinput://rotation/system` 恢复系统决定方向。多窗口与厂商限制需实机确认。

## 离线配置与画面坐标

Android 首页的「操控与按键布局」通过 `EXTRA_SETTINGS` 打开本地页面。该模式只提供打包资源，不创建 MobileLink 会话。它与已配对操控台使用同一个 WebView 来源，共用布局、灵敏度、准星与方向控制偏好。独立浏览器需通过布局代码交换方案。

视频按原始比例居中显示。触屏坐标由画面实际边界换算，左右或上下留白不接受桌面点击。自定义按键按整个可视区定位，可以使用留白区域。编辑时隐藏控制栏，收起后可将其拖到任一角落。

## 布局数据与兼容性

[layout.js](../lan-host/web/layout.js) 管理编辑状态，[input-guard.js](../lan-host/web/input-guard.js) 校验数据。进入编辑时请求释放按键并暂停远程输入。保存提交整个方案列表，取消丢弃草稿。存储写入失败时保留草稿。

| 数据 | 约定 |
| --- | --- |
| 本地存储 | `remote-input.profiles.v1` 保存当前索引和 1 至 20 套方案。名称唯一，最长 32 个 UTF-16 代码单元 |
| 首次迁移 | 新记录不存在时读取 `remote-input.fullscreen-layout.v1`，保存后仍保留旧记录。读取异常时禁止覆盖 |
| 控件 | 每套至多 18 个。坐标相对于布局区域，范围为 0 至 1。`null` 跟随默认布局，空数组隐藏所有控件 |
| 分享 | 文本最长 8192 个 UTF-16 代码单元。只携带格式、版本和控件。导入为新方案，保存后生效 |

可粘贴到「导入与导出」试验的单个圆形鼠标左键布局如下。

```json
{"format":"AstraFerry.layout","version":1,"keys":[{"value":"b:0","x":0.8,"y":0.7,"scale":1,"shape":"circle","opacity":0.6}]}
```

## 性能浮窗与排查

[app-session.js](../lan-host/web/app-session.js) 在心跳中读取 WebRTC 统计。帧率、码率、解码和丢包按同一接收流的相邻样本计算。浮窗使用间隔至少 750 毫秒且小于 3 秒的样本。切换前后台会废弃未完成的统计请求。换流、计数回退或长间隔后等待新基线。

| 指标 | 计算与解释 |
| --- | --- |
| 分辨率、FPS | 当前接收帧宽高，解码帧数增量除以秒数。无法据此推断游戏原生帧率 |
| Mb/s | 接收字节增量乘 8，再除以秒数和一百万 |
| RTT | ICE 候选对的往返时间换算为毫秒，未覆盖采集、编码与显示 |
| 解码 | 总解码时间增量除以新增解码帧数，转换成毫秒 |
| 丢包 | 丢失包增量占收到与丢失包增量之和的比例，无有效分母时省略 |

浮窗不显示网络地址。菜单底部的连接详情可能显示主机地址。连接失败时的脱敏行由 [connection-check.js](../lan-host/web/connection-check.js) 按固定类别生成；连接中「复制连接诊断」另含版本、媒体和网络统计。录屏时避开详情和配对页。手柄与 Safari 的[独立检测页](../diagnostics/input-check.html)只观察本机能力，不能用于证明已实现手柄转发或 iOS 原生支持。

## 回归入口

在仓库根目录打开 PowerShell，使用已配置的 Node、Go、JDK 17 与 Android SDK。

```powershell
node --test lan-host/web/video-offer.test.cjs lan-host/web/input-guard.test.cjs lan-host/web/pointer.test.cjs lan-host/web/layout.test.cjs lan-host/web/connection-check.test.cjs
go -C lan-host test ./...
Push-Location android-client
try {
    .\gradlew.bat :app:assembleDebug :app:testDebugUnitTest :app:testReleaseUnitTest
} finally {
    Pop-Location
}
```

Windows 演练参见[构建说明](../signpath/README.md)。交付前同时核对 APK 的 assets、主机与配对服务内嵌的页面。真机测试另记网络和设备条件。
