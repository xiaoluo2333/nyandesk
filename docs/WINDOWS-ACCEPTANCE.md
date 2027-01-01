# Windows 真机验收记录

- 日期：2027-01-01
- 范围：WinUI 桌面壳、Windows 服务端证书 CLI、Windows Root 证书存储、私有 CA TLS 校验、DXGI / Windows.Graphics.Capture / SendInput、WinUI 设置页新能力与外观模式
- 环境：Windows 11 x64（本机 `XIAOLUOOS-PC-JG`）、.NET SDK 10.0.404、Windows App SDK 2.7.0、MSVC / Windows SDK 10.0.26100；显示器 `\\.\DISPLAY1` 2560×1600 @ (0,0) 主屏，系统缩放 150%
- 约束：只操作项目目录与本机验收进程；除项目证书安装外不修改系统设置（外观「跟随系统」实时验证时临时切换 `AppsUseLightTheme` 并在同一命令的 `finally` 中恢复原值）；不上传密钥、屏幕内容或证书私钥

## 1. 通过项

| # | 验收项 | 结果 | 证据 |
|---|---|---|---|
| 1 | WinUI 客户端构建与后台启动（`--debugcli --background --page=settings`） | 通过 | Release 构建 0 警告 0 错误；自检日志 `exstyle=0x08000100 ws_ex_noactivate=True ws_ex_toolwindow=False ws_ex_topmost=False topmost_assert=OK foreground_equals_window=False iconic=False visible=True`，窗口 `visible=True`、不抢焦点、不置顶、保留任务栏/托盘图标（`artifacts/acceptance/ui-theme/logs/desktop.log`） |
| 2 | 服务端 CLI 生成自签 CA 与服务端证书 | 通过 | `artifacts/acceptance/server-20270101-143134/certs/`（`ca.crt`、`server.crt`、受限 ACL 私钥）；服务端日志 `TLS 1.3 enabled: mode self_signed; server certificate SHA-256 f6742f1a8192196c99b9b6f3783574bb2d51dfeceedb432e26ce5cad1bae4534; CA SHA-256 0960817955c1e07ff82812b0c2b685be400f658cb7e55228ddd3a9953ef179fb`；仅监听 `https://127.0.0.1:8443` |
| 3 | 设置页导入 CA | 通过 | 导入 `ca.crt` 后 `trust.json` 指纹 `09608179…79fb`，日志「已导入客户端信任根。」，卡片显示 CA 指纹与导出路径 `artifacts/acceptance/client-data/certificates/trusted-ca.pem` |
| 4 | 安装进 Windows Root 证书存储（LocalMachine 被拒回退 CurrentUser） | 通过 | 首次安全提示拒绝后返回 `installed=False scope=root`（Win32 错误 5/1223），界面给出 `certutil` 命令且不静默失败；重试同意后回退 CurrentUser：`installed=True scope=current-user method=CertAddCertificateContextToStore (CurrentUser\Root)`，提示「已安装到当前用户 Root 证书存储，并已通过证书存储枚举确认；如需全机信任，请以管理员身份重新安装。」；界面显示 `存储枚举：LocalMachine\Root=未找到；CurrentUser\Root=已找到（范围：current-user）`；`certutil -verify` 与 PowerShell 枚举确认 `CN=NyanDesk Local CA 00657ab2` 指纹 `E4F34F8026571FD79E2A111C5B666BE0ECB833F0`（`artifacts/acceptance/trust-verify.txt`） |
| 5 | IP 直连本机服务端，私有 CA TLS 校验真通过 | 通过 | 设置页探测 `https://127.0.0.1:8443`：`服务器证书探测成功：https://127.0.0.1:8443/ caMatches=True`，显示服务器证书指纹 `F6:74:2F:1A…`、CA 匹配=是、SAN 与有效期；校验走 `TlsTrustContext` 自定义根信任（保留主机名/有效期/serverAuth 校验），没有任何关闭校验分支 |
| 6 | DXGI 桌面复制首帧 | 通过 | `NyanDesk.Agent --capture dxgi 0 artifacts/acceptance-dxgi.bmp` 与原生探针 `--capture 0 artifacts/acceptance-dxgi-native.bmp` 均生成 2560×1600 BGRA BMP（16,384,054 字节）；首页预览日志 `已获取桌面预览：dxgi 2560x1600 bytes=16384000` |
| 7 | Windows.Graphics.Capture 首帧 | 通过 | `NyanDesk.Agent --capture wgc 0 artifacts/acceptance-wgc.bmp` 生成 2560×1600 BGRA BMP（16,384,054 字节），与 DXGI 首帧同分辨率 |
| 8 | 显示器位置/分辨率枚举与实际一致 | 通过 | Agent 探测与原生探针均列出 `\\.\DISPLAY1 2560×1600 @ 0,0 主屏`，与系统实际分辨率一致；设置 → 诊断「显示器」行显示同一结果；失败路径统一返回结构化 `CaptureFailureReason`/`InputFailureReason`（不经 UI 抛裸异常），单测与 `--probe-kernel details` 覆盖 |
| 9 | SendInput 可逆注入 | 通过 | `NyanDesk.Agent --input-probe`：光标由 (1404,1070) 移至 (1392,1070)，`shift=true`，随后复位回 (1404,1070)，仅发送无副作用测试输入；设置 → 诊断显示 `SendInput（sendinput）：Windows 已验证` |
| 10 | 私有 CA TLS 校验下的 WinUI 服务器登录与证书设置加载 | 通过 | 首页使用服务器密钥登录保存成功；设置页「加载服务器证书设置」成功拉取 `GET /api/v1/tls` 并回显当前证书类型、指纹、颁发者、SAN、证书链、有效期 |
| 11 | 证书类型三选一（自签 / 公开证书 IP 版 / 公开证书域名版） | 通过 | 三个单选项可用；切换为公开证书导入（IP 版）后展示导入面板与提示；切回自签后服务端恢复 `certificateMode=self_signed`（`tls-settings.json`、`GET /api/v1/tls`） |
| 12 | 公开证书导入校验（SAN 覆盖、链完整、私钥配对）与热加载 | 通过 | 错私钥：拒绝并提示「私钥与证书不匹配。」；域名版用 `127.0.0.1` 访问：拒绝并提示「域名版证书需通过域名访问，当前用 127.0.0.1 访问」；测试私有根签发的 IP 版合法链（`artifacts/acceptance/public-cert/chain.pem` + `leaf.key`）：`公开证书导入成功：mode=public_ip reloaded=True`，热加载后指纹变为 `6B:89:F5:98…`；随后切回自签 |
| 13 | 80 端口策略（关闭 / 仅 301 跳转，默认跳转） | 通过（控制面与持久化） | 设置页单选项默认选中「只跳转（301 → 443）」；切换「关闭」与「只跳转」后 `tls-settings.json` 的 `port80Policy` 持久化为 `off`/`redirect` 并回读一致；服务端按策略规划监听（实际 80/443 监听未在本机拉起，见 §3） |
| 14 | 日志独立标签页读取日志文件且 `debugcli` 强制 ALL | 通过 | 日志页状态行显示 `desktop.log 路径 · 等级 ALL（由 debugcli 覆盖） · 过滤 ALL`，出现 `[DEBUG]` 行（诊断探测、外观主题变化等），`DEBUG` 徽标常驻；支持等级过滤、暂停/继续、清空视图、刷新（截图 `10-skin-logs.png`） |
| 15 | 诊断标签页 | 通过 | 设备与服务、采集与输入两卡；采集源列出 DXGI 桌面复制 / Windows.Graphics.Capture 均「Windows 已验证」，输入列出 SendInput「Windows 已验证」，内核驱动显示「未捆绑（可选，由用户自行安装）」；失败时显示「Windows 验证失败：原因」并保留功能（截图 `11-skin-diagnostics.png`） |
| 16 | 外观模式三选一（浅色 / 深色 / 跟随系统） | 通过 | 见 §2；截图 `02`–`08` |
| 17 | 浅色皮肤资源恢复与复用 | 通过 | 见 §2；截图 `01`、`02`、`09`、`10`、`11` |

