# 星渡 1.4.x 首次集中发布计划

历史计划，当前版本参见[1.5.0 说明](release-1.5.0.md)。

目标是让第一次接触星渡的人能看懂用途、完成一次连接，并留下可复现的反馈。以下为筹备稿。v1.4.0 已发布，Windows 自研程序未签名。本次 SignPath 申请因项目知名度不足未获批准。后续积累可核实的使用反馈、下载数据和独立引用，保留来源及统计区间。新版另发标签，保留旧包和校验值。

## 发布前

- [ ] 准备一台干净的 Windows x64 测试机和一台 Android 手机。使用最终 ZIP 从零解压，分别走浏览器临时连接、扫码配对、异地重连、撤销和卸载。按[触控用例](archive/touch-2026-12-26.md)复测，记录客户端版本。旧 APK 内置页面不会随电脑升级。
- [ ] 录制中文主片、英文字幕和无旁白竖屏剪辑。GitHub 首页首屏放一张实拍图、一条视频链接和下载入口。画面覆盖按住移动、滑动瞄准、松手释放。拍摄前清空通知和私人窗口，遮住二维码、配对码、地址及设备名。
- [ ] 用[测试记录表](launch-benchmark.csv)分别记录局域网、异地直连和中继。每组固定同一场景与时长，记录无法确定的路径为 unknown。保留卡顿和断连样本。只公布完成验证的组合。
- [ ] 按[签名流程](../signpath/README.md)复核最终提交、CI、两次审批、证书、时间戳和安装器清单。解压发行 ZIP 再验 8 个自研程序。未获批或未通过验证时暂缓签名版宣传。
- [ ] 用未登录浏览器确认发行说明、下载链接、校验值、[签名政策](../CODE_SIGNING.md)、[卸载说明](../PRIVACY.md)和问题反馈入口均可用。各平台发帖前核对当日自荐规则，主动说明作者身份。

## 主片分镜与双语字幕

| 时间 | 镜头 | 中文字幕 | English captions |
| --- | --- | --- | --- |
| 0–6 秒 | 同框拍两手和手机，左手移动，右手拉弓转向后松开 | 右手按住蓄力，手指滑动就能瞄准。 | Hold to charge, drag to aim, release to fire. |
| 6–13 秒 | 切到电脑和手机同框，标注本段真实网络环境 | 游戏跑在电脑上，手机负责显示和操作。 | The PC runs the game. The phone shows the stream and sends input. |
| 13–25 秒 | 录制选择局域网、启动主机、临时连接，跳过凭据画面 | 第一次试用，在同一个可信 Wi-Fi 下打开手机浏览器。 | Start on trusted Wi-Fi and open the host address in your phone browser. |
| 25–37 秒 | 调整按键大小、形状和透明度，保存后返回游戏 | 把常用按键放到拇指够得着的位置。 | Put the controls where your thumbs naturally rest. |
| 37–50 秒 | 异地实测连续原速镜头，旁边显示实际接收帧率和码率 | 这一段是异地连接，画面旁边是本次实测数据。 | This session runs across separate networks. The figures are from this run. |
| 50–60 秒 | 手机断开，电脑撤销设备，展示仓库与 Releases | 搜索 AstraFerry，从 GitHub 下载。 | Find AstraFerry on GitHub and open Releases. |

横屏主片接着讲首次连接、异地组网、权限边界和测试条件。竖屏短片使用第一、第四、最后一段。不同网络拍摄的镜头分别标注。只有实测成功后才使用对应字幕。

## 分渠道发布草稿

