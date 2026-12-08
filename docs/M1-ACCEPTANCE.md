# M1 验收记录

- 日期：2026-12-08
- 版本标签：`0.0.1-alpha-badc0d`
- 构建目录：`dist_windows/0.0.1-alpha-badc0d/`
- 环境：Windows 11 26H2（10.0.26300），.NET SDK 10.0.404（用户级安装，含 ASP.NET Core / WindowsDesktop 10.0.15 运行时）

## 1. 交付内容

| 切片 | 内容 | 状态 |
|---|---|---|
| M0 | ADR 0000–0004、威胁模型、第三方声明、SBOM 说明、许可证门禁 | 完成（人工签字待补） |
| M1-A | `NyanDesk.sln`、CPM、Directory.Build.props、editorconfig、gitignore | 完成 |
| M1-B | Ed25519 设备身份、DPAPI 存储、9 位设备码、二维码载荷 | 完成 |
| M1-C | 命名管道帧、HMAC 会话、ACL、服务端/客户端 | 完成 |
| M1-D | Windows 服务骨架、`--print-identity` / `--query-identity`、安装/卸载脚本 | 完成（管理员安装待人工） |
| M1-D | `NyanDesk.Agent` / `NyanDesk.SecureHelper` 占位进程（`--describe`，不启动/不申请 uiAccess） | 完成 |
| M1-E | WinUI 3 壳、自定义标题栏、Mica、NavigationView、首页/设备/设置/关于/调试、托盘、单实例、协议激活 | 完成（视觉/托盘待人工） |
| M1-F | 自包含发布、许可证门禁、自动化测试、验收记录 | 完成 |
| M1-F | GitHub Actions CI（构建、测试、许可证门禁） | 完成（首次推送后生效） |

## 2. 自动化验证结果

| 项目 | 命令 | 结果 |
|---|---|---|
| 构建 | `dotnet build NyanDesk.sln -c Debug` | 0 警告 0 错误 |
| 单元/集成测试 | `dotnet test NyanDesk.sln -c Debug` | 108 通过，0 失败 |
| 许可证门禁 | `pwsh tools/license-gate/license-gate.ps1` | 67 个包，0 违规 |
| 自包含发布 | `pwsh build/win_build.ps1 -Version 0.0.1-alpha-badc0d` | 成功 |
| 发布版服务 | `service/NyanDesk.Service.exe --print-identity --data-dir <temp>` | 稳定输出设备码，无 .NET 环境依赖 |
| 发布版桌面 | 启动后 UIA 检查 | 窗口 “NyanDesk”、标题栏“服务已连接”、设备码 `931-999-639`、首页全部卡片渲染 |
| 单实例 + 协议激活 | 第二次启动 `nyandesk://connect?code=123456789` | 第二进程退出码 0；第一实例连接框显示 `123-456-789` |
| 调试模式 | `--debug` | 标题栏显示 `DEBUG` |
| 自定义标题栏视觉 | 发布版窗口截图 | 无 Win32 标题栏；品牌区、服务状态、系统 caption buttons 正常 |
| 托盘图标 | 展开 Windows 11 隐藏图标后 UIA 检查 | 找到 `SystemTray.NormalButton`，名称为 `NyanDesk · 271-545-746` |
| 托盘菜单 | 右键托盘图标后 UIA 检查 | 菜单项：打开 NyanDesk / 复制设备码 / 退出 |
| 二维码对话框 | 点击“二维码”后 UIA + 截图 | 弹出“设备二维码”，显示可扫描 QR 与提示；应用不崩溃 |
| 导航页 | UIA 选择 设备/设置/关于 | 设备空状态、设置安全/服务、关于 Apache-2.0 均渲染 |
| 服务 IPC | 服务控制台 + `--query-identity` | 返回与 `--print-identity` 相同的设备码 |
| 占位进程 | `NyanDesk.Agent.exe --describe`、`NyanDesk.SecureHelper.exe --describe` | 输出 `implemented=false`、`uiAccess=deferred`，不启动采集/输入 |
| CI 工作流 | PyYAML 解析 `.github/workflows/ci.yml` + 本地等价命令 | 语法有效；首次推送后由 GitHub Actions 执行 |

## 3. 关键实现证据

