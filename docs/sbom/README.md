# SBOM

M1 使用 CycloneDX 1.6 JSON 作为 SBOM 格式，由 `tools/license-gate` 的许可证报告与构建脚本共同产出。

## 生成方式

```powershell
# 在仓库根目录，使用 .NET 10 SDK
pwsh ./tools/license-gate/license-gate.ps1 -Root . -Output artifacts/license-report.json
pwsh ./build/win_build.ps1 -Configuration Release
```

构建成功后生成：

- `artifacts/license-report.json`：每个已解析 NuGet 包的 id/version/SPDX/来源。
- `artifacts/sbom/nyandesk-m1.cdx.json`：CycloneDX 组件清单（M1 由构建脚本从 license-report 转换）。
- `artifacts/build-provenance.json`：commit、分支、构建时间、SDK 版本、配置、SHA-256。
- `artifacts/sha256sums.txt`：发布产物校验和。

## 原则

- SBOM 必须覆盖传递依赖，不得只列直接依赖。
- 未登记许可证的包使构建失败（`license-gate.ps1` 退出码非 0）。
- SBOM 与安装包一同发布；发布说明引用 commit 与构建来源。
- 目标：SLSA Build Level 3（或等价可复现构建与 provenance）；M1 为最小 provenance。

## 注意

- 本目录不提交生成产物（见 `.gitignore` 的 `artifacts/`）。
- SBOM 中不得包含密钥、证书私钥、账户令牌或用户数据。
