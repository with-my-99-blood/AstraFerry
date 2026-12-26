# 远程互联 1.2.2 安全初审

本次检查覆盖源码、已安装服务的目录配置和本机访问控制列表。没有启动系统服务，没有模拟攻击，没有修改权限或打包。以下结论不构成全面安全认证。

## 高优先级 · 系统服务依赖可写的工作目录

本机的服务配置指向工作区 dist。检查时，主机及输入桥文件都授予 CodexSandboxUsers 修改权限。安装脚本只复制服务程序并保护其安装目录，主机及输入桥仍从原目录加载。该组的修改权限足以破坏程序文件的可信性。没有发现文件已被篡改的证据，也未验证权限提升。工作区访问规则可能随开发环境变化。

建议先暂停使用系统服务模式。安装时把所有高权限执行所需的程序和依赖放入独立的受保护目录，核验发行来源。程序和可写数据分离。验收时确认普通用户及开发沙箱均不能改写或替换组件，更新失败时保留上一套可信版本。

参见 setup/Install-SystemService.ps1 第 95–122 行、service-win/Program.cs 第 71–132 行和[微软 LocalSystem 说明](https://learn.microsoft.com/en-us/windows/win32/services/localsystem-account)。

## 中优先级 · 异常退出清理可能失效

service-win/Program.cs 第 1083–1089 行中，作业对象创建或绑定失败后仍继续运行。此时服务异常结束可能留下子进程。此次未触发真实故障。建议在无法保证清理时取消启动，确保服务终止后无残留进程或监听端口。

## 发布前 · 安卓签名

android-client/app/build.gradle.kts 第 31 行的 release 使用调试签名。正式分发前应采用独立发行密钥，先验证已安装版本的升级和配对迁移。参见[安卓应用签名说明](https://developer.android.com/studio/publish/app-signing)。

## 已检查的保护措施

服务管道的访问列表限定为 SYSTEM 与管理员。一次性邀请、授权撤销和暂停期间的失联断开测试通过。没有验证实际跨网连接、安装升级回滚和系统服务崩溃恢复。

## 源码加固复核（未部署）

安装器使用构建时嵌入的五项 SHA-256 摘要核对暂存副本。服务仅接受受保护的 Runtime 目录，拒绝旧路径配置、链接路径、缺失或多余组件。安装失败可能保留暂存文件，卸载时仅清理已知目录结构。启动器默认不勾选系统服务，进程清理机制初始化或绑定失败时拒绝继续。Android release 已移除调试签名。

运行 diagnostics/Test-ServiceProtection.ps1 可用无执行内容的模拟组件复测安装复制及服务校验。31 项通过，含末项被占用时的回滚及卸载前目录校验。网页 22 项、Android 11 项、Rust 核心 16 项、Go 主包 90 项及 go vet 通过。Go 主包统计包含单独复测的只读会话状态测试，未执行手动锁屏测试。启动器和安装器通过独立编译检查，安装脚本通过语法解析。

摘要只能核验与构建输入的一致性。仍需确认安装包来源、正式签名和部署后的实际目录权限。新版安装、卸载、异常清理、升级和锁屏尚未实机验证。

## 2026-12-24 旧服务卸载验收

Windows PowerShell 5.1 在交互模式下选择仅运行一次，31 项模拟测试全部通过。未修改执行策略。

卸载前 RemoteInputHostService 已停止，安装目录仅含预期的 5 个旧文件。经用户确认，管理员运行卸载脚本，退出码为 0。独立复查时服务查询返回 1060，服务注册表项及安装目录均不存在，服务进程数为 0。项目源码及 dist 目录仍在。未重新安装服务。前文有关本机旧服务路径的记录反映卸载前状态。


## 2026-12-24 加固版构建、部署与签名复核

- **Windows 加固产物重编与实机部署**：执行 `build.ps1 -Clean` 重新生成 `dist\` 全套产物，`remote-input-setup.exe` 内嵌 `service.sha256` 经核对与 `dist\` 5 项组件（`remote-input-service.exe`、`remote-input-host.exe`、`remote-input-bridge.exe`、`remote-input-privacy.exe`、`ffmpeg.exe`）SHA-256 全部一致。通过启动器重新安装 `RemoteInputHostService`（`Install-SystemService.ps1 exit 0`）后现场复查：服务配置指向 `C:\Program Files\RemoteInput\Service\Runtime\remote-input-service.exe`（`LocalSystem`、`DEMAND_START`、`Running`），无旧 `host-dir.txt` 或残留暂存目录；`Service` 与 `Runtime` 均已关闭权限继承（`Protected=True`），仅保留 `SYSTEM`、`Administrators` 完全控制与 `Users` 只读执行，确认不存在 `CodexSandboxUsers` 或普通用户写权限。
- **Android 独立发行签名**：已新增外部 keystore 环境变量签名与 `android-client/Build-ReleaseApk.ps1`（密钥位于仓库外 `%LOCALAPPDATA%\RemoteInput\signing\release.jks`，ACL 仅当前用户与 `SYSTEM`；签名构建强制要求通过 `-ExpectedCertSha256` 或 `REMOTE_INPUT_ANDROID_CERT_SHA256` 指定预期证书 SHA-256 指纹，构建前后分别与 keystore 及 `apksigner` 输出逐字比对，同时拒绝 `CN=Android Debug`）。当前 `dist/remote-input-android.apk`（`1.2.2`，`versionCode=6`）经 `apksigner` 校验通过 v2/v3 签名（单一发行者 `CN=RemoteInput Publisher`）。
- **异常崩溃清理实测（`diagnostics/Test-ServiceRuntimeLive.ps1`）**：已在本机以管理员身份实测通过——通过受保护命名管道从 `C:\Program Files\RemoteInput\Service\Runtime\remote-input-host.exe` 拉起 `NT AUTHORITY\SYSTEM`（Session 1）演练主机并监听 `127.0.0.1:18977` 后，强杀 `remote-input-service.exe`，实测 `JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE` 立即终止子主机（0 个残留 `remote-input-host.exe` / `remote-input-bridge.exe` 进程，TCP 18977 端口释放），随后服务恢复为 `Running`。
- **真机实测（1.2.2 正式签名 APK + 受保护 `Runtime` 系统服务）**：已在实机通过以下 3 项交互验收：① `Win + L` 锁屏后手机端直接输入 Windows Hello PIN 解锁回到桌面；② 桌面触发 UAC 弹窗后手机端正常可见并可点击确认；③ 手机开启飞行模式触发断连且无卡键/鼠标残留，恢复网络十余秒后成功重连。
- **仍未覆盖的范围（不可视为全面安全审计）**：
  - Windows 自编可执行程序（`remote-input*.exe`）尚未进行公信 Authenticode 发行签名；
  - 仍未覆盖服务异常升级回滚、多版本并行迁移等边缘场景，且本复核仅针对初审指出的具体项，不构成独立第三方安全审计或渗透测试。
