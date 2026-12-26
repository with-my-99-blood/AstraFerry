# AstraFerry 星渡 1.4.0 阶段安全审计记录

- **审计时间**：2026-12-25
- **覆盖范围**：v1.3.0 之后新增/改动的全部高权限与外部边界——`capture-win`（纯 Rust 原生 DXGI/D3D11/MF 零拷贝采编器，纳入 `LocalSystem` 服务载荷）、`launcher/Launcher.Components.cs`（启动器组件下载校验器）、`scripts/Fetch-Components.ps1`、`lan-host`（`--system-desktop` 二进制解析、`h264_mf`、2K/120fps Level 5.1/5.2 协商）、`privacy-win` / `service-win` / `setup`、`build-lean-ffmpeg.yml`，以及敏感信息与依赖合规扫描。
- **范围声明**：本记录为源码级内部安全复核与自动化回归测试记录，不构成独立第三方渗透测试或正式安全认证。

---

## 本轮发现与修复汇总

| 编号 | 级别 | 位置 | 问题描述 | 修复措施 |
| --- | --- | --- | --- | --- |
| **F-01** | **高** | `capture-win/src/winapi_com.rs`、`capture-win/src/main.rs`、`privacy-win/Program.cs`、`service-win/Program.cs`、`launcher/Launcher.cs`、`setup/Setup.cs` | `remote-input-capture.exe` 以 `LoadLibraryW("dxgi.dll"/"d3d11.dll"/"mfplat.dll")` 加载系统 DLL，且四个 C# 高权限/便携程序未声明 `DefaultDllImportSearchPaths(System32)`（其中 `Magnification.dll`、`dwmapi.dll`、`cfgmgr32.dll` 非 KnownDLLs），在便携目录或提权运行时存在 DLL 劫持风险。 | `capture-win` 启动即调用 `SetDefaultDllDirectories(LOAD_LIBRARY_SEARCH_SYSTEM32)` 并改用 `LoadLibraryExW(..., LOAD_LIBRARY_SEARCH_SYSTEM32)`；四个 C# 程序统一添加 `[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]`。 |
| **F-02** | **高** | `lan-host/main.go`、`lan-host/internal/capture/capture.go`、`lan-host/internal/audio/audio.go` | 在 `--system-desktop`（`NT AUTHORITY\SYSTEM` 服务）模式下，若同目录 `ffmpeg.exe` 或 `remote-input-capture.exe` 缺失，`Prepare()` 仍可能回退至 `PATH` 查找裸 `ffmpeg`，存在提权路径逃逸风险；且未在主机入口显式拒绝与 `--system-desktop` 并存的 `--ffmpeg` / `--capture` 覆盖参数。 | 新增 `StrictPaths` 严格模式：`--system-desktop` 下显式拒绝外部 `--ffmpeg` / `--capture` 覆盖，仅允许通过 `os.Lstat` 核验为常规文件（非符号链接）的同目录 `Runtime` 伴随二进制，彻底禁用 `PATH` 与 `%LOCALAPPDATA%` 回退；补充 Go 单元测试拦截。 |
| **F-03** | **中** | `launcher/Launcher.Components.cs`、`scripts/Fetch-Components.ps1` | 组件下载器默认启用 `AllowAutoRedirect = true` / `WebClient` 自动重定向，若用户配置了不可信加速镜像或遭劫持，可能发生 `HTTPS → HTTP` 降级重定向或指向本机/内网地址的 SSRF（虽然最终产出仍有 SHA-256 校验，但下载链路本身存在风险）。 | 关闭自动重定向，改为手工逐跳跟随（上限 8 跳），对初始地址与每一跳 `Location` 强制校核仅允许 `https://`、无内嵌凭据、拒绝回环/私网/链路本地 IP（`127.0.0.0/8`、`10/8`、`172.16/12`、`192.168/16`、`100.64/10`、`169.254/16`、`::1`、`fe80::`、`fc00::/7`），并保持 `256 MB` 下载体积上限。 |
| **F-04** | **中** | `launcher/Launcher.Components.cs` | 可执行路径校验与组件目录写入未拦截 `ReparsePoint`（符号链接/联接点）与 `\0` 字符，存在本地目录重定向覆盖风险。 | `IsSafeExecutablePath` 新增 `\0` 与 `FileAttributes.ReparsePoint` 拒绝；写入组件目录及覆盖文件前调用 `AssertPlainLocalPath` 拒绝任何重解析点。 |
| **F-05** | **中** | `capture-win/src/gpu_pipeline.rs`、`capture-win/src/lib.rs` | ① `run_capture` 中 `encoder`（持 `IMFDXGIDeviceManager`）在 `source`（持 `ID3D11Device`）之前声明，导致退出时反向析构顺序不理想；② `Map()` 返回指针与 `row_pitch` 未在 `copy_nonoverlapping` 前做空指针/行距边界检查；③ `AnnexBFormatter` 未对单个 MFT 样本和拼装 AU 设定硬性体积上限。 | 重排声明顺序确保严格按 `encoder → scaler → source → MFShutdown` 析构；对 `p_data` 非空与 `row_pitch` 下限做显式边界检查；增加 `MAX_RAW_SAMPLE_BYTES = 16 MiB` 与 `MAX_ACCESS_UNIT_BYTES = 4 MiB`（匹配 `lan-host`）及超大样本拦截单测。 |
| **F-06** | **低** | `.github/workflows/build-lean-ffmpeg.yml` | 手动触发的 `ffmpeg_tag` / `nv_codec_headers_tag` 虽通过 `env:` 传参避免了 shell 注入，但未对 `git clone --branch` 参数做字符白名单与 `--` 选项终止防护。 | 增加 `^[A-Za-z0-9._-]+$` 正则校验并在 `git clone` URL 前加 `--`。 |