## 2. 外观模式与皮肤回归

- 皮肤比对：`git show d756c68:src/NyanDesk.Desktop/Pages/SettingsPage.xaml`（重写前基线）与已完成桌面分支 `backup/local-0.4.13` 的 `App.xaml` 对照。重写后的设置页只引用了 WinUI 默认 `CardBackgroundFillColorDefaultBrush` 等主题资源，而完成版 WinUI 界面使用的浅色皮肤资源（`BgBrush/SurfaceBrush/SurfaceHoverBrush/SurfacePressedBrush/LineBrush/LineStrongBrush/TextBrush/TextSoftBrush/MutedBrush/MutedDimBrush`、`Accent*`、`Success*/Warning*/Danger*`、`DebugBadgeBrush`、`BrandMarkBrush`、`TextControl*` 令牌、`FieldTextBoxStyle`/`FieldPasswordBoxStyle`/`NyanButtonStyle` 控件模板、`UiFontFamily`/`MonoFontFamily`）以及 204 px 白色侧栏 + 48 px 标题栏 + 画布外壳没有带入。本次按「找回并复用，不从零重画」处理：
  - `App.xaml` 恢复上述令牌、控件模板与字体；以同名 `ThemeDictionaries` 的 `Light` 字典存放旧浅色基准值，`Default` 字典补齐同名深色值；框架控件（单选按钮、文本框聚焦边框）的强调色在顶层固定为皮肤强调色 `#2563EB`，不再跟随系统强调色（本机系统强调色为红）。
  - `MainWindow.xaml(.cs)` 恢复白色 204 px 侧栏（发丝线分隔、强调色圆点 + 强调色文字选中态）、48 px 标题栏（蓝色渐变品牌标 + 服务状态 + DEBUG 徽标）与 `#F4F5F7` 主画布，导航仍为首页/设备/设置 + 页脚关于（debug 模式追加调试）。
  - `SettingsPage.xaml(.cs)` 卡片改为 `SurfaceBrush` + `LineBrush` + 6 px 圆角，内嵌面板改 `BgBrush` + 发丝线；输入框/密码框使用旧扁平模板（34 px、6 px 圆角），按钮使用旧描边模板（32 px），标签为 12 px `MutedBrush`，指纹/设备码等使用 `MonoFontFamily`；日志终端恢复 `#0E1116` 底 + `LineStrongBrush` 描边 + 6 px 圆角；标签页选中态为强调色文字。
  - 默认外观由「跟随系统」改为「浅色」，首次启动（无 `appearance.txt`）渲染完整旧浅色皮肤；三选一保留并通过 WinUI 原生 `RequestedTheme` 实现，未自绘配色。
