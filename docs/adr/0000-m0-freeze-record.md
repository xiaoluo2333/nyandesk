# ADR-0000: M0 规格与合规冻结记录

- 状态：Accepted for implementation（人工签字待补）
- 日期：2026-12-08
- 决策者：项目负责人（用户）与实现 Agent
- 相关：Spec v2.2 §0.3、§22.1、§24

## 背景

M0 的退出条件是：Spec 评审通过、依赖 allowlist 与 SBOM/THIRD_PARTY_NOTICES 模板就位、威胁模型评审记录、UI 方案选定、签名/域名/服务器环境确认。用户已明确要求按 Spec v2.2 直接开始 M0/M1，并持续开发。

## 决策

1. 以实现基准冻结 **Spec v2.2**（`spec_agent/NyanDesk-SPEC.md`），视为 M0 所称“Spec v1.0 评审通过”的后续版本。M0 文档在 `docs/` 下维护，`spec_agent/` 保持只读参考。
2. 代码许可 **Apache-2.0**（仓库根 `LICENSE`）。文档与品牌资产按 Spec §3.1：文档 CC BY 4.0，示例配置 CC0-1.0。
3. 依赖仅允许 Spec §3.2 allowlist；由 `tools/license-gate` 在本地构建与 CI 中强制执行。
4. Android UI 基准为 `spec_agent/NyanDesk-Android-Prototype.html`（M4 实现），Windows UI 基准为 Spec §7 与 §20；见 ADR-0002。
5. M1 只实现骨架与设备码链路，不实现采集、编码、网络与会话；相关能力以接口/页面占位表达，不伪造结果。

## 开放问题与 M0 处理方式

| # | Spec §24.2 开放问题 | M1 处理 | 后续 |
|---|---|---|---|
| 1 | Android UI 方案 | 用户指定 Prototype 为基准，视为已冻结 | M4 |
| 2 | 服务器系统/公网 IP/域名 | 未确认；M1 不实现服务器，服务器密钥登录只保存本地凭据 | M3 前确认 |
| 3 | Windows 10 支持 | 尽力支持（最低 10.0.17763），主要验收 Windows 11 | M2 验证 |
| 4 | 无遥测、崩溃报告手动导出 | 采纳：M1 无遥测、无自动上传 | 持续 |
| 5 | P0 是否 4K/120 | 按 Spec 冻结：P0 上限 1440p120 | M6 |
| 6 | 语音通话 | 按 Spec：P1 | M8 |
| 7 | Linux 安装器联网 | M1 不涉及 | 服务器里程碑 |

## 签名与分发假设（M1）

- 未获得公共 CA/自签名证书材料。M1 的 WiX MSI 未签名；发布构建保留签名接口并输出 SHA-256。
- uiAccess/SecureHelper 不在 M1 范围；`NyanDesk.Agent`、`NyanDesk.SecureHelper` 仅以占位项目/文档存在，不创建服务或提权路径。

## 风险

- 人工签字未完成即进入实现，属于用户明确授权下的并行推进；若后续评审推翻结论，按 ADR 追加变更并回滚对应切片。
- Windows App SDK 2.7 + .NET 10 + unpackaged 自包含组合已在 Windows 11 26H2 上验证构建、启动与设备码显示，风险关闭。
- 自包含 publish 缺少 WinUI PRI 的问题已通过 `CopyPriToPublishDirectory` target 修复，并纳入验收记录。

## 验收证据

- `docs/adr/0001-license-and-dependency-allowlist.md`
- `docs/THREAT-MODEL.md`
- `docs/THIRD_PARTY_NOTICES.md`
- `docs/sbom/README.md`
- `tools/license-gate/license-gate.ps1`
- `docs/adr/0002-ui-baseline.md`
