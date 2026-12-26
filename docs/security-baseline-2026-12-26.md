# 星渡安全基线复核 · 2026-12-26

检查对象为 d859949 加本地未提交改动。VERSION 为 1.3.0，包含面向 1.4.0 的采集模块。以下优先级表示整改顺序，不代表已证实可利用。建议完成前两项验收再发布新版。

## 发布前

1. **明确 Android 明文连接范围。** android-client/app/src/main/res/xml/network_security_config.xml 第 4 行在全局允许明文，注释仅提局域网和虚拟组网。model/ConfigUriParser.kt 第 81–97 行在缺省协议时补 HTTP，未在该处限制目标网段。MobileLink.kt 第 77–78 行另有 HTTPS 路径。未证实实际会话或配对密钥明文传输。建议默认 HTTPS，保留显式选择的可信网络兼容模式。验收时分别覆盖手输、扫码、历史配置和跳转，确认非可信目标拒绝 HTTP，已绑定设备连接失败时不降级。参考 [Android 网络安全配置](https://developer.android.com/privacy-and-security/security-config)。
2. **固定 Android 构建工具摘要。** android-client/gradle/wrapper/gradle-wrapper.properties 第 3 行使用腾讯镜像的 Gradle 8.7 bin 包，未配置 distributionSha256Sum。按 [Gradle 官方校验值](https://gradle.org/release-checksums/) 固定对应 bin 摘要，在空缓存 CI 中验证正常下载成功和错误摘要被拒绝。见 [Wrapper 文档](https://docs.gradle.org/current/userguide/gradle_wrapper.html)。

## 发布流程加固

- .github/workflows/ci.yml 和 build-lean-ffmpeg.yml 的 contents 权限只读，仍使用可移动标签，例如 dtolnay/rust-toolchain@stable 和 msys2/setup-msys2@v2。建议固定审核过的完整提交 SHA，通过依赖更新 PR 升级。见 [GitHub Actions 指南](https://docs.github.com/en/actions/reference/security/secure-use)。
- dist 下 8 个 remote-input*.exe 的 Get-AuthenticodeSignature 结果均为 NotSigned。建议对最终交付程序签名后生成清单，独立发布签名或可信摘要。release/v1.3.0/upload 中 APK 和 ZIP 的 SHA-256 均与同目录 SHA256SUMS.txt 相符，仅证明本地一致性。未将 dist 与旧版 ZIP 视作同一批构建。
- capture-win 的 Cargo.toml 和三个 Rust 源文件尚未跟踪。发布前确保构建输入进入版本控制，用干净检出重建并重跑服务载荷测试。

## 回归记录

- 根目录 cargo test --locked --offline --workspace 通过 33 项。
- lan-host 内 go mod verify 通过，go test ./... 的 6 个有测试的包通过。cmd/rendezvous 和 web 无 Go 测试文件。
- node --test lan-host/web/video-offer.test.cjs lan-host/web/input-guard.test.cjs 通过 23 项。
- diagnostics/Test-ServiceProtection.ps1 运行至最后一项回滚检查，尾部均显示 PASS。未安装或切换实际系统服务。
- Android 源清单禁用备份，VPN 服务未导出且声明 BIND_VPN_SERVICE。组件下载脚本和启动器均存在 SHA-256 校验代码，未实测下载流程。

本轮仅覆盖配置、发布物一致性和既有自动化回归。未进行渗透测试、依赖公告全量比对、Android 真机抓包或锁屏、UAC、服务崩溃清理实测。上一轮安全记录中的实机待办仍保留。

## 本轮整改复测

- Android 目标校验覆盖手输、导入、历史地址和 WebView 加载。仅 RFC 1918 与 100.64.0.0/10 标准 IPv4 字面地址保留 HTTP 兼容，域名及公网目标要求 HTTPS。WebView 对可拦截的跨源 HTTP 请求返回 403。系统级明文开关仍开启，尚未真机验证子资源重定向。
- 已设置 Gradle 8.7 bin 官方摘要，两个工作流的 8 处 Action 引用已固定完整提交。两份 YAML 解析通过，未执行云端 CI 或空缓存下载。
- Android 离线 testDebugUnitTest 12 项通过，assembleDebug 成功。调试包不用于正式分发。Windows 签名及 capture-win 版本控制状态未改动。
