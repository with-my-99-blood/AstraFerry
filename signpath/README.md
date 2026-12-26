# Windows 签名构建与申请准备

[Code signing policy](../CODE_SIGNING.md) · [隐私政策](../PRIVACY.md) · [基金会申请条件](https://signpath.org/terms) · [GitHub 构建来源验证](https://docs.signpath.io/trusted-build-systems/github)

## 申请前

- 申请主体是 [AstraFerry](https://github.com/with-my-99-blood/AstraFerry) 的维护者。范围为由本仓库构建的 8 个 Windows x64 程序。公开发行记录见 [Releases](https://github.com/with-my-99-blood/AstraFerry/releases)。如实说明远程输入、屏幕与音频传输、隐私屏、可选服务、驱动、组网及专用远程桌面，不承诺消除安全警告。
- 项目源码使用 [MPL-2.0](../LICENSE)。维护者须确认没有商业双授权、未公开的自有组件或缺失的第三方许可。向基金会明确披露 [上游组件](../THIRD_PARTY_NOTICES.md)，包括安装器内嵌的原版虚拟显示驱动包。历史发行包含预编译的 Wintun。新的候选包不含 EasyTier、Wintun、Packet.dll，也不以项目证书重签任何第三方程序。FFmpeg 仅参与服务清单和分发。若基金会要求调整上游组件范围，先重新审核构建方案。
- 所有项目成员均须在 GitHub 和 SignPath 开启 MFA。明确签名审批人，审核外部贡献。签名前核对仓库管理权限、版本、[CI 记录](https://github.com/with-my-99-blood/AstraFerry/actions/workflows/ci.yml)、签名策略和提交。不要提交密钥或验证码。
- 申请时用实际的下载、用户反馈、独立报道或下游引用证明信誉。发布和 CI 只能证明项目存在并在维护。是否认可项目的信誉、用途和依赖由基金会决定。不要把申请、接入和批准混为一谈。

## 本地演练

Windows x64、PowerShell 7.2+、Windows SDK、.NET Framework 4.x、Rust MSVC、Go 1.24+。在仓库根目录选择一个不存在的工作目录，脚本拒绝覆盖已有输出。

```powershell
$run = "target/check-$([guid]::NewGuid().ToString('N'))"
./scripts/Build-SigningCandidate.ps1 -WorkDirectory $run
./diagnostics/Test-SigningCandidate.ps1 -WorkDirectory $run
powershell.exe -NoProfile -File diagnostics/Test-LauncherCompatibility.ps1 -Directory "$run/payload"
```

首次运行获取 Go 模块和 FFmpeg。已缓存 Go 依赖时可传入 `-FFmpegPath .\dist\ffmpeg.exe`，仍须匹配固定 SHA-256。演练包名包含 `UNSIGNED-REHEARSAL`，只用于测试，不作为签名版分发。CI 在不持有签名令牌的情况下执行相同演练。

## 获批后由维护者在平台配置

1. 按基金会安排建立组织与项目，开启 MFA，配置提交人和人工审批人。安装官方 GitHub 集成并仅授权本仓库。使用 GitHub.com 受信构建，限定仓库、main 分支、工作流文件和 GitHub 托管运行器。禁止手工上传替代可验证构建。两批请求都必须由维护者在 SignPath 中逐一批准。
2. 在 SignPath 中按 [XML 参考](https://docs.signpath.io/artifact-configuration/reference) 分别导入并验证 [runtime.xml](runtime.xml) 和 [setup.xml](setup.xml)，配置名分别为 `runtime` 和 `setup`。确认名称、原始文件名和版本参数生效。先做测试签名，在平台复核来源、产物结构和策略。不要把测试签名当正式版。
3. 在 GitHub 创建受保护的 `signpath-release` 环境，仅允许受控的 main 部署。设置只具备提交权限的环境机密 `SIGNPATH_API_TOKEN`，及环境变量 `SIGNPATH_ORGANIZATION_ID`、`SIGNPATH_PROJECT_SLUG`、`SIGNPATH_POLICY_SLUG`、`SIGNPATH_CERT_SHA256`。最后一项是经独立渠道确认的签名叶证书 SHA-256（64 位十六进制）。证书轮换后重新核对，不关闭校验。
4. 上述条件满足后，才把仓库变量 `SIGNPATH_ENABLED` 设为 `true`。在 [Windows signing candidate](../.github/workflows/windows-signing.yml) 手动选择 main。先核对本次提交的 CI 结果，再对同一提交分别批准 runtime 和 setup。工作流没有发行写权限，不会生成标签或自动发布。
5. 第一批只签 7 个自研程序。校验证书、时间戳和 PE 属性后，使用最终的 5 个服务组件及固定 FFmpeg 生成 6 条哈希。第二批只签新编译的安装器。重新验证签名和内嵌服务清单，检查 ZIP。发布前在测试机复测安装、卸载、撤销配对和锁屏退出。发行页包含 Code signing policy 链接、签名状态及校验清单。证书异常时暂停分发、保留证据并联系基金会。
