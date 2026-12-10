# M1 验收记录

- 日期：2026-12-09
- 版本标签：`0.0.1-alpha-m1-20261209`
- 构建目录：`dist_windows/0.0.1-alpha-m1-20261209/`
- 环境：Windows 11 26H2（10.0.26300），.NET SDK 10.0.404（用户级安装，含 ASP.NET Core / WindowsDesktop 10.0.15 运行时），WiX Toolset 6.0.2

## 1. 交付内容

| 切片 | 内容 | 状态 |
|---|---|---|
| M0 | ADR 0000–0004、威胁模型、第三方声明、SBOM 说明、许可证门禁 | 完成（人工签字待补） |
| M1-A | `NyanDesk.sln`、CPM、Directory.Build.props、editorconfig、gitignore | 完成 |
| M1-B | Ed25519 设备身份、DPAPI 存储、9 位设备码；服务器密钥策略/端点校验/DPAPI 凭据存储 | 完成 |
| M1-C | 命名管道帧、HMAC 会话、ACL、设备身份/服务器登录/退出消息 | 完成 |
| M1-D | Windows 服务骨架、`--print-identity` / `--query-identity` / `--query-server-login` | 完成 |
| M1-D | `NyanDesk.Agent` / `NyanDesk.SecureHelper` 占位进程（`--describe`，不启动/不申请 uiAccess） | 完成 |
| M1-E | WinUI 3 壳、自定义标题栏、Mica、NavigationView、首页设备码 + 服务器密钥登录、设备/设置/关于/调试、托盘、单实例、协议激活 | 完成（视觉/托盘待人工） |
| M1-F | 自包含发布、仅中文卫星资源、WiX v6 MSI（含卸载）、许可证门禁、自动化测试 | 完成（MSI 管理员安装/卸载待人工） |
| M1-F | GitHub Actions CI（构建、测试、许可证门禁） | 完成（首次推送后生效） |

## 2. 自动化验证结果

| 项目 | 命令 | 结果 |
|---|---|---|
| 构建 | `dotnet build NyanDesk.sln -c Debug` | 0 警告 0 错误 |
| 单元/集成测试 | `dotnet test NyanDesk.sln -c Debug` | 136 通过，0 失败 |
| 许可证门禁 | `pwsh tools/license-gate/license-gate.ps1` | 66 个包，0 违规 |
| 自包含发布 + MSI | `pwsh build/win_build.ps1 -Version <version>` | 成功；MSI 约 101 MiB |
| 发布版服务 | `service/NyanDesk.Service.exe --print-identity --data-dir <temp>` | 稳定输出设备码，无 .NET 环境依赖 |
| 发布版桌面 | 启动后 UIA 检查 | 标题栏“服务已连接”、设备码、服务器登录表单、运行状态渲染 |
| 服务器密钥登录 | UIA 输入 `https://nyandesk.example.com` + 32 位密钥并点击“登录” | 显示“服务器已登录”、主机、`0123****CDEF`、64 位密钥指纹与登录时间 |
| 登录持久化 | `--query-server-login` + `server-login.bin` | `loggedIn=true`，掩码/指纹一致；文件为 DPAPI 密文，不含密钥明文 |
| 二维码移除 | 仓库检索 + UI 检查 | 无 QRCoder 依赖、无二维码入口、无二维码测试 |
| 设备码保留 | 首页/托盘/IPC/CLI | 9 位设备码仍显示、复制并可查询；远程连接定位继续使用 |
| 卫星资源 | 发布目录检查 | 应用资源以 `zh-Hans` 写入 PRI；发布目录仅保留 WinUI 硬性要求的 `zh-CN` MUI 与 `Assets`/`Microsoft.UI.Xaml`，其他语言目录全部删除 |
| MSI 结构 | `wix msi decompile` | 含 `ServiceInstall`（LocalSystem/auto）、`ServiceControl`（卸载停止删除）、协议注册、开始菜单快捷方式 |
| 单实例 + 协议激活 | 第二次启动 `nyandesk://` | 第二进程退出码 0；第一实例被唤起并聚焦首页 |
| 调试模式 | `--debug` | 标题栏显示 `DEBUG` |
| 自定义标题栏视觉 | 发布版窗口截图 | 无 Win32 标题栏；品牌区、服务状态、系统 caption buttons 正常 |
| 托盘图标/菜单 | UIA 检查 | 托盘名称含设备码；菜单“打开 NyanDesk / 复制设备码 / 退出” |
| 导航页 | UIA 选择 设备/设置/关于 | 设备空状态、设置服务器/安全/服务、关于 Apache-2.0 均渲染 |
| 占位进程 | `NyanDesk.Agent.exe --describe`、`NyanDesk.SecureHelper.exe --describe` | 输出 `implemented=false`、`uiAccess=deferred`，不启动采集/输入 |
| CI 工作流 | PyYAML 解析 `.github/workflows/ci.yml` + 本地等价命令 | 语法有效；首次推送后由 GitHub Actions 执行 |

## 3. 关键实现证据