---

## 复核通过的既有安全边界

- **受保护系统服务（6 文件载荷）**：`remote-input-capture.exe` 已完整纳入 `setup/ServicePayload.ps1`、`service-win/Program.cs`、`launcher/Launcher.Host.cs` 与 `remote-input-setup.exe` 内嵌 `service.sha256` 校验，模拟篡改/缺失/回滚/清理全套测试（`diagnostics/Test-ServiceProtection.ps1`）全部通过。
- **敏感信息与合规检查**：全仓追踪与新增源码扫描未发现私钥、口令、个人本机路径或泄露凭据；`Fetch-Components.ps1` 默认绝不复制 `Packet.dll` 至发行目录（仅显式 `-IncludeLocalPacket` 用于本机测试）。
- **高规格 SDP 协商防滥用**：`lan-host/web/video-offer.js` 与 `lan-host/internal/capture/encoders.go` 的 H.264 Level 5.0–5.2 校验完全对齐，仅在接收端 `decodingInfo()` 确认支持且流畅时宣告高等级，且 `service-win` 参数白名单仅放行固定档位名与有界整数。

---

## 已知边界与待复核项（供下一轮复查重点关注）

1. **Windows 代码签名**：自编程序（`remote-input*.exe`）仍无公信 CA 代码签名，分发时仍须提供 `SHA256SUMS.txt` 供用户校验。
2. **本机已安装服务同步**：本轮升级将系统服务受保护载荷由 5 文件扩展为 6 文件（新增 `remote-input-capture.exe`）；实机开启系统服务前需卸载旧版并从新版目录重新安装一次服务，实机复测 `Win + L` 锁屏、UAC、隐私屏遮罩下鼠标可见性与 `Test-ServiceRuntimeLive.ps1` 崩溃清理。
3. **跨显卡实机兼容性**：`remote-input-capture.exe` 已在 RTX 4060（Windows 11）验证 `DXGI + D3D11 VideoProcessor + MF HW/SW`（含 `1440p120`）与 `SetDefaultDllDirectories(SYSTEM32)`；AMD / Intel 核显与双显卡 Optimus 笔记本建议在对应真机上复测一次（即便异常亦会自动回退 FFmpeg 路径）。