- 实测记录（日志 `artifacts/acceptance/ui-theme/logs/desktop.log`，截图 `.screenshots/windows-acceptance/`）：
  1. 删除 `appearance.txt` 后启动：`外观模式已应用：浅色（RequestedTheme=Light）`、`外观实际主题变化：Light`，界面为浅色皮肤（`02-appearance-light-default.png`）。
  2. 选择「深色」：`外观模式已应用：深色（RequestedTheme=Dark）`、`外观实际主题变化：Dark`，`appearance.txt=dark`（`03-appearance-dark.png`）。
  3. 重启：启动即 `外观模式已应用：深色（RequestedTheme=Dark）`，单选保持「深色」（`04-appearance-dark-restart.png`）。
  4. 选择「跟随系统」：`RequestedTheme=Default`，系统为深色时渲染深色（`06-follow-system-os-dark.png`）；临时将 `HKCU\…\Themes\Personalize\AppsUseLightTheme` 置 1 并广播 `WM_SETTINGCHANGE(ImmersiveColorSet)` 后实时 `外观实际主题变化：Light`、状态行「当前渲染：浅色」（`07-follow-system-live-light.png`）；恢复原值 0 后实时回到 `Dark`（`08-follow-system-restored-dark.png`），注册表已还原。
  5. 切回「浅色」：`appearance.txt=light`，渲染浅色（`05-appearance-light.png`）；验收结束后删除测试生成的 `appearance.txt`，保持首次启动默认浅色。