- 设备码派生：SHA-256 域分离 + 拒绝采样，RFC 8032 签名向量通过；`collisionCounter` 参与派生。
- 设备私钥：仅以 DPAPI blob 落盘（`%ProgramData%\NyanDesk\device-identity.bin`）；测试确认明文 blob 不含 seed/公钥。
- 服务器密钥：`ServerKeyPolicy` 限制 32–256 个可打印 ASCII 字符；`ServerEndpoint` 要求 HTTPS（回环允许 HTTP）；DPAPI blob `server-login.bin`；IPC 仅返回掩码与 SHA-256 指纹。
- IPC：真实命名管道测试覆盖握手、HMAC 篡改拒绝、登录/查询/退出、未知类型结构化错误、并发客户端、停止幂等。
- 服务 ACL：目录 ACL 仅 SYSTEM/Administrators/当前服务账户；管道 ACL 拒绝 NetworkSid，仅服务账户可创建实例。
- 无 Win32 标题栏：使用 `ExtendsContentIntoTitleBar` + `SetTitleBar`；`AppWindowTitleBar.IsCustomizationSupported()` 为假时回退系统标题栏。
- 无网络面：M1 服务与桌面不监听 TCP/UDP 端口；服务器密钥登录只做本地校验与安全存储，实际网络认证在 M3。
- MSI：WiX v6 `Package.wxs` + 构建时生成服务组件；服务可执行文件为组件 KeyPath，`ServiceInstall`/`ServiceControl` 随 MSI 安装/卸载；卸载默认保留 `%ProgramData%\NyanDesk`。
- 卫星资源：`SatelliteResourceLanguages=zh-Hans` + 发布后裁剪。应用自身字符串以 `zh-Hans` 编入 PRI；WinUI 在简体中文系统上硬性查找 `zh-CN` MUI 目录，移除后会以 `0x80073B01` 崩溃，因此保留该框架目录。发布目录不再包含其他语言。

## 4. 需人工/管理员验证（不阻塞代码完成）

1. **MSI 安装/卸载**：以管理员运行
   `msiexec /i "dist_windows/<version>/installer/NyanDesk-<version>.msi"`，
   确认 `NyanDesk` 服务以 LocalSystem 运行、`sc qprivs NyanDesk` 最小权限、设备码与服务器登录状态可读写；再通过“设置 > 应用”或 `msiexec /x` 卸载，确认服务、文件、协议注册与快捷方式被移除。
2. **标题栏视觉与系统行为**：拖动、双击最大化、Snap Layouts、右键系统菜单、Alt+Space、100%–300% DPI、多显示器缩放。
3. **托盘**：图标外观、左键行为与 Windows 11 溢出区交互。
4. **Windows 10 1809–22H2**：Mica 回退、标题栏回退、DPAPI、命名管道。
5. **高对比度/屏幕阅读器**：UIA 名称、键盘 Tab 顺序、焦点可见。

## 5. 已知限制与偏差

- **服务器密钥登录范围**：M1 只做本地凭据校验与 DPAPI 存储，不建立网络连接、不向服务器验证密钥；M3 实现真实控制面认证、限流与统一错误。
- **WinAppSDK ResourceLoader**：在 unpackaged 自包含模式下调用 `new ResourceLoader()` 触发原生 stowed exception（0xC000027B）。XAML 仍使用 `x:Uid` + `Resources.resw`；代码侧字符串改为 `Strings` 镜像表。
- **中文卫星资源**：应用资源语言为 `zh-Hans`（编入 PRI）；WinUI 框架 MUI 必须保留 `zh-CN`，否则启动崩溃。其他语言目录已删除。
- **TPM**：M1 仅 DPAPI；TPM 2.0（CNG Platform Crypto Provider）迁移列为 M7 前安全项，ADR-0003 已记录。
- **IPC 登录授权**：M1 本地认证用户均可调用服务器登录/退出；M3 前增加调用者授权/管理员策略（威胁模型已记录）。
- **`--minimized`**：启动后最小化窗口；托盘常驻行为需人工确认。
- **Windows 10**：仅尽力支持，未在真实 Windows 10 机器验证。
- **发布 PRI**：WinUI 的 `<TargetName>.pri` 不会自动进入 publish 输出，已通过 `CopyPriToPublishDirectory` target 修复；缺失时应用启动即崩溃。
- 未实现（按 Spec 属后续里程碑）：采集、编码、网络、会话、UAC/安全桌面、文件/剪贴板/音频、Android/Web。

## 6. M1 退出条件对照

| 条件 | 状态 |
|---|---|
| 干净 Windows 11 可构建、安装、启动、卸载 | 构建/启动/MSI 生成已验证；MSI 安装/卸载待管理员人工执行 |
| 无可见 Win32 标题栏；Snap/双击/右键菜单正常 | 官方路径 + 截图确认无 Win32 chrome；Snap/双击/DPI 待人工 |
| 设备码稳定；密钥存 TPM/DPAPI | DPAPI 已验证；TPM 延后 |
| 服务最小特权；IPC 有 ACL | 代码/脚本就绪；`sc privs` 待安装后人工核对 |
| 托盘、单实例、协议激活 | 单实例/协议激活已验证；托盘图标/菜单已 UIA 验证，视觉/左键待人工 |

