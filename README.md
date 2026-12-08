# NyanDesk 喵桌

自托管、端到端加密、低延迟、零内核驱动的远程桌面与游戏串流系统。

- 仓库：<https://github.com/xiaoluo2333/nyandesk>
- 规格书：[spec_agent/NyanDesk-SPEC.md](spec_agent/NyanDesk-SPEC.md)（Spec v2.2）
- 当前状态：M0 文档与合规基线完成；M1 代码已完成并通过自动化验证，安装/卸载、标题栏视觉与托盘待人工验收。详见 [M1 验收记录](docs/M1-ACCEPTANCE.md)。

## 平台

| 平台 | 角色 | 技术 |
|---|---|---|
| Windows 10/11 | 被控端 + 主控端 | WinUI 3 / Windows App SDK、.NET 10 |
| Android 12+ | 仅主控（M4） | .NET MAUI |
| Web | 主控/查看（M4） | TypeScript + WebCodecs + WebTransport |
| 服务器 | 信令 / 中转 / STUN/TURN / Web 托管（M3） | ASP.NET Core 10、QUIC |

## 里程碑

按 Spec §0.3 执行：M0 规格与合规 → M1 骨架与设备码 → M2 采集编码 → M3 传输 → M4 Android/Web → M5+。

M1 交付范围：

- 仓库骨架与集中依赖管理（`Directory.Packages.props`）。
- `NyanDesk.Core`：Ed25519 设备身份、DPAPI 保护存储、9 位设备码、二维码载荷。
- `NyanDesk.Ipc`：命名管道帧、HMAC 会话、ACL。
- `NyanDesk.Service`：Windows 服务骨架、最小特权安装脚本。
- `NyanDesk.Agent` / `NyanDesk.SecureHelper`：M1 占位进程（`--describe` 输出状态；不由服务启动、不申请 uiAccess）。
- `NyanDesk.Desktop`：WinUI 3 壳、自定义标题栏、Mica、NavigationView、首页/设备/设置/关于、托盘、单实例、协议激活。
- CI：GitHub Actions 构建、测试与许可证门禁（`.github/workflows/ci.yml`）。

不包含：采集、编码、网络会话、UAC/安全桌面、文件/剪贴板/音频、Android/Web 客户端；Agent/SecureHelper 仅占位。

## 构建

要求：.NET 10 SDK（含 ASP.NET Core 与 Windows Desktop 运行时）、Windows 10 1809+。

```powershell
# 使用本机 .NET 10（示例路径）
$dotnet = 'C:\Users\luowe\.local\share\dotnet10\dotnet.exe'

& $dotnet restore NyanDesk.sln
& $dotnet build NyanDesk.sln -c Debug
& $dotnet test NyanDesk.sln -c Debug

# 许可证门禁
pwsh ./tools/license-gate/license-gate.ps1
```

自包含发布（服务 + WinUI 3 桌面，win-x64）：

```powershell
# 版本目录名必须与提交标题中的版本一致，例如 0.0.1-alpha-1a2b3c
pwsh ./build/win_build.ps1 -Version 0.0.1-alpha-7a3c91 `
  -Dotnet C:\Users\luowe\.local\share\dotnet10\dotnet.exe
```

输出固定在版本化目录中，禁止直接写到 `dist_windows/` 根：

```text
dist_windows/<version>/
├─ service/
├─ desktop/
├─ installer/
├─ build-provenance.json
└─ sha256sums.txt
```

安装/卸载（需要管理员）：

```powershell
pwsh ./dist_windows/<version>/installer/install.ps1 `
  -ServiceSourceDir ./dist_windows/<version>/service `
  -DesktopSourceDir ./dist_windows/<version>/desktop

pwsh ./dist_windows/<version>/installer/uninstall.ps1
```

服务诊断（无需管理员）：

```powershell
./dist_windows/<version>/service/NyanDesk.Service.exe --print-identity --data-dir <临时目录>
./dist_windows/<version>/service/NyanDesk.Service.exe --query-identity   # 查询正在运行的服务
./dist_windows/<version>/service/NyanDesk.Service.exe --console --data-dir <临时目录>
```

桌面调试：`NyanDesk.Desktop.exe --debug` 显示 Debug 徽标与调试页；协议激活 `nyandesk://connect?code=<9位设备码>`。首次启动的桌面实例会转发给已运行实例并退出。

## 文档

- [M0 冻结记录](docs/adr/0000-m0-freeze-record.md)
- [许可证与依赖 allowlist](docs/adr/0001-license-and-dependency-allowlist.md)
- [UI 基准](docs/adr/0002-ui-baseline.md)
- [设备码与设备身份](docs/adr/0003-device-code-and-identity.md)
- [本地 IPC](docs/adr/0004-local-ipc.md)
- [M1 验收记录](docs/M1-ACCEPTANCE.md)
- [威胁模型](docs/THREAT-MODEL.md)
- [第三方声明](docs/THIRD_PARTY_NOTICES.md)
- [SBOM](docs/sbom/README.md)

Android UI 视觉与交互基准：[spec_agent/NyanDesk-Android-Prototype.html](spec_agent/NyanDesk-Android-Prototype.html)（设计稿，M4 用 .NET MAUI 实现）。`NyanDesk-Android-UI-Mockups.html` 仅作历史布局参考。Android 目前只计划构建 x86（与开发机架构一致），不构建其他 ABI。

## 许可

- 代码：Apache-2.0，见 [LICENSE](LICENSE)。Copyright 2026 xiaoluo2333。
- 文档与规格：CC BY 4.0。
- 运行时依赖仅允许 MIT / BSD-2 / BSD-3 / Apache-2.0 / ISC / CC0 / Unlicense / MS-PL / Zlib / PostgreSQL，以及 Spec §3.2 的平台 SDK 例外；禁止 GPL/AGPL。
- 不使用内核驱动、专有采集 SDK、Win32 标题栏；不复制 copyleft 项目代码。

## 安全

- 端到端加密、零知识中转（M3 起）；M1 仅本地设备身份与 IPC。
- 设备私钥使用 DPAPI 保护；不写入日志、不提交仓库。
- 默认无遥测、无云依赖、无第三方分析。

## 调试

- `NyanDesk.Desktop.exe --debug`：显示 Debug 设置页（M1 起仅占位，Spec §7.8）。
- `--debugcli --help`：调试 CLI（开发中）。
- 调试日志默认不回传；不得在日志中记录密钥、验证码、令牌或屏幕内容。