统一入口为 [项目主页](https://github.com/with-my-99-blood/AstraFerry) 和 [下载页](https://github.com/with-my-99-blood/AstraFerry/releases)。发布当天将下载链接换成实际验证的版本页。以下文案均未发送。

### 发布日 · GitHub 与 B 站

**B 站标题**　电脑留在宿舍，手机能不能边走位边蓄力瞄准？我写了个开源串流工具

**简介**　我做了星渡 AstraFerry，把 Windows 电脑的画面传到手机上。开发时最费心的一个细节，是手指滑出攻击键以后，既要继续蓄力，又要跟着手指转动视角。这期从实机操作开始，演示怎么连接、怎么摆按键，再看异地网络下的表现。欢迎带上手机型号和网络环境交流，别贴配对码。

**GitHub**　发行说明按“实机片段 → Windows 下载与校验 → 对应 Android 版本 → 升级服务 → 已知限制 → 反馈”排序。单独列出首次连接与已配对用户的更新区别。

### 第 1 天 · V2EX 与酷安

**V2EX**　[开源自荐] 我做了个能一边按住 WASD、一边滑屏瞄准的 Windows 串流工具

我最初遇到的问题是，手机上模拟一次点击很容易，但连续按住、拖出按键、另一根手指同时移动时，电脑应该什么时候松键？星渡按触点跟踪输入，按键和指针移动分别传输。Windows 端用 Rust 采集、Go 处理 WebRTC，浏览器就能先试。想请大家帮忙观察两个场景，滑出按键后会不会意外松开，切到后台再回来会不会卡键。源码和测试用例都在仓库里。

**酷安**　手机串流 PC 游戏，先用浏览器试一局。电脑和手机连同一个可信 Wi-Fi，电脑选「局域网 → 启动主机 → 临时连接」，手机打开显示的地址。全屏后把攻击键放到右手拇指下面，试试按住再滑动。反馈时请写明手机型号、系统版本、浏览器或 APK 版本。

### 第 2～3 天 · Reddit 与 Hacker News

**Reddit title**　I built AstraFerry to control PC games from a phone with customizable touch controls

I wanted to hold a movement key with one thumb and drag to aim with the other, even after my finger left the attack button. AstraFerry streams a Windows desktop to Android or a browser over WebRTC. You can try it on a trusted LAN or use a private network for remote access. The current interface uses Chinese labels, with an English setup guide. I'd love feedback on touch controls, especially what happens when you switch apps while holding a key.

**Show HN**　Show HN: AstraFerry – Stream a Windows desktop to a phone with multi-touch input

I built the input layer around independent touch points. Key transitions travel over a reliable channel, while pointer motion can skip stale updates. The Windows host uses Go and Rust. The repository includes a browser client, an Android app and a self-hosted pairing service. I'd be interested in how others test stuck keys and measure input-to-display latency across devices.

英文界面上线后据实更新语言说明。优先选择允许自荐且主题相符的一个社区，先回答问题，再决定是否继续发布。

### 第 4～7 天 · 抖音、小红书与 X

**抖音**　按住，滑动，松手。这三个动作在手机上怎么传给电脑？前 6 秒保留原速实拍，后半段展示按键布局编辑。

**小红书**　我的手机串流按键布局。图 1 展示双手握姿，图 2 标出触控区，图 3 演示透明度，图 4 给出首次连接步骤与常见超时原因。

**X**　Hold to charge. Drag to aim. Lift to fire. I built AstraFerry so one thumb can handle all three while the other keeps moving. Here’s a real-time demo of the open-source Windows host and phone controls.

### 第 2 周 · 知乎、掘金、CSDN 与个人作品集

技术长文题目为《为什么手指滑出按键后，电脑还得继续按住？》。按复现视频、输入事件时序、取消与断线、自动化测试、真机结果的顺序写。附[输入协议](input-protocol-v1.md)与[测试源码](../lan-host/web/pointer.test.cjs)。选择一个首发平台，其他平台根据受众改写摘要。Product Hunt 留到英文首连通过陌生用户测试后再评估。

## 如何判断这一轮有用

发布前、发布后第 1、7、30 天记录累计下载、Star、公开反馈和已复现问题。另记每个平台的首发链接、播放量与有效讨论。以自愿反馈记录完成首次连接的设备组合，不把访问、克隆或下载换算成活跃用户。不要在应用里为宣发加追踪。

作品集保留一段实机视频、一篇技术复盘、一张含测试条件的结果表和一个从反馈到修复的公开案例。履历里分别注明个人负责的模块、实测环境和统计日期。
