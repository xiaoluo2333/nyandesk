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
| Npgsql | 10.0.4 | PostgreSQL | 服务器 PostgreSQL 17 存储后端（`NyanDesk.Server`，未配置时回退 JSON） |
| System.Drawing.Common | 传递依赖 | MIT | H.NotifyIcon 的图标转换依赖（仅 Windows） |
| Microsoft.Win32.SystemEvents | 传递依赖 | MIT | System.Drawing.Common 依赖 | 否 |
| @noble/curves | 2.5.2 | MIT | 浏览器内核包（纯 Web）Ed25519/X25519 运算；不进入 Linux 宿主产物 | 否（E2EE 设备身份与 ND-HS/2 握手） |
| @noble/hashes | 2.5.1 | MIT | 浏览器内核包（纯 Web）SHA-256 / HMAC / HKDF；不进入 Linux 宿主产物 | 否（ND-HS/2 密钥派生与 Finished MAC） |

## Linux 桌面宿主系统依赖（不随产物分发）

`NyanDesk.Shell.Linux` 通过 P/Invoke 使用目标桌面已安装的系统动态库，不在 NuGet/npm 依赖树内，也不随 `dist_linux` 产物分发：

| 系统库 | 许可证 | 用途 |
|---|---|---|
| GTK 3（`libgtk-3.so.0`、`libgobject-2.0.so.0`） | LGPL-2.1-or-later | 原生窗口与事件循环（系统包 `libgtk-3-0`） |
| WebKit2GTK 4.1（`libwebkit2gtk-4.1.so.0`，兼容 4.0） | LGPL-2.1-or-later / BSD-2-Clause / BSD-3-Clause | 内嵌 WebView（系统包 `libwebkit2gtk-4.1-0`） |

两者均为动态链接的系统组件，不修改、不静态链接、不随仓库或产物再分发；不包含 GPL/AGPL 组件。

## 构建期前端工具链（不随产品分发）

`web/` 构建由 Node.js 22 执行，npm 许可证门禁 `web/scripts/check-licenses.mjs` 在本地与 CI 强制扫描，仅允许 ADR-0001 allowlist 中的许可证（当前扫描 MIT × 82、Apache-2.0 × 2、ISC × 1、BSD-3-Clause × 1）。构建产物 `web/dist` 为项目自有 Apache-2.0 代码与样式，不包含第三方运行时脚本或 CDN 资源；浏览器内核包 `web-kernel/kernel.js` 内含 MIT 许可的 `@noble/curves` / `@noble/hashes`，仅由 `dist_server` 产物提供，不进入 `dist_linux` 宿主。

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
- OsmiumRemote/Osmium、OsmiumRemote/OsmiumServer、OsmiumRemote/OsmiumWeb（Apache-2.0）：排版与产品思路参考；经核查三仓库根目录均为 Apache License 2.0。本轮仅借鉴设置页信息层级与证书信任思路，未复制任何代码、素材或引入依赖；本项目继续保持 Apache-2.0、零内核驱动、无 GPL/AGPL。
- 本轮自签证书体系使用 .NET BCL（`System.Security.Cryptography.X509Certificates`、`System.Formats.Asn1`）与 Windows crypt32 P/Invoke，未新增第三方包。
