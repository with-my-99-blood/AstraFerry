# 远程输入协议 v1

本协议只定义客户端到主机的输入。主机在认证授权后创建会话，同一交互式桌面同一时间只允许一个控制会话。两条通道属于同一连接；重连后创建新会话。

## 通道

| 标签（接入约定） | WebRTC 参数 | 数据 |
| --- | --- | --- |
| `input-control-v1` | `ordered: true`，保留默认可靠传输 | Reset、按键、鼠标按钮、滚轮、带坐标的鼠标按钮、已提交文字、可选手柄快照与断开 |
| `input-motion-v1` | `ordered: false, maxRetransmits: 0` | 相对位移、绝对位置 |

按键抬起或鼠标按钮释放丢失会导致状态卡住，因此它们与按下一样走可靠通道。丢掉单条移动消息只损失这条消息对应的位移。主机把两条通道的回调汇入同一会话，保留控制通道顺序；两条通道间没有到达顺序保证。主机接入时应限制输入频率、使用有界队列，并避免移动消息积压阻塞控制事件。

## 字节格式

每条二进制消息只放一个包。前两个字节固定为协议版本 `0x01` 和操作码。所有多字节整数使用小端序，带符号整数用二进制补码。包最长 18 字节。

| 操作码 | 负载，按发送顺序 | 总字节数 |
| --- | --- | --- |
| `0x01` Reset | `epoch: u32` | 6 |
| `0x02` Key | `down: u8`、ASCII 物理键名（直到消息末尾） | 随键名变化 |
| `0x03` Button | `button: u8`、`down: u8` | 4 |
| `0x04` Move | `epoch: u32`、`seq: u32`、`dx: i32`、`dy: i32` | 18 |
| `0x05` Wheel | `dx: i32`、`dy: i32` | 10 |
| `0x06` Position | `epoch: u32`、`seq: u32`、`x: u16`、`y: u16` | 14 |
| `0x07` PointerButton | `epoch: u32`、`seq: u32`、`x: u16`、`y: u16`、`button: u8`、`down: u8` | 16 |
| `0x08` Text | 1–16 字节合法 UTF-8（直到消息末尾） | 3–18 |
| `0x09` Gamepad | `epoch: u32`、`buttons: u16`、`LT, RT: u8`、`LX, LY, RX, RY: i16` | 18 |
| `0x0a` Detach | `epoch: u32` | 6 |

