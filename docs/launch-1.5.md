# 星渡 AstraFerry 1.5.0 宣传方案

**电脑留在家，出门用手机接着玩。**

最想让人看懂的一幕，是玩家昨晚在电脑上停在某个地点，今天午休拿出手机，操作同一个角色继续往前走。游戏和存档一直在自己的 Windows 电脑上，不需要另外同步进度。星渡免费开源，把电脑画面传到手机，再把两根拇指的动作传回去。

[项目主页](https://github.com/with-my-99-blood/AstraFerry) · [正式版和 SHA-256](https://github.com/with-my-99-blood/AstraFerry/releases/tag/v1.5.0) · [快速开始](https://github.com/with-my-99-blood/AstraFerry/blob/v1.5.0/QuickStart.md)

### 一次拍摄，回答三个问题

| 观众的问题 | 怎么拍 | 用在哪 |
| --- | --- | --- |
| 真能接着上次的进度吗？ | 在 PC 选一处有辨识度的地标，记下角色装备和朝向。在另一地点重新连接，拍清同一地标和角色，再走到下一个路口 | B 站开场、抖音、GitHub 第一段 GIF |
| 没带手柄怎么操作？ | 双拇指、按钮反馈和游戏画面同框，原速拍一段移动、转向、松手。留下一次调整前后的对比 | 小黑盒、GitHub 第二段 GIF、Reddit |
| 我能不能自己试？ | 录制同网浏览器首次连接，再单独录制已配置组网的手机用移动网络重连 | 小红书、视频号、V2EX、B 站教程 |

**先拍后发。** 优先选《只狼》训练区或《艾尔登法环》单机探索，先测按键映射和输入兼容性。只在实录成功后使用对应游戏名、场景和实测数据。只有同网素材时，开场改为“离开电脑桌，躺沙发上接着玩”，不要剪成异地实测。

**拍摄准备。** 两端先完成授权。异地示例需提前配置 EasyTier 或已有组网，电脑保持开机、唤醒、联网，运行星渡主机，并预先打开游戏。先在电脑旁用手机关闭 Wi-Fi，走移动网络重新连接，确认能操作。换网、等待与重新连接要明确交代。

**剪辑检查。** 隐去二维码、配对码、网络名、密钥、主机地址、账号、通知和原始日志。菜单底部也可能出现地址。实录注明机型、网络、电脑画质设置；网络 RTT 和解码 FPS 分别标明，不能当作端到端延迟和游戏帧率。

### 推荐发布顺序

1. GitHub 先提供下载、快速开始和可复现的演示。没有实拍时只放文案。
2. B 站发完整体验，小黑盒发单机操作片段。先看观众最关心存档、触控还是异地连接。
3. 小红书和视频号回答“出门前怎么配”，抖音和 B 站竖屏分别剪故事版与操作版。
4. CSDN 讲输入实现，V2EX 收集首次使用反馈，Reddit 讨论触控取舍。社区发帖注明作者身份，按各版块自荐规则调整。

### 反馈怎么记

按平台分开记录发布后 24 小时和 7 天的有效提问、主动报告首连成功的人数、复现成功的问题和用户分享的布局。浏览量和下载数单列，不能直接推算活跃用户。把反复出现的问题补到置顶评论。

---

## GitHub · 中英文首屏

### About

Play your own Windows PC games on your phone. Free and open source, with browser access, customizable touch controls and optional EasyTier remote play.

### 中文首屏

**电脑留在家，出门用手机接着玩。**

昨晚在电脑上打到哪，今天就从哪接着玩。星渡把你自己的 Windows 电脑画面串流到手机，游戏继续读写电脑上的那份存档。左手移动，右手按住动作键滑动转向，松开手指释放按键。

- **先在家试。** 同一可信网络下，Windows 启动主机，手机浏览器打开「临时连接」给出的地址，输入配对码。普通控屏无需安装系统服务。
- **配一套趁手的按键。** Android 支持扫码配对、离线编辑和分享布局代码。不同游戏可以各存一套。
- **出门前试一次异地连接。** 两端提前加入同一组网，例如 EasyTier。保持电脑开机、联网、不休眠，星渡主机和游戏继续运行。

[下载 1.5.0 · Windows x64 / Android 8+ ARM64](https://github.com/with-my-99-blood/AstraFerry/releases/tag/v1.5.0) · [快速开始](https://github.com/with-my-99-blood/AstraFerry/blob/v1.5.0/QuickStart.md) · [MPL-2.0](https://github.com/with-my-99-blood/AstraFerry/blob/v1.5.0/LICENSE)

星渡免费开源，无需订阅云游戏服务。Windows 程序未签名，请核对发行页 SHA-256。游戏是否接受模拟输入以及实际操作体验取决于游戏、设备和网络。

### English opener

**Leave the PC at home. Pick up your game on your phone.**

Your game keeps running on your Windows PC, using the same save. AstraFerry streams the picture to your phone and sends your touches back as keyboard and mouse input. Move with one thumb and hold an action button with the other, then drag to turn the camera.

- **Try it at home.** Start the Windows host on a trusted LAN. Open **Temporary connection** and use the address and code in your phone browser.
- **Make the controls yours.** Pair the Android app by QR code, edit layouts offline and share them as layout codes.
- **Play away from home.** Set up a mesh VPN such as EasyTier ahead of time. Leave the PC awake and online with the host and game running. Test a fresh connection over mobile data before leaving.

[Get v1.5.0 for Windows x64 and Android ARM64](https://github.com/with-my-99-blood/AstraFerry/releases/tag/v1.5.0) · [Quick start](https://github.com/with-my-99-blood/AstraFerry/blob/v1.5.0/README.en.md#quick-start) · [MPL-2.0](https://github.com/with-my-99-blood/AstraFerry/blob/v1.5.0/LICENSE)

Free and open source. No cloud gaming subscription required. Windows binaries are unsigned. Verify the release checksums before use. Game compatibility and performance vary.

---

## GitHub GIF · 两段实拍分镜

第一段放在首屏简介之后，第二段放在触控说明旁。建议横向构图、原速拍摄，先保留清晰母片，再导出轻量循环动图。字幕提供中英两版，分别用于对应 README。

### 01 · 昨晚停在这里，今天接着走 · 12 秒

候选《艾尔登法环》单机探索。选择安静的地标，避免让角色留在危险区域。

| 时间 | 画面与动作 | 字幕 |
| --- | --- | --- |
| 0–3 秒 | 固定机位拍电脑屏幕。角色站在醒目的地标前，构图保留一件容易辨认的装备 | 昨晚，家里的电脑 / Last night on my PC |
| 3–5 秒 | 匹配剪辑到另一地点的横屏手机。同一地标、装备和朝向，保留手机边框和双手 | 午休，重新连回家 / Lunch break, reconnected |
| 5–10 秒 | 手机端原速走过地标、转向、停住。只用实际异地素材，角落标真实网络 | 游戏还在家里运行 / Still running on my PC |
| 10–12 秒 | 稳住画面，让观众看清新位置。短淡出后循环 | 同一份存档 / Same save |

两处拍摄若在同一天，把时间改成“出门前 / 到达后”。图注交代已经提前配好组网，中间省略重新连接过程。

### 02 · 右手松开，左手还在走 · 10 秒

候选《只狼》训练区。先核实当前游戏允许格挡时移动和转向，关闭目标锁定。若动作受限，改用实际可同时移动和转向的动作键。

| 时间 | 画面与动作 | 字幕 |
| --- | --- | --- |
| 0–2 秒 | 俯拍横握手机，左手推动方向轮盘，角色开始走 | 左手移动 / Move |
| 2–5 秒 | 右拇指按住格挡键，滑出图标继续转动视角，左手保持移动 | 按住再滑动 / Hold and drag |
| 5–8 秒 | 只抬右手，拍到按键高亮熄灭和角色继续走的反馈 | 松开右手 / Release one thumb |
| 8–10 秒 | 左手松开，角色停下，回到相近的构图 | 两手独立操作 / Independent controls |

全程一个镜头，保留双手。避免用剪辑或后期亮键代替游戏实际响应。

---

## B 站 · 5 分半视频大纲

**主标题**　出门只带手机，怎么继续玩家里的 PC 游戏？我写了个开源串流工具

**实录后可选**　昨晚没打过的《只狼》，午休用手机再试一次｜星渡 1.5.0

**封面**　左侧小图是电脑上的角色背影，右侧大图是双手横握手机、同一角色站在同一地点。封面大字“电脑在家，手机接着打”，角标“免费开源”。只用实际拍到的游戏。

| 时间 | 章节 | 观众要看到什么 |
| --- | --- | --- |
| 0:00–0:20 | 昨晚卡在这儿 | PC 地标切到异地手机。先给 8 秒不切镜的走位和转向，再亮项目名 |
| 0:20–0:55 | 存档怎么过来的 | 一张简图说明游戏运行在家里的电脑，手机收画面、发键鼠。展示同一角色和装备，交代电脑一直开着 |
| 0:55–1:45 | 第一次先在家试 | 完整解压并打开主机，局域网临时连接。配对过程遮码，看到桌面后试双击，再切到电脑上已打开的游戏 |
| 1:45–2:55 | 两根拇指够不够用 | 先用默认布局走一遍，再把常用动作挪到拇指自然落点。实拍移动、按住滑动、松手。保留一次按错和调整过程 |
| 2:55–4:05 | 出门前的那次试连 | 两端配置 EasyTier，安卓扫码并按需授权 VPN。让手机关闭 Wi-Fi 后主动重新连接。展示一次自检提示，说明如何修复 |
| 4:05–5:05 | 真的到了外面 | 用真实异地网络重复同一段动作，说明电脑、手机和网络。保留卡顿或失败片段。浮窗只辅助解释，不用数字代替手感 |
| 5:05–5:30 | 哪些人适合试 | 交代电脑要保持唤醒、部分游戏不接受模拟输入、Windows 未签名，再给出下载位置 |

### 简介栏

出门没带电脑，也想继续玩昨晚那份存档。我做了星渡 AstraFerry，让游戏留在自己的 Windows 电脑上，手机负责显示和操作。这期从局域网试连讲到出门前的组网准备，也看看只有两个拇指时，哪些动作好用，哪些还得调。

星渡免费开源，普通同网控屏可以先用浏览器。异地需提前配置，电脑要保持开机联网并运行星渡。Windows 程序未签名，请核对发行页 SHA-256。

下载与源码 https://github.com/with-my-99-blood/AstraFerry/releases/tag/v1.5.0

### 置顶评论

如果只给右手拇指留三个键，你会选翻滚、格挡、攻击，还是别的组合？欢迎带上游戏名分享布局代码。遇到连接问题请写两端版本、网络类型和卡住的步骤，别贴配对页、地址或组网密钥。

---

## CSDN · 完整技术帖

### 用 WebRTC 串流 PC 游戏，右手松开蓄力时，左手怎样继续移动？

把电脑画面传到手机之后，我想做一件很具体的事。左手按住前进，右手按住蓄力，滑动调整朝向，然后松开右手。最后，角色应该继续往前走。

如果右手滑出按钮就触发抬起，蓄力会提前结束。如果两根手指共用一份按下状态，右手松开时，角色可能跟着停下。如果游戏时接了一个电话，页面甚至可能收不到正常的抬起事件。

这是我做开源串流工具星渡（AstraFerry）时需要处理的一组问题。下文以已经发布的 1.5.0 为例，从手机触点跟到 Windows 输入桥。

#### 先把画面连起来

游戏和存档都留在自己的 Windows 电脑上。电脑采集、编码并发送画面，手机显示视频，回传键鼠动作。手机不需要一份移植版游戏，出门也不用再拷一份存档。

想复现可以先用同一台路由器。下载 Windows x64 ZIP，核对 SHA-256，完整解压，运行 `remote-input.exe`，选「局域网 → 启动主机」。在手机浏览器打开「临时连接」给出的地址并输入配对码。这个 HTTP 入口只适合可信网络，不要直接映射到公网。

异地时我建议先在电脑旁给两端配好 EasyTier，手机换到移动网络再实际连一次。电脑要保持开机、联网、唤醒，主机和组网要持续运行。手机连回的仍然是同一台电脑。

#### 一根手指可以有两份工作

先看 [app-pointer.js](https://github.com/with-my-99-blood/AstraFerry/blob/v1.5.0/lan-host/web/app-pointer.js)。浏览器给每个活动触点分配 `pointerId`，控制页据此记住哪根手指按住了哪个键。对于允许滑动瞄准的按钮，触点还记录上一次的位置。手指滑出图标后，按住状态可以继续保留，后续位移用来转向。

把开头的动作拆开，就能看出哪里容易出错。

| 手指动作 | 电脑应收到的输入 | 此时仍按住 |
| --- | --- | --- |
| 左手按住前进 | W 按下 | W |
| 右手按住绑定到鼠标左键的动作 | 鼠标左键按下 | W、鼠标左键 |
| 右手滑出按钮 | 相对鼠标位移 | W、鼠标左键 |
| 右手松开 | 鼠标左键抬起 | W |
| 左手松开 | W 抬起 | 无 |

实际实现还要处理 `pointercancel` 和 `lostpointercapture`。这两条路径也需要清理对应触点，否则一次系统手势就可能让游戏里的按键一直处于按下状态。

#### 按键和位移为什么分开发

假设刚才那段转向产生了几十条位移。网络抖动时，一条旧位移迟到，可能让镜头在松手之后又动一下。另一边，按键按下和抬起的顺序却非常重要。星渡在同一条 WebRTC 连接里建立了两条 DataChannel。

```js
// 摘取通道配置，省略会话管理
const control = pc.createDataChannel("input-control-v1", { ordered: true });
const motion = pc.createDataChannel("input-motion-v1", {
  ordered: false, maxRetransmits: 0
});
```

控制通道按序可靠传递按键、按钮、滚轮和文字。移动通道允许乱序，不重传历史位移。代价也很明确，丢掉一条相对移动消息就会少走那一段距离。

两个通道没有共同的到达顺序。考虑一次切后台后的重置。如果新的重置消息先到，上一次操作的位移随后才到，旧消息还该不该执行？

[输入状态机](https://github.com/with-my-99-blood/AstraFerry/blob/v1.5.0/core/src/session.rs) 用 `epoch` 区分重置前后的输入。重置时释放旧按键，后续位移必须属于当前代次。举例来说，重置已经切到第 8 代，第 7 代的位移即使刚刚到达也会被丢弃。同一代内还要检查序号，避免重复处理位移。完整字段见[输入协议](https://github.com/with-my-99-blood/AstraFerry/blob/v1.5.0/docs/input-protocol-v1.md)。

#### 我会怎么测一次“松手”

1. 在自己电脑上打开允许模拟键鼠的单机游戏，选择训练区。先在局域网做表中的动作，左右手交换松开顺序再试一次。
2. 保持两根手指按下，切到手机后台再返回。记录输入恢复后，有没有按键残留或视角继续转动。
3. 保持电脑画质和场景相同，换到已配好的异地网络，断开后重新连接，再做一次。遇到问题先记下卡住的步骤，别把配对截图贴进评论区。

如果要比较网络和操作手感，记得把性能浮窗里的解码 FPS、网络 RTT 和实际触控反馈分开。要估算触控到显示的总时间，可以用另一台设备把手指与手机画面拍在同一帧里，逐帧观察。单看 RTT 得不到这个结果。

星渡以 MPL-2.0 开源，Windows 自研程序目前未签名。普通权限主机无法操作管理员窗口，游戏也可能拒绝模拟输入。欢迎在自己的设备上复现，带上手机型号、网络类型、复现步骤和脱敏诊断码反馈。

[源码](https://github.com/with-my-99-blood/AstraFerry) · [1.5.0 下载及校验值](https://github.com/with-my-99-blood/AstraFerry/releases/tag/v1.5.0)

---

## V2EX · 分享创造

### [开源自荐] 我做了个手机玩自家 PC 游戏的串流工具，想请大家试一次首连

大家好，我是星渡 AstraFerry 的作者。想解决的场景很简单，周末只带手机出门，晚上想继续玩家里电脑上的单机游戏。我的做法是让游戏和存档留在自己的电脑上，手机把触摸动作转换成键鼠输入。

第一次可以先不装手机 App。在同一个可信网络里，Windows 解压启动主机，手机浏览器打开临时连接，输入配对码就能试。普通桌面控屏不要求管理员模式，也不用装系统服务。

真正让我花时间的是右手拇指。按住一个动作键之后，如果还得松开手去另一块区域滑屏，蓄力就断了。现在可以按住动作键直接往外拖，左手继续用轮盘移动。Android 支持离线排键和布局代码，出门前还能用 EasyTier 把两端组到一起。电脑需要保持唤醒、联网并运行主机。

这次 1.5.0 给三端补了连接引导和脱敏诊断。我想请第一次用的人试两件事。

1. 不看教程，只看界面，能不能从电脑启动走到手机看到画面？第一次犹豫是在哪个按钮？
2. 左手保持移动，右手按住动作键滑出去再松开。哪一个动作最容易误触？

反馈带上两端版本和脱敏诊断码就够了。不要贴原始日志、配对码、二维码或地址。

项目免费，MPL-2.0 开源。Windows 程序未签名，建议核对 SHA-256 或自行编译。游戏对模拟输入的支持有差异。

源码 https://github.com/with-my-99-blood/AstraFerry

下载 https://github.com/with-my-99-blood/AstraFerry/releases/tag/v1.5.0

---

## 小红书 · 图文

### 出门只带手机，电脑上的游戏怎么接着玩？

最想继续玩的偏偏是昨晚还没过的那一关，出门又不想背游戏本。

我做了个免费开源的小工具，叫「星渡」。家里的 Windows 电脑照常跑游戏，手机相当于一块能操作的屏幕。存档留在原来的电脑上，不用来回复制。

第一次用，我会分两步试。

**今晚先从书桌搬到沙发。** 电脑和手机连到同一个路由器，电脑打开星渡，选「局域网 → 启动主机」。手机浏览器打开「临时连接」显示的地址，填配对码。先试着走两步，转一下镜头。

**明天出门前，先关掉手机 Wi-Fi 试一次。** 想在外面玩，先给电脑和手机配好异地组网。用 Android 版可以扫电脑的「添加手机」二维码。两端加入同一 EasyTier 网络后，换移动数据重新连一次，确认能操作再走。

有个配键小建议，先横握手机，让拇指自然落在屏幕上，再把最常用的两个动作放在那个位置。剩下的键玩一会儿再加。Android 上不用连着电脑也能调布局。

别忘了让电脑保持开机联网、不休眠，星渡主机也要开着。外面用移动数据玩会消耗流量，手感看网络和游戏。GitHub 搜索 **with-my-99-blood/AstraFerry**，找 1.5.0。Windows 程序未签名，记得核对发布页的 SHA-256。

#开源软件 #单机游戏 #游戏串流 #安卓应用 #独立开发

### 配图顺序（发布时不复制本节）

1. **封面**　双手横握手机的生活照，标题“出门没带游戏本，进度怎么接着打？”
2. **原理**　PC 和手机的同一游戏场景，标出“游戏和存档在电脑上”。
3. **第一次试**　画出局域网三个按钮的路径，用示意图替代真实邀请。
4. **配键**　两枚拇指自然落点与编辑后的布局对照。
5. **出门清单**　电脑不休眠、组网在线、主机运行、移动数据重新试连。

---

## 抖音 / B 站竖屏 · 原速操作短片

### 抖音 · 30 秒故事版

**封面**　电脑还在家，这一关我接着打

| 时间 | 画面 | 叠字 |
| --- | --- | --- |
| 0–3 秒 | 家里 PC 上停在一处地标，切到另一地点手机上的同一角色 | 电脑没带，昨晚的进度还在 |
| 3–11 秒 | 双手实拍，走出一段路、转向、松开按键，不切镜 | 左手走位，右手转向 |
| 11–16 秒 | 画面缩到上半屏，下方画出电脑发画面、手机回传操作的两支箭头 | 游戏在自己的电脑上跑 |
| 16–24 秒 | 快切同网浏览器和异地重连两段画面，分别标清网络 | 在家先试，出门前配好组网 |
| 24–30 秒 | 项目名、下载入口，停留到可读 | 星渡 AstraFerry · 免费开源 |

**发布配文**

昨晚的 Boss 还没打过，出门只带手机，怎么再试一次？让游戏和存档留在家里的电脑上，手机连回去操作。免费开源的星渡 1.5.0 已发布，GitHub 搜 with-my-99-blood/AstraFerry。同网先用浏览器，异地提前配好组网。电脑要醒着、联网并运行星渡。Windows 包未签名，下载请核对 SHA-256。

### B 站竖屏 · 22 秒操作版

**标题**　按住蓄力还要转视角，拇指够用吗？

- **0–4 秒**　只拍右手。按住动作键，手指继续向外滑动。
- **4–14 秒**　拉到双手同框，左手开始移动，右手在保持按下时调整朝向。右手先松，左手继续走。
- **14–18 秒**　剪入离线编辑布局的镜头，标出右手按键和滑动路线。
- **18–22 秒**　游戏画面回到全屏，字幕引导查看主页的连接教程。长片上线前改用项目名和版本。

**发布配文**

把按住和转向交给同一根拇指。星渡让手机控制自己的 Windows 电脑，游戏照常在电脑上运行。你最希望一边按住哪个键，一边调整视角？

---

## Reddit · English post

### I built a free, open-source way to keep playing my PC games on my phone. How would you handle aiming with two thumbs?

I wanted to leave my laptop at home and still pick up a single-player game where I left off. I built AstraFerry around the PC I already own. It runs the game and keeps the save. My phone streams the picture and sends keyboard and mouse input back.

The interaction I’m most curious about is what happens when your right thumb runs out of room. In AstraFerry, you can hold an action button and drag off it to move the camera. Lift your right thumb to release the action while your left thumb keeps moving your character.

If you have a Windows x64 PC, you can try it in a phone browser on the same trusted network. The Android app also lets you edit layouts offline and share them as codes. For play away from home, set up a mesh VPN such as EasyTier first. Leave the host running and the PC awake and online.

I’m the developer. Version 1.5.0 is available under MPL-2.0. Windows builds are unsigned, so please verify the release checksums or build from source. Performance depends on the setup, and some games ignore simulated input.

If you play without a controller, would you prefer dragging off an action button to aim, or keeping a dedicated area for camera movement? I’d love to know which game shaped your preference.

[Source](https://github.com/with-my-99-blood/AstraFerry) · [v1.5.0 downloads and checksums](https://github.com/with-my-99-blood/AstraFerry/releases/tag/v1.5.0)

---

## 视频号 · 60 秒出门前检查

### 想在外面用手机玩电脑游戏？出门前先关一次 Wi-Fi

| 时间 | 内容 | 要拍清的地方 |
| --- | --- | --- |
| 0–8 秒 | 电脑前拿起手机，抛出问题“在家能连，出门也能连吗？” | 同框展示电脑运行游戏，手机显示串流画面 |
| 8–20 秒 | 区分“在同一路由器里”和“从外面连回家” | 一张两行对照卡。前者可用浏览器临时连接，后者演示已配置好的 EasyTier |
| 20–35 秒 | 展示电脑端已启动和手机已配对状态 | 电脑保持唤醒，主机和组网都在线。只拍状态文字，不露设备地址 |
| 35–50 秒 | 主动断开，关闭手机 Wi-Fi，确认移动数据可用，从 Android 首页重新连接 | 保留等待过程。若失败就拍连接自检，并在电脑旁处理 |
| 50–60 秒 | 手机实际转动视角，收尾停在四项检查卡 | 电脑不休眠、星渡运行、两端组网、换网重连成功 |

**发布配文**

很多人出门前会在家试一次串流。有个小细节，手机还连着家里的 Wi-Fi 时，这次测试未必走了异地网络。我的建议是，先把两端组网配好，趁人还在电脑旁，手机先断开控屏，切换到移动数据，再重新连接，实际操作几下。

我做的星渡 AstraFerry 可以让手机接着玩自己电脑上的游戏。工具免费开源，电脑需保持开机联网，手机流量按自己的套餐计算。GitHub 搜索 with-my-99-blood/AstraFerry，Windows 程序未签名，请核对发行校验值。

---

## 小黑盒 · 单机玩家讨论帖

### 只用两个拇指玩 PC 单机，右手边你会留哪三个键？

我做了个免费开源的串流工具，叫星渡。想解决的事很简单，假期出门只带手机，想继续玩家里电脑上的单机游戏。游戏和存档都在自己的 Windows 电脑上，手机负责看画面和操作。

串流之后有个挺现实的问题。左手管走位，右手得转视角，还要攻击、闪避、格挡。把整排键盘搬上去，手指根本忙不过来。

我在星渡里做了一个操作，右手按住动作键之后，手指可以直接滑出按钮去转视角，抬起来再释放。每个游戏也可以存不同的按键布局，Android 版能在没连电脑时先调好。

想听听动作游戏玩家的排法。如果给《只狼》排键，你会把格挡放到左手，让右手专心转向和攻击吗？换成《艾尔登法环》，你会把翻滚放在最顺手的位置，还是留给锁定目标？

想自己试的话，在同一网络用手机浏览器就能先连。异地要提前组网，电脑得保持开机联网并运行星渡。游戏对模拟键鼠的支持各有差异，上面两款是配键讨论示例。欢迎分享游戏名和键位图，截图前请遮住私人信息。

GitHub 搜索 **with-my-99-blood/AstraFerry**，版本 1.5.0。Windows 主机未签名，下载请核对发行页 SHA-256。
