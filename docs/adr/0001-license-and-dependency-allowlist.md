# ADR-0001: 许可证与依赖 allowlist

- 状态：Accepted
- 日期：2026-12-08
- 相关：Spec §3、§21.3、§27.2

## 决策

### 项目许可

| 资产 | SPDX | 说明 |
|---|---|---|
| 源代码 | `Apache-2.0` | 仓库根 `LICENSE` |
| 文档/规格 | `CC-BY-4.0` | 不含代码片段之外的转载义务 |
| 示例配置 | `CC0-1.0` | 可自由复制 |

### 运行时依赖 allowlist

允许：`MIT`、`BSD-2-Clause`、`BSD-3-Clause`、`Apache-2.0`、`ISC`、`CC0-1.0`、`Unlicense`、`MS-PL`、`Zlib`、`Public Domain`、`PostgreSQL`。

禁止：`GPL-*`、`AGPL-*`、`LGPL-*`（除非单独评审的外部可选动态组件）、`SSPL`、`RSALv2`、`BUSL-1.1`、`Commons-Clause`、任何 `Proprietary`/`Commercial`/`Source-Available`/`Unknown`。

平台 SDK 例外（必须在 `THIRD_PARTY_NOTICES.md` 列明，不视为 copyleft 污染）：.NET 10、Windows App SDK/WinUI 3、Windows SDK、MSVC 运行库、Android SDK/AndroidX、.NET MAUI、PostgreSQL。平台 SDK 例外不得扩展到通用第三方库。

### 门禁机制

`tools/license-gate/license-gate.ps1`：

1. 扫描仓库内所有 `obj/project.assets.json` 的已解析依赖（含传递依赖）。
2. 从 NuGet 缓存的 `.nuspec` 读取 SPDX 表达式；`type="file"` 时使用 `tools/license-gate/approved-packages.json` 中的显式许可证映射。
3. 逐项比对 allowlist 与平台 SDK 例外；任何未登记/未知许可证使构建失败。
4. 输出 `artifacts/license-report.json`，供 CI 与发布存档。

`approved-packages.json` 只登记“许可证元数据无法自动判定”的包（文件型许可证、平台 SDK 例外）。普通 SPDX 表达式包不需要手工登记。

### 版本策略

- `Directory.Packages.props` 集中管理，精确版本，禁止浮动版本与 `*`。
- 新增包必须在同一变更中更新：`Directory.Packages.props`、`docs/THIRD_PARTY_NOTICES.md`，必要时 `approved-packages.json`。
- 不使用 `Microsoft.Windows.Compatibility` 等聚合包；不引入任何 copyleft 仓库代码。

## M1 依赖清单

见 `docs/THIRD_PARTY_NOTICES.md`。当前运行时依赖：BouncyCastle.Cryptography（MIT）、QRCoder（MIT）、CommunityToolkit.Mvvm（MIT）、Microsoft.Extensions.Hosting*（MIT）、System.Security.Cryptography.ProtectedData（MIT）、Microsoft.WindowsAppSDK（平台 SDK 例外）、xUnit/测试 SDK（Apache-2.0/MIT）。

## 后果

- 任何 GPL/AGPL 依赖会导致门禁失败，必须先移除或替换。
- 二进制徽标/图标必须原创或来自 allowlist（Fluent System Icons MIT）；当前图标由仓库脚本生成，不引入第三方素材。