- 首页回归：`--background --page=home --debugcli snapshot=…` 正常获取 DXGI 预览 2560×1600 并保存快照后退出（`artifacts/acceptance/ui-theme/home-regression.png`）。

## 3. 失败项与未覆盖项

- 阻断性失败项：**无**。验收过程中发现并修复的缺陷：
  1. PFX 导入后在 Windows 上再导出/重打包失败：`CertificateLoader.LoadPkcs12` 增加 `X509KeyStorageFlags.Exportable` 修复并复测通过。
  2. Root 安装曾可能「写入成功但未生效」：`SystemTrustInstaller` 增加 `VerifyCertificateInWindowsRoot` 存储枚举确认，未枚举到即返回失败原因与 `certutil` 命令。
  3. 设置页重写丢失已完成 WinUI 皮肤的浅色资源与外壳、且默认跟随系统深色导致外观不一致：已按 §2 找回旧皮肤资源并复用，默认浅色。
- 设计内回退（非失败）：`LocalMachine\Root` 需要管理员；无人值守下安全提示被拒/权限不足时按既有回退走 `CurrentUser\Root`，并明确提示「如需全机信任，请以管理员身份重新安装」。
- 未覆盖项：
  1. **443/80 真实监听**：本机验收仅验证 80 端口策略的控制面切换、持久化与服务端监听规划；在 Windows 上同时绑定 443/80 的真实 301 跳转与关闭即停由 Linux/自动化测试（`TlsSettingsTests`）覆盖，未在本机重新拉起 443/80 监听。
  2. **公开域名版真实 CA 与 ACME**：公开证书导入校验用本机测试私有根签发的 IP 版叶子证书验证（SAN/链/私钥配对/热加载/拒绝路径）；真实公网 CA 签发证书与 ACME 自动签发未验证（ACME 仅预留字段，不实现）。
  3. **可选驱动**：虚拟显示/虚拟 HID 驱动适配点未安装真实驱动（零内核驱动约束，驱动由用户自行安装，不随安装包分发）。
  4. **管理员级 LocalMachine 信任**：本次未以管理员身份完成全机 Root 安装（UAC 无人点击）；已验证被拒回退 CurrentUser 与可复制的 `certutil` 命令。
  5. 既有其他人工项不在本片范围：MSI 安装/卸载与托盘视觉、真实双机 NAT 穿透与画面质量、锁屏/UAC 安全桌面等（见 M3-PLAN 人工验收列表）。

## 4. 证据文件

- 截图（`.screenshots/windows-acceptance/`）：
  - `01-settings-connection.png`：浅色皮肤设置页「连接」标签页顶部
  - `02-appearance-light-default.png`：首次启动默认浅色 + 外观卡（浅色选中，强调色蓝）
  - `03-appearance-dark.png`：切换深色
  - `04-appearance-dark-restart.png`：重启后保持深色
  - `05-appearance-light.png`：切回浅色
  - `06-follow-system-os-dark.png`：跟随系统（系统为深色）
  - `07-follow-system-live-light.png`：系统主题切到浅色后实时生效
  - `08-follow-system-restored-dark.png`：系统主题恢复深色后实时还原
  - `09-skin-settings-bottom.png`：设置页底部（公开证书导入、80 端口策略、外观卡）
  - `10-skin-logs.png`：日志标签页（读文件、ALL 覆盖、DEBUG 徽标）
  - `11-skin-diagnostics.png`：诊断标签页（采集与输入「Windows 已验证」）
