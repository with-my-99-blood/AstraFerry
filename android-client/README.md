# 星渡 AstraFerry 1.6.0 预览版 Android 客户端与发行签名说明

Android 8+ ARM64，versionCode 12。局域网在电脑点「添加手机」，手机扫码导入即可。使用临时地址且未填写组网名和密钥时，主按钮也走直连。只有启动内置 EasyTier 才请求 VPN。首页「连接引导与自检」可复制脱敏诊断码。配对控制页随 APK 更新，详见[快速开始](../QuickStart.md)。

当前 Debug 包名为 `com.remoteinput.android.preview`，可与正式包 `com.remoteinput.android` 共存。两者应用数据独立。升级前可导出按键布局代码，正式版重新配对。

## 实体手柄和陀螺仪

同版本主机与已配对客户端连接后，在「⋯ → 手柄与体感」分别启用。系统蓝牙或 USB 手柄使用 Android 输入事件。左右摇杆、两侧扳机与十字键的备用轴见 [ControllerSensors.kt](app/src/main/java/com/remoteinput/android/ControllerSensors.kt)。手机陀螺仪走系统传感器。失焦、后台或离开内置配对页面时停止采集。临时网址使用浏览器能力，普通 HTTP 环境可能不可用。

Windows 手柄输出需已有兼容的 ViGEmBus，驱动已结束维护。体感鼠标可独立使用。参见[真机验收](../docs/controller-1.6.0.md)。1.6.0 暂未发布。

## 签名原则

- **默认安全策略**：`app/build.gradle.kts` 的 `release` 构建类型默认 `signingConfig = null`，**绝不回退到 Android Debug 密钥**。未显式提供发行密钥时，只会产出未签名的 `app-release-unsigned.apk`。
- **私钥不进仓库**：发行 keystore 必须存放在仓库目录之外（默认 `%LOCALAPPDATA%\RemoteInput\signing\release.jks`，且由脚本自动设置仅当前用户与 `SYSTEM` 可访问的 NTFS ACL），`.gitignore` 同时拦截 `*.jks` / `*.keystore` / `*.p12` / `signing.properties`。

## 1. 首次生成独立发行密钥（只需执行一次）

在项目根目录运行：

```powershell
powershell -ExecutionPolicy Bypass -File .\android-client\Build-ReleaseApk.ps1 -InitKeystore
```

脚本会安全提示输入至少 8 位口令（不落盘、不进命令历史），生成 RSA 4096 位 PKCS12 发行密钥并打印证书 SHA-256 指纹。请妥善离线备份 `%LOCALAPPDATA%\RemoteInput\signing\release.jks`。

## 2. 构建并验证正式签名 Release APK

构建时**必须**通过 `-ExpectedCertSha256 <64位十六进制指纹>`（或环境变量 `REMOTE_INPUT_ANDROID_CERT_SHA256`）显式指定预期发行证书 SHA-256 指纹，未指定将直接拒绝构建：

```powershell
powershell -ExecutionPolicy Bypass -File .\android-client\Build-ReleaseApk.ps1 -ExpectedCertSha256 <你的证书SHA256>
```

脚本会在构建前先校验 keystore 证书与钉死指纹一致，随后运行全部 JVM 单元测试、编译 v2+v3 签名的 Release APK，并用 `apksigner` 核对 `APK Signature Scheme v2`、`Number of signers: 1`、拒绝 `CN=Android Debug` 以及签名证书 SHA-256 严格等于钉死指纹，最后输出到 `dist\remote-input-android.apk`。

也可通过环境变量自行调用 Gradle（适合 CI / 自动化）：

- `REMOTE_INPUT_ANDROID_KEYSTORE`：发行 keystore 绝对路径
- `REMOTE_INPUT_ANDROID_STORE_PASSWORD`：keystore 口令
- `REMOTE_INPUT_ANDROID_KEY_ALIAS`：密钥别名（默认 `remote-input-release`）
- `REMOTE_INPUT_ANDROID_KEY_PASSWORD`：私钥口令（PKCS12 可省略，默认同库口令）

## 3. 从调试签名迁移到正式签名的注意事项

- 如果手机上此前安装的是与正式版包名相同的旧调试签名版本（`CN=Android Debug`），**Android 不允许用不同签名覆盖安装**：需先卸载旧版，再安装新的正式签名 APK。
- 卸载旧版会清除应用本地存储（含已保存的 EasyTier 参数与主机配对凭据），重新安装后在电脑端启动器点 **「添加手机」** 重新扫码配对一次即可；此后所有同密钥签发的新版本均可直接覆盖升级并保留配对数据。
- 仅本地开发测试时仍可使用 `.\gradlew.bat assembleDebug` 构建调试版。
