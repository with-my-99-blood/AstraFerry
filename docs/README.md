# 文档索引

本目录包含星渡（AstraFerry）的使用说明、组网部署、安全复核与输入协议规范。

## 1.6.0 本地预览

- [实体手柄、陀螺仪和真机验收](controller-1.6.0.md) · [English guide](../README.en.md#gamepad-and-gyro-preview) · [输入协议](input-protocol-v1.md)
- [本地输入检测](../diagnostics/input-check.html) · [可选驱动说明](../THIRD_PARTY_NOTICES.md) · [隐私说明](../PRIVACY.md)

## 1.5.0 易用性与适配

- [快速开始](../QuickStart.md) · [English guide](../README.en.md) · [双语发行说明和连接排障](release-1.5.0.md)
- [控制端技术说明](controller-1.5.0.md) · [真机验收清单](acceptance-1.5.0.md) · [实测记录模板](launch-benchmark.csv)
- [产品路线图](product-roadmap.md) · [1.5.0 演示与平台素材](launch-1.5.md) · [手柄与浏览器本地检测页](../diagnostics/input-check.html)

## 部署、协议与安全

- [Code signing policy](../CODE_SIGNING.md) · [隐私政策与卸载](../PRIVACY.md) · [签名构建与申请准备](../signpath/README.md)
- [隐私屏与 Windows 登录说明](mobile-1.2.md)
- [异地组网使用说明（EasyTier / Tailscale / ZeroTier）](mesh-vpn.md) — 无需公网服务器，通过虚拟局域网与安卓一体化客户端实现跨网屏幕共享与远程控制。
- [跨网络配对（自建配对服务与 TURN）](cross-network.md) — 自建 HTTPS 配对服务、TURN 中继部署与本机演练步骤。
- [输入协议 v1](input-protocol-v1.md) — WebRTC 双通道输入协议与二进制包格式。
- [1.4.0 阶段安全审计记录](security-review-1.4.0.md)

## 历史归档

- [1.4.1 预览说明](archive/preview-1.4.1.md) · [预览验收](preview-1.4.1.md) · [1.4.x 宣发计划](launch-1.4.md)

- [1.4.0 前安全基线](security-baseline-2026-12-26.md)

- [触控优化测试记录（2026-12-26）](archive/touch-2026-12-26.md)
- [1.3.0 发行说明](archive/release-1.3.0.md)
- [1.2.2 安全复核记录](archive/security-review-1.2.2.md)
- [1.1 历史使用与验收记录](archive/mobile-1.1.md)
- [早期应用内解锁 Windows 可行性验证](archive/native-sign-in.md) — 已被受保护系统服务（`service-win`）实现替代。