- 数据与日志（`artifacts/acceptance/`，已在 `.gitignore` 中不提交）：
  - `desktop-logs/desktop.log`（首轮真机验收日志）、`ui-theme/logs/desktop.log`（皮肤与外观验收日志）
  - `server-20270101-143134/`（服务端数据目录、`tls-settings.json`、`certs/`）
  - `client-data/certificates/`（`trust.json`、`trusted-ca.pem`）、`public-cert/`（测试公开链）、`trust-verify.txt`
  - `acceptance-dxgi.bmp`、`acceptance-dxgi-native.bmp`、`acceptance-wgc.bmp`（2560×1600 首帧）
  - `capture-window.ps1`、`ui-theme/uia.ps1`、`ui-theme/system-theme.ps1`（窗口截图、UI Automation、系统主题临时切换与恢复脚本）

## 5. 自动化回归与产物

- `dotnet build NyanDesk.sln -c Release`：0 警告 0 错误。
- `dotnet test NyanDesk.sln -c Release --no-build`：9 个测试项目共 342 项全部通过（Core 119、Kernel 12、Ipc 32、Protocol 55、Client 7、Server 67、Integration 9、Service 15、Shell 26），0 失败 0 跳过。
- 打包：`build/win_build.ps1` 先执行 `build/native_build.ps1 -SkipProbe` 并校验 `NyanDesk.Capture.dll`，桌面发布输出必须包含该原生库；`build-provenance.json` 含 `schemaVersion: 1` 与 `gitDirty`（`git status --porcelain --untracked-files=no`），正式产物 `gitDirty=false`，产物目录 `dist_windows/<版本>/`（`service/`、`desktop/`、`installer/NyanDesk-<版本>.msi`、`build-provenance.json`、`sha256sums.txt`）。

## 6. 测试 CA 说明（保留，未删除）

按用户决定，验收期间装入本机证书存储的测试 CA 暂不删除，便于回归；如需清理可执行下列命令（不影响任何用户数据）：

| 存储 | 主题 | SHA-1 指纹 |
|---|---|---|
| CurrentUser\Root | `CN=NyanDesk Local CA 00657ab2, O=NyanDesk`（验收导入的 CA） | `E4F34F8026571FD79E2A111C5B666BE0ECB833F0` |
| CurrentUser\Root | `CN=NyanDesk Local CA 9426f575, O=NyanDesk` | `C29530A1E2EFA4493401097DA2B01B4DB0DC50D8` |
| CurrentUser\Root | `CN=NyanDesk Local CA 600eb40b, O=NyanDesk` | `0E1BB4FCB5F377A1E8C76046D616E78B1B911404` |
| CurrentUser\Root | `CN=NyanDesk Local CA bdda55e2, O=NyanDesk` | `661FD25D44F47DE9A89E128BB0D897AD42FCA861` |
| LocalMachine\Root | `CN=NyanDesk Local CA bdda55e2, O=NyanDesk`（验收期间出现，非本片 CurrentUser 回退写入） | `661FD25D44F47DE9A89E128BB0D897AD42FCA861` |

```powershell
# 当前用户 Root（无需管理员）
certutil -user -delstore Root E4F34F8026571FD79E2A111C5B666BE0ECB833F0
certutil -user -delstore Root C29530A1E2EFA4493401097DA2B01B4DB0DC50D8
certutil -user -delstore Root 0E1BB4FCB5F377A1E8C76046D616E78B1B911404
certutil -user -delstore Root 661FD25D44F47DE9A89E128BB0D897AD42FCA861
# 本机 Root（需要管理员）
certutil -delstore Root 661FD25D44F47DE9A89E128BB0D897AD42FCA861
```