- `down` 为 `1` 表示按下，为 `0` 表示抬起。鼠标按钮编号为 0 左键、1 中键、2 右键、3 后退、4 前进。
- 按键以 [KeyboardEvent.code](https://www.w3.org/TR/uievents-code/) 表示，例如 `KeyW`、`F1`、`ShiftLeft`、`NumpadEnter`。核心只接受 [v1 键表](../core/src/protocol.rs)中的键名，区分大小写，不包含空格或终止符。物理键的字符取决于主机键盘布局。重复的按下和未持有键的抬起会被忽略。
- Text 只承载系统键盘或输入法已提交的文字。按 Unicode 标量边界拆包，拒绝 C0 和 C1 控制字符。回车和制表符走 Key 包。Windows 用 `KEYEVENTF_UNICODE` 注入 UTF-16 单元，游戏和快捷键仍走物理键位。
- Move 每轴范围为 `-32767..=32767`，正方向为向右、向下。单位是送给主机的相对运动计数，不是绝对屏幕坐标。客户端对手势换算、灵敏度和小数残差进行处理。
- Position 与 PointerButton 使用 `0..=65535` 的归一化坐标，映射到 Windows 当前主显示器的左上角至右下角。客户端按视频实际显示区域换算，排除等比缩放产生的留黑区域。PointerButton 将定位与按下或释放作为一次可靠操作提交，避免点击被并发移动改变位置。
- Wheel 每轴范围同上，正方向为向右、向上；120 单位是一格。浏览器需按 `deltaMode` 换算并反转垂直方向，触控端可直接合成滚轮单位。
- 未知版本或操作码、错误长度、未知键或按钮、非法状态值、超范围位移均拒收；放错通道的包也拒收。

示例（十六进制）：

```text
01 01 01 00 00 00                                      # Reset，epoch 1
01 02 01 4B 65 79 57                                   # KeyW 按下
01 04 01 00 00 00 00 00 00 00 0C 00 00 00 FC FF FF FF  # epoch 1，seq 0，向右 12、向上 4
01 02 00 4B 65 79 57                                   # KeyW 抬起
```

## 手柄扩展与体感

1.6.0 由 Go 主机在 `ready` 中附加布尔字段 `gamepad`。仅当该字段为 `true` 且控制端主动启用时才发送手柄包。旧主机缺少该字段，按关闭处理。演示与系统服务模式不开放此能力。Go 消费这两种扩展包，Rust 键鼠桥只接收原有操作码。

- 快照按 Xbox 360 布局。位 0–3 依次为上、下、左、右，4–9 为 Start、Back、左摇杆按下、右摇杆按下、LB、RB，10–11 必须为零，12–15 为 A、B、X、Y。扳机各为 0–255，摇杆各轴为 −32768 至 32767，右和上为正。仅接受控制通道、当前非零 epoch 和准确长度。
- 快照变化时至少间隔 15 毫秒发送，静止时每约 100 毫秒重发。首次接入和超时重连要求按键、摇杆为零，两个扳机各小于 12。主机状态消息示例为 `{"type":"gamepad","state":"connected","epoch":1}`。另有 `center` 等待回中、`unavailable` 设备不可用。
- 断开包、新一代 Reset、桌面暂停和会话结束都释放虚拟手柄。重复当前 Reset 只重发确认。主机在输入循环检查超时，距上次快照至少 450 毫秒时回中并断开，空闲时桌面轮询间隔为 150 毫秒。
- 手机将角速度转换为已有 Move 相对移动，或叠加到快照的右摇杆。两种方式都不发送原始角速度。详见[实体手柄和体感](controller-1.6.0.md)。

## 会话状态

1. 客户端先发正数 epoch 的 Reset，建议从 1 开始。主机收到前不会注入键盘、按钮或滚轮；提前抵达的移动丢弃。
2. Move、Position 和 PointerButton 使用同一 epoch 和序号流。在该 epoch 内 `seq` 从 0 单调递增。Move 可补收相对移动窗口内迟到且未处理的消息，但不能早于已执行的绝对操作。Position 丢弃早于或等于最新相对或绝对操作的消息。PointerButton 走有序控制通道，按钮状态改变时在指定坐标执行，并阻止更早的移动覆盖该坐标。序号用尽前发送更大 epoch 的 Reset，epoch 用尽则重连，均不回绕。
3. 失焦、退出指针锁定、切换输入布局等需要清理本地状态时，客户端清除本地输入状态，并在控制通道发送更高 epoch 的 Reset。主机按按下的逆序释放持有的键和按钮，并换代。相同或更小的 epoch（含 0）不做任何事。发送新 Reset 后，移动通道可能抢先到达；接入层可在主机处理成功后回送就绪确认，客户端等确认后再发移动。本版输入包不定义该反向确认。
4. 任一输入通道关闭、授权撤销、心跳超时或主机退出时，主机必须调用 `disconnect()`，关闭该输入会话并尝试释放所有持有的输入。注入报错也会关闭会话并尝试释放。释放出错时保留失败项供显式重试，仍然尝试释放其他项。`Drop` 仅作最后一次尽力清理；无法替代显式断线处理，也不能应对进程被强制终止。连接监测和心跳由接入层提供。

## 客户端接入

手机和平板为每个触点保存独立的区域和按下状态。一个触点在 WASD 区保持按下，另一个触点在视角区持续发送相对位移。手指离开、`pointercancel` 或失去捕获时，释放该触点持有的按键；如果多个触点或粘滞修饰键同时持有同一键，只在最后一个持有者离开时发抬起。虚拟快捷键依次发送修饰键按下、主键按下和抬起、修饰键抬起。网页可用 [Pointer Events](https://www.w3.org/TR/pointerevents/) 跟踪触点。

PC 网页使用 [Pointer Lock](https://www.w3.org/TR/pointerlock/) 获取 `movementX/Y`，持续转动时不受本地光标碰到屏幕边缘的限制。Windows 注入器发送相对移动，由游戏自己管理主机光标；接入层不要反复把主机光标拉回中央。Windows 相对移动仍可能受系统鼠标设置影响，`SendInput` 并不保证所有游戏都接受模拟输入。见 [MOUSEINPUT](https://learn.microsoft.com/en-us/windows/win32/api/winuser/ns-winuser-mouseinput) 和 [SendInput](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-sendinput)。

局域网原型在控制通道另用文本消息同步会话。主机成功处理 Reset 后回复 `{"type":"ready","epoch":1,"gamepad":false}`（epoch 与 Reset 一致）。重发当前 epoch 的 Reset 只补发确认。客户端每秒发送 `ping`，主机回复 `pong`。收到心跳或有效输入均可维持会话，持续静默时主机会释放输入。客户端可发送 `bye` 请求主动断开。这些文本消息与上表的输入二进制包分开处理。WebRTC 通道设置见 [W3C WebRTC](https://www.w3.org/TR/webrtc/#dom-rtcdatachannelinit)。

当 Windows 暂停远程输入时，主机发送 `{"type":"desktop","state":"protected"}`、`"elevated"` 或 `"blocked"`，分别表示安全桌面或锁屏、前台窗口权限高于主机、Windows 暂时拒绝注入。客户端清空本地按住的键和触点，暂停发送输入，继续心跳。恢复消息 `{"type":"desktop","state":"available","resume":1}` 带本次恢复序号，客户端依次发送 `desktop-ready:1` 和更高 epoch 的 Reset。主机丢弃暂停前在途的输入，只在释放旧状态并确认新 epoch 后恢复。画面捕获暂不可用或恢复时，主机可发送 `{"type":"video","state":"unavailable"}` 或 `"available"`。

会话能力由主机声明。开启 `audio` 时，控制端可协商 WebRTC Opus 接收轨道。视频流 ID 为 `remote-input`，音频为 `remote-audio`，SDP CNAME 同样分开；客户端使用独立 MediaStream 和视频/音频播放元素，避免音频缓冲拖慢游戏画面。开启 `privacy` 时，配对后可在控制通道发送 `privacy-on` 和 `privacy-off`，主机返回 `{"type":"privacy","state":"on"}`、`"off"` 或 `"unavailable"`。1.5.0 已移除远程启动游戏命令。隐私屏命令不携带可执行文件路径、参数或系统凭据。

主机本地授权 `speakerMute` 后，控制端可发送 `speaker-mute-on`、`speaker-mute-off`，独立于手机端的音频播放。主机回复 `{"type":"speaker-mute","state":"on","muted":true}`。`state` 可为 `on`、`off`、`unavailable`；`muted` 表示本会话的静音仍生效或有待恢复，发生恢复错误时仍为 `true`，允许控制端重试关闭。关闭功能和正常断线时仅恢复本会话更改的默认播放设备静音，保留连接前已有的静音。设备变化也可主动推送该状态。设备操作独立于输入队列；命令不改变二进制输入版本或音量。
