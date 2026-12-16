# 第三方声明（THIRD_PARTY_NOTICES）

本文件列出 NyanDesk 运行时与构建期依赖。新增依赖必须同时更新本文件与 `tools/license-gate/approved-packages.json`（如为文件型许可证）。

生成日期：2026-12-08
项目许可：Apache-2.0（Copyright 2026 xiaoluo2333）

## 运行时依赖（M1）

| 组件 | 版本 | SPDX | 用途 | 是否可移除 |
|---|---|---|---|---|
| BouncyCastle.Cryptography | 2.7.0 | MIT | Ed25519 签名/验签（不自创密码学） | 否（可用平台 API 替代，需评审） |
| CommunityToolkit.Mvvm | 8.4.2 | MIT | Desktop/Service MVVM 基础设施 | 是 |
| Microsoft.Extensions.Hosting | 10.0.15 | MIT | 服务宿主 | 是 |
| Microsoft.Extensions.Hosting.WindowsServices | 10.0.15 | MIT | Windows 服务生命周期 | 是 |
| System.Security.Cryptography.ProtectedData | 10.0.15 | MIT | DPAPI 保护设备私钥与服务器密钥 | 否（M1 身份/凭据存储） |
| Microsoft.WindowsAppSDK | 2.7.0 | 平台 SDK 例外（Microsoft 许可） | WinUI 3 / Windows App SDK | 否（UI 平台） |
| Microsoft.Windows.SDK.BuildTools | 10.0.28000.3231 | 平台 SDK 例外（Microsoft 许可） | Windows SDK 构建工具（传递依赖） | 否 |
| Microsoft.Windows.CsWinRT | 传递依赖 | 平台 SDK 例外（Microsoft 许可） | WinRT 互操作 | 否 |
| Microsoft.Windows.SDK.NET.Ref | 传递依赖 | 平台 SDK 例外（Microsoft 许可） | Windows SDK .NET 引用 |
| Microsoft.Windows.AI.MachineLearning | 2.5.96 | 平台 SDK 例外（Microsoft 许可） | Windows App SDK 2.7 传递的 AI 组件；M1 未启用任何 AI 功能 |
| H.NotifyIcon.WinUI | 2.4.1 | MIT | 系统托盘图标 |
| Avalonia / Avalonia.Desktop / Avalonia.Themes.Fluent | 12.2.1 | MIT | Linux 桌面壳（ADR-0006，仅 `NyanDesk.Shell.Linux`） |
| Avalonia.Angle / Avalonia.Angle.Windows.Natives | 传递依赖 | BSD-3-Clause（nuspec 以文件形式携带许可证，人工核对为 ANGLE 的 BSD-3-Clause） | Avalonia 的 ANGLE 渲染后端（仅 Windows 目标，Linux 壳运行时不加载） |
| Npgsql | 10.0.4 | PostgreSQL | 服务器 PostgreSQL 17 存储后端（`NyanDesk.Server`，未配置时回退 JSON） |
| System.Drawing.Common | 传递依赖 | MIT | H.NotifyIcon 的图标转换依赖（仅 Windows） |
| Microsoft.Win32.SystemEvents | 传递依赖 | MIT | System.Drawing.Common 依赖 | 否 |

## 测试依赖（不随产品分发）

| 组件 | 版本 | SPDX | 用途 |
|---|---|---|---|
| Microsoft.NET.Test.Sdk | 18.12.0 | MIT | 测试宿主 |
| xunit | 2.9.3 | Apache-2.0 | 单元/集成测试 |
| xunit.runner.visualstudio | 2.8.2 | Apache-2.0 | 测试运行器 |
| xunit.abstractions | 2.0.3 | Apache-2.0（nuspec 未声明许可证，人工核对） | xunit 传递依赖 |

## 平台 SDK 例外说明

依据 Spec §3.2，以下平台组件按平台 SDK 例外处理，不属于 copyleft 污染，但在此列明：

- .NET 10 运行时与 BCL（MIT）
- Windows App SDK / WinUI 3（Microsoft 许可）
- Windows SDK / Win32 / WinRT API（Microsoft）
- MSVC 运行库（发布时按需，Microsoft 可再分发）

当前 M1 不引入：Android SDK、.NET MAUI、PostgreSQL、OpenSSL/BoringSSL、msquic、ngtcp2/nghttp3、FFmpeg、任何内核驱动或专有采集 SDK。

## 编解码器专利提示

M1 不包含任何编解码器。M2 起启用 H.264/AV1/VP9 时，必须在安装包与文档中补充专利提示（Spec §3.4）。本文不构成法律意见。

## 图标与品牌资产

`src/NyanDesk.Desktop/Assets/NyanDesk.ico` 由仓库内 `tools/assets/generate-icon.ps1` 生成（原创几何图形：猫耳 + 显示器轮廓），不包含第三方素材。品牌名称与 Logo 版权归 xiaoluo2333 所有，按 CC BY 4.0 + 商标保留授权。

## 参考链接（仅研究，未复制代码/素材）

- Fluent System Icons（MIT）：仅作为图标风格参考，M1 未引入其字体/包。
- Windows App SDK 官方文档（Microsoft）：API 使用方式参考。
