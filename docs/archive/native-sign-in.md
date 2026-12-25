# 原应用内解锁 Windows 的可行性验证

**建议保留现有串流和组网，暂缓为远程解锁重构主机。** 已确认应用能识别锁定和本地解锁，控制通道可在保持心跳时跨过暂停期。本次核对的 Windows 普通应用接口均未提供在手机上输入这台电脑现有 Hello PIN、解锁原会话的受支持流程。管理员授权弹窗的远程确认也没有实现。

## 验收目标

手机在已配对的远程互联内完成 Windows 身份验证，回到原来的电脑桌面。全过程不跳转其他远控客户端，不依赖旁人操作，不改变 Windows 登录策略和 UAC 保护。电脑自行解锁后恢复串流只满足其中的连接要求。

## 这台电脑的实测结果

| 检查 | 观测结果 | 能确认的范围 |
| --- | --- | --- |
| 系统与设备加入状态 | Windows 11 专业版 26H2，内部版本 26300。未加入 Microsoft Entra 或本地域 | 不满足微软 Web 登录的设备加入前提 |
| 本机身份验证 | `UserConsentVerifier.CheckAvailabilityAsync` 返回 `Available` | 可检查当前用户的应用内验证能力。没有请求验证、收集 PIN 或解锁系统 |
| 旧版伴侣设备 | WinRT 元数据中仍能找到注册类型 | 仅表示类型存在，无法证明注册、远程解锁或当前版本支持 |
| 手动锁屏 | 相对测试开始 47.295 秒进入受保护状态，47.452 秒观测到锁定，56.686 秒回到普通桌面 | 本机用户完成解锁，约 9.4 秒后恢复到可重新同步的状态。状态查询存在采样延迟 |
| WebRTC 回环 | 两端仅使用本机回环地址，模拟受保护状态 10 秒，每秒心跳一次 | 同一连接收到锁定和恢复事件，丢弃暂停期的测试数据，返回后接受新的同步标记与重置帧 |
| 超时与撤销 | 分别模拟超过 7 秒无心跳、配对凭据已撤销 | 会话如期关闭，锁屏等待不会延长失效授权 |

真实锁屏和 WebRTC 回环分开进行。前者仅查询桌面状态及[当前会话的锁定标记](https://learn.microsoft.com/en-us/windows/win32/api/wtsapi32/ns-wtsapi32-wtsinfoex_level1_w)，后者没有接入桌面采集、音频或键鼠桥。没有在安卓真机验证跨网解锁，也没有把此前独立完成的 2560×1600 虚拟屏切换测试计入锁屏结果。

## 哪些路线能满足要求

- **原有用户进程**。Windows 登录和默认的 UAC 确认会使用独立的安全桌面。普通进程在日常桌面的权限不延伸到这里。移除应用自己的暂停逻辑也无法赋予系统权限。参见[微软对 Windows 桌面的说明](https://learn.microsoft.com/en-us/windows/win32/winstation/desktops)。
- **Windows Hello 应用内验证**。[UserConsentVerifier](https://learn.microsoft.com/en-us/uwp/api/windows.security.credentials.ui.userconsentverifier)支持应用向本机用户请求验证。[Windows Hello](https://learn.microsoft.com/en-us/windows/security/identity-protection/windows-hello)将凭据绑定到设备。应用获得验证结果不能据此让已锁定的 Windows 会话解锁。
- **微软的其他登录方式**。[Web 登录](https://learn.microsoft.com/en-us/windows/security/identity-protection/web-sign-in/)有组织设备加入条件。[伴侣设备框架](https://learn.microsoft.com/en-us/windows/uwp/security/companion-device-unlock)自 Windows 10 版本 2004 起已弃用。现有安卓 RDP 入口属于独立的 Windows 账户登录流程，也不满足原会话 PIN 的验收目标。
- **自研系统组件**。Windows 将[系统服务与交互会话隔离](https://learn.microsoft.com/en-us/windows/win32/services/interactive-services)。观察到其他产品有系统服务，无法推断其登录实现。微软的[凭据提供程序](https://learn.microsoft.com/en-us/windows/win32/secauthn/credential-providers-in-windows)是系统登录扩展，仍需 Windows 验证身份，自定义提供程序不会直接取得系统 PIN 登录能力。微软也提醒包装系统提供程序可能影响正常登录。

## 复验方法

在项目根目录的 PowerShell 7 环境使用以下命令。第一项使用本机 Windows SDK 与 .NET Framework 编译独立检查程序，输出位于 `target/diagnostics`，不会写入发布目录。

```powershell
.\diagnostics\archive\Test-WindowsSignIn.ps1
Set-Location lan-host
go test -count=1 -v -run 'Test(LockPause|LockHint|DesktopResume|SessionLockHint|VirtualOutput)' .
```

需要再次观察真实状态时，在电脑旁、已解锁且可以自行重新登录的情况下，从 `lan-host` 目录运行下列可选测试。看到 `READY` 后手动按 Win + L，稍等几秒后在 Windows 本机解锁。测试最长观察 180 秒，未观察到完整变化会报告失败。测试不会发出锁屏命令。

```powershell
$env:REMOTE_TEST_MANUAL_LOCK = '1'
try {
    go test -count=1 -timeout 200s -v -run '^TestObserveManualLockCycle$' .
} finally {
    Remove-Item Env:\REMOTE_TEST_MANUAL_LOCK -ErrorAction SilentlyContinue
}
```

## 继续开发的条件

在投入主机重构前，需要先验证一种 Windows 支持的登录方式能在目标设备上、远距离、无本机协助的情况下解锁原会话，并且保留本机登录和故障恢复。还需分别验收管理员授权、连接中断与实体屏恢复。本轮没有安装服务、改动策略或生成发布包。