- 设备码派生：SHA-256 域分离 + 拒绝采样，RFC 8032 签名向量通过；`collisionCounter` 参与派生。
- 私钥：仅以 DPAPI blob 落盘（`%ProgramData%\NyanDesk\device-identity.bin`）；测试确认明文 blob 不含 seed/公钥。
- IPC：真实命名管道测试覆盖握手、HMAC 篡改拒绝、未知类型返回结构化错误、并发客户端、停止幂等。
- 服务 ACL：目录 ACL 仅 SYSTEM/Administrators/当前服务账户；管道 ACL 拒绝 NetworkSid，仅服务账户可创建实例。
- 无 Win32 标题栏：使用 `ExtendsContentIntoTitleBar` + `SetTitleBar`；`AppWindowTitleBar.IsCustomizationSupported()` 为假时回退系统标题栏。发布版窗口截图确认无系统 chrome，系统 caption buttons 位于内容右上角。
- 托盘：Windows 11 默认把新图标放入隐藏区；展开后 UIA 可读取图标名称（含动态设备码）与右键菜单，证明 `Shell_NotifyIcon` 已创建。
- 二维码：QRCoder 本地生成 PNG，HomePage 先校验 PNG 签名，再写入临时文件并交给 `BitmapImage`；对话框打开、图像渲染与关闭均已验证。此前 `InMemoryRandomAccessStream` + `AsStreamForWrite` 组合会在点击时触发 0xC000027B，已移除。
- 无网络面：M1 服务不监听任何 TCP/UDP 端口。

## 4. 需人工/管理员验证（不阻塞代码完成）

1. **安装/卸载**：以管理员运行
   `pwsh dist_windows/0.0.1-alpha-badc0d/installer/install.ps1 -ServiceSourceDir ... -DesktopSourceDir ...`，
   确认服务以 LocalSystem 启动、`sc qprivs NyanDesk` 为最小权限、设备码与发布版一致；再运行 `uninstall.ps1` 确认干净卸载。
2. **标题栏视觉与系统行为**：拖动、双击最大化、Snap Layouts、右键系统菜单、Alt+Space、100%–300% DPI、多显示器缩放。
3. **托盘**：图标存在与右键菜单项已自动化验证；图标外观、左键行为与 Windows 11 溢出区交互待人工。
4. **二维码**：对话框、PNG 渲染与提示已自动化验证；手机扫描 `nyandesk://device?...` 并核对设备码/指纹仍需人工。M4 客户端尚未实现，仅校验载荷。
5. **Windows 10 1809–22H2**：Mica 回退、标题栏回退、DPAPI、命名管道。
6. **高对比度/屏幕阅读器**：UIA 名称、键盘 Tab 顺序、焦点可见。

## 5. 已知限制与偏差

- **WinAppSDK ResourceLoader**：在 unpackaged 自包含模式下调用 `new ResourceLoader()` 触发原生 stowed exception（0xC000027B）。XAML 仍使用 `x:Uid` + `Resources.resw`；代码侧字符串改为 `Strings` 镜像表，并在文件中注明需与两个 resw 同步。
- **TPM**：M1 仅 DPAPI；TPM 2.0（CNG Platform Crypto Provider）迁移列为 M7 前安全项，ADR-0003 已记录。
- **托盘视觉**：图标与菜单项已用 UIA 验证；图标外观、左键行为与溢出区交互需人工确认。
- **`--minimized`**：启动后最小化窗口；托盘常驻行为需人工确认。
- **Windows 10**：仅尽力支持，未在真实 Windows 10 机器验证。
- **发布 PRI**：WinUI 的 `<TargetName>.pri` 不会自动进入 publish 输出，已通过 `CopyPriToPublishDirectory` target 修复；缺失时应用启动即崩溃。
- 未实现（按 Spec 属后续里程碑）：采集、编码、网络、会话、UAC/安全桌面、文件/剪贴板/音频、Android/Web。

## 6. M1 退出条件对照

| 条件 | 状态 |
|---|---|
| 干净 Windows 11 可构建、安装、启动、卸载 | 构建/启动已验证；安装/卸载待管理员人工执行 |
| 无可见 Win32 标题栏；Snap/双击/右键菜单正常 | 官方路径 + 截图确认无 Win32 chrome；Snap/双击/DPI 待人工 |
| 设备码稳定；密钥存 TPM/DPAPI | DPAPI 已验证；TPM 延后 |
| 服务最小特权；IPC 有 ACL | 脚本与代码就绪；`sc privs` 待安装后人工核对 |
| 托盘、单实例、协议激活 | 单实例/协议激活已验证；托盘图标/菜单已 UIA 验证，视觉/左键待人工 |
