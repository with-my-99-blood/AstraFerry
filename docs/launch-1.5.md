# 星渡 1.5.0 演示与平台素材

[项目主页](https://github.com/with-my-99-blood/AstraFerry) · [下载](https://github.com/with-my-99-blood/AstraFerry/releases) · [快速开始](../QuickStart.md) · [实测记录表](launch-benchmark.csv)

以下游戏镜头都是待实录方案。录制时选实际能运行的单机游戏，成片标题只写实拍的那一款。关掉通知，避开二维码、配对码、账号、网络信息、菜单底部的主机地址和原始日志。原速展示双手，分开标注局域网和异地片段。

## GitHub 简介

**中文**　用 Android 或浏览器控制自己的 Windows 电脑。支持多指滑动瞄准、全屏边缘布键、离线布局分享和可选 EasyTier 组网。

**English**　Control your Windows PC from Android or a browser. Customize touch layouts, hold and drag to aim, and connect over LAN or an optional mesh VPN.

**首屏文案**　手机比电脑屏幕宽，两边的空白正好放按键。左手负责移动，右手按住动作键，滑出按钮继续转视角。星渡保留电脑画面的原始比例，按键则能排满整个手机屏幕。先用同一网络下的浏览器试连，想提前排好键位就用 Android 版。

**English introduction**　Put controls in the margins of a wide phone screen while keeping your PC picture in proportion. Move with one thumb and drag off an action button to aim with the other. Start in a browser on your LAN, or build your layout offline on Android.

建议将第一段实录置于首屏，第二段放在布局说明旁。可选 Topics 包括 `webrtc`、`remote-desktop`、`game-streaming`、`android`、`windows`、`touch-controls`。

## GitHub GIF 拍摄脚本

### 片段一 · 12 秒 · 《艾尔登法环》候选

| 时间 | 实拍动作 | 屏幕短字幕 |
| --- | --- | --- |
| 0–2 秒 | 俯拍横屏手机，两侧留白放移动和动作键。选安全、可自由转向的区域 | 保留画面比例 / Original aspect ratio |
| 2–5 秒 | 左拇指持续推动方向轮盘，右拇指按住已绑定的蓄力键 | 左手移动，右手长按 / Move and hold |
| 5–9 秒 | 不切镜。右指滑出按钮，缓慢转向地标。保持双手可见 | 滑出按键继续瞄准 / Drag to aim |
| 9–11 秒 | 右手松开，再松开左手，拍清按键高亮消失和角色实际反馈 | 松手释放 / Lift to release |
| 11–12 秒 | 收回双手回到起始构图。角落标实际网络类型 | AstraFerry 1.5.0 |

### 片段二 · 12 秒 · 《只狼》候选

| 时间 | 实拍动作 | 屏幕短字幕 |
| --- | --- | --- |
| 0–3 秒 | 在 Android 离线编辑页把格挡键拖到右侧留白 | 离线布键 / Edit offline |
| 3–5 秒 | 保存并展示「导入与导出」中的生成布局代码操作。只拍布局页 | 复用键位 / Share a layout |
| 5–7 秒 | 明确切到连接后的横屏画面，对照格挡键位置，略过整个配对过程 | 同一套布局 / Same layout |
| 7–11 秒 | 在训练区走位、转向、格挡，拍下实际反馈 | 走位与格挡 / Move and guard |
| 11–12 秒 | 松手，留出一秒看画面，再循环 | 星渡 / AstraFerry |

## B 站视频大纲

**标题**　手机玩 PC 单机，拇指总挡住画面？我给开源串流工具做了边缘布键

**备选**　从手机浏览器连上 Windows，到自己排一套《只狼》键位（仅在实际拍摄该游戏时使用）

- **00:00–00:25**　用一段双手原速镜头开场，先让观众看到移动、转向和松手。
- **00:25–01:25**　同一路由器首次连接。展示 Windows 普通模式和手机浏览器。用遮挡卡跳过配对凭据。
- **01:25–02:40**　同一画面对比按钮压住场景和把按钮移到留白处。展示离线编辑、保存、导出与导入。
- **02:40–04:20**　单机实录。选一个动作反复做，交代网络、电脑和手机，保留失误、停顿和重连。
- **04:20–05:30**　演示一次失败和修复，例如误选仅本机网卡。再讲异地 EasyTier 和 VPN 授权。
- **05:30–06:30**　看性能浮窗，区分解码 FPS、游戏 FPS、网络 RTT 和操作反馈。说明 Windows 未签名、权限差异和游戏兼容限制。
- **06:30–07:00**　展示仓库、下载页和提问示例。邀请大家附设备、网络类型、复现过程和脱敏码。

**简介 / 置顶评论**　项目 https://github.com/with-my-99-blood/AstraFerry 。先用局域网和浏览器试一遍，普通控屏不用装系统服务。Windows 程序未签名，请核对下载页的 SHA-256。有问题可以告诉我卡在哪一步，别贴二维码、地址或原始日志。

## CSDN 技术帖

### 用 WebRTC 做手机控 PC，如何让两根手指同时移动和瞄准？

我在做一个叫星渡（AstraFerry）的开源项目。电脑运行 Windows 主机，手机在浏览器或 Android 应用里接收画面，再把触控转换成键盘和鼠标输入。做游戏布局时，我遇到的第一个问题很简单。右手按住攻击键以后，手指滑出按钮，究竟算松手还是转动视角？

#### 1. 一根手指可以同时做两件事

在普通按钮上，手指滑出边界经常意味着取消操作。但玩家想做的可能是按住蓄力，再拖动视角瞄准。星渡在 `lan-host/web/app-pointer.js` 中用 `pointerId` 跟踪每根手指。对于支持滑动瞄准的动作键，按下后保留持有状态，滑动则发送相对鼠标位移。左手仍能继续操作方向键。

松手要考虑的情况比按下更多。触点取消、切换应用、旋转屏幕、进入编辑模式，都可能让正常的抬起事件缺席。回归时我会专门做一个动作，按住移动和攻击，切到后台，再回到前台，检查有没有残留输入。

#### 2. 为什么输入要分两条通道

假设一秒里有很多次鼠标移动，最后还有一次松开鼠标。网络波动时，重新发送一串旧位移可能让镜头继续移动，而漏掉最后一次松开会让操作一直保持。

星渡把输入分到两个 WebRTC DataChannel。按键、按钮、滚轮和文字走可靠有序的 `input-control-v1`。相对位移和绝对位置走 `input-motion-v1`，设置 `ordered: false` 和 `maxRetransmits: 0`。后者丢包会损失对应位移，换来减少重传旧动作的等待。

这两条通道之间没有天然的先后关系。一次重置后，怎么避免上一次操作的迟到位移影响新画面？协议给位移带上 `epoch` 和序号。重置时切换代次，输入桥释放旧按键，接收端过滤过期或重复动作。细节可以看仓库的 `docs/input-protocol-v1.md` 和 `core/src/session.rs`。

#### 3. 把视频坐标和按键坐标分开

把 16:10 的桌面放到更宽的手机上，保持比例会留下空白。桌面点按需要按实际视频矩形换算，空白处不能算成桌面点击。按键布局则按整块手机可视区保存相对位置。这样，格挡键可以在画面外，桌面按钮仍在画面内的正确位置。

Android 版还把同一套 HTML、CSS 和 JavaScript 放进 APK。首页可以离线改布局，连接后沿用同一份本地存储。下面是单个圆形鼠标左键的布局代码，导入预览后再保存。

```json
{"format":"AstraFerry.layout","version":1,"keys":[{"value":"b:0","x":0.8,"y":0.7,"scale":1,"shape":"circle","opacity":0.6}]}
```

这个设计也带来一个升级细节。浏览器读取电脑提供的页面，已配对的 Android 使用 APK 里的页面。如果电脑升级后手机仍然显示旧菜单，就要看手机安装的是哪个版本。

#### 4. 如何从零复现

下载 Windows x64 ZIP，核对 SHA-256，完整解压后打开 `remote-input.exe`。让手机和电脑连同一路由器，选择「局域网 → 启动主机」。点「临时连接」，用手机浏览器打开显示的地址并输入配对码。只在可信网络使用这个 HTTP 入口。

想重现一个典型的首连问题，可以先在未启动时选择仅本机地址，运行「连接自检」查看 N03，再换成手机可达的网卡，启动后重试。手机连不上时，先分辨是访问主机失败、配对被拒还是连接通道没建好。1.5.0 的失败页把阶段和状态码单独列出来，方便反馈，也减少发出原始日志的需要。

测性能时建议用同一场景各跑一分钟，记录网络类型、目标画质、接收分辨率、解码帧率和丢包。网络 RTT 只反映往返时间，不能代替从触屏到看到反馈的总延迟。

项目地址 https://github.com/with-my-99-blood/AstraFerry ，采用 MPL-2.0。Windows 自研程序目前未签名，普通权限不能控制管理员窗口，部分游戏可能不接收模拟输入。请只在自己拥有或获授权的电脑上使用。欢迎分享能复现的问题，尤其是多指松手、横竖屏切换和第一次配对。

## V2EX · 分享创造

**做了个开源的 Windows 串流工具，想听听大家第一次连接卡在哪**

星渡可以用手机浏览器控制 Windows。做它的起因是我想一边按住移动，一边用另一根手指滑动瞄准，还能把遮住画面的按钮挪到宽屏手机两侧。

1.5.0 加了连接引导和脱敏自检。同一路由器里用普通权限启动，浏览器临时配对就能试。Android 版还能离线排键、分享布局代码，用 EasyTier 异地组网。Windows 未签名，下载前请核对校验值。暂时没有原生 iOS 和手柄转发。

源码 https://github.com/with-my-99-blood/AstraFerry 。想听两类反馈，第一次连接哪个步骤不直观，以及按住动作键再滑动时，松手是否符合预期。只贴脱敏码就好，别贴完整日志。

## 小红书 · 图文

**手机串流两边的黑边，我拿来放按键了**

手机横过来看电脑，画面两边常常空一截。我把格挡、翻滚这些常用键挪到了边上，留出中间看场景。左手移动，右手按住动作键滑动转向，画面还保留原来的比例。

这是我做的开源工具「星渡 AstraFerry」。同一个路由器下用手机浏览器就能先试。Android 上可以不连电脑先排键位，调好透明度、大小，再把布局代码分享给朋友。

电脑要保持开机。Windows 程序未签名，记得核对发行校验值。不同游戏对模拟键鼠的支持也不一样。GitHub 搜索 with-my-99-blood/AstraFerry。

#独立开发 #开源项目 #单机游戏 #手机串流

配图顺序建议用双手横握、按键遮挡对比、离线编辑、布局导入、连接自检五张图。

## 抖音 / 视频号 / B 站竖屏

**约 38 秒**　前 6 秒双手移动和转视角，6–14 秒对比按键移到两侧前后，14–23 秒展示离线保存，23–30 秒切到连接后实际操作，最后 8 秒展示项目名、Windows 未签名提示和下载入口。

**配文**　串流时把按键挪出游戏画面，双手操作会怎样？星渡支持全屏布键、长按滑动和离线布局分享。电脑负责运行游戏和设置画质，手机负责操控。源码在 GitHub 的 with-my-99-blood/AstraFerry。Windows 程序未签名，请核对下载校验值。

## Reddit

**I built an open-source Windows streaming tool that lets you put touch controls outside the game picture**

My phone is wider than my monitor. I wanted to keep the original picture and use the empty margins for buttons. In AstraFerry you can hold a movement key with one thumb, then press an action button and drag off it to aim with the other.

A browser on the same trusted LAN is enough to try it. The Android app adds offline layout editing, layout codes and optional EasyTier networking. Version 1.5.0 also adds a connection guide and a small diagnostic report you can share without pasting raw logs.

The Windows binaries are unsigned. Check the release hashes or build from source. Some games ignore simulated input, and the experience depends on the host, network and decoder. There is no native iOS app or gamepad forwarding yet.

I would love feedback on first-time pairing and whether controls release cleanly after switching apps. Please leave addresses and pairing details out of screenshots.

Source and downloads: https://github.com/with-my-99-blood/AstraFerry
