# NyanDesk 喵桌

自托管、端到端加密、低延迟、零内核驱动的远程桌面与游戏串流系统。

- 仓库：<https://github.com/xiaoluo2333/nyandesk>
- 规格书：[spec_agent/NyanDesk-SPEC.md](spec_agent/NyanDesk-SPEC.md)（Spec v2.2）
- 当前状态：M0 文档与合规基线完成；M1 代码已收口（自动化验证通过，MSI 安装/卸载、标题栏视觉与托盘待人工验收）；M2 原生采集首个切片已落地，并完成采集源/输入后端可插拔接口预留与无显示器降级（DXGI/WGC/SendInput 与可选驱动适配为 Windows 专属实现，已在 Windows 真机验收通过，见 [Windows 真机验收](docs/WINDOWS-ACCEPTANCE.md)）；M3 服务端数据面已完成——ND-HS/2 握手与 AES-256-GCM 帧、输入/视频编解码、会话信令、零知识中继、`/data` 与 `/relay` 端到端加密会话、PostgreSQL 17 存储（含 JSON 回退）与 `.xlkey` 加密服务器密钥；证书双轨已落地——私有链路默认自签 CA 证书（服务端生成/导入/轮换、客户端设置页证书操作、系统信任根安装与 .NET TLS 私有 CA 校验，Windows Root 路径已在 Windows 真机验收通过，见 [Windows 真机验收](docs/WINDOWS-ACCEPTANCE.md)），Web 控制台与 WinUI 设置页均支持公开证书导入（IP 版/域名版）与 SAN/证书链/私钥配对真实校验、热加载回滚，80/443 与 WSS 分层、80 端口默认仅 301 跳转或关闭、ACME 字段仅预留说明。Linux 服务宿主、IPC、桌面宿主（.NET + GTK/WebKitGTK + 共享 TypeScript 前端）与 nd/1 控制面协议（客户端/服务端）已完成；纯 Web 控制台已接入浏览器会话链路（`/signal` 信令状态机、WebRTC 直连优先、零知识中继兜底、浏览器侧 ND-HS/2 端到端加密）。Windows WinUI 设置页已同步证书三选一、公开证书导入校验、80 端口策略、独立日志/诊断标签页与外观三选一（浅色/深色/跟随系统，默认浅色，复用已完成 WinUI 浅色皮肤资源）。详见 [M1 验收记录](docs/M1-ACCEPTANCE.md)、[M3 计划与验收](docs/M3-PLAN.md)、[架构摘要](docs/ARCHITECTURE-SUMMARY.md)、[Linux 平台计划](docs/LINUX-PLATFORM-PLAN.md)、[证书双轨与私有 CA](docs/CERTIFICATES.md)、[控制面协议](docs/PROTOCOL-SLICE.md) 与 [Windows 真机验收](docs/WINDOWS-ACCEPTANCE.md)。

## 平台

| 平台 | 角色 | 技术 |
|---|---|---|
| Windows 10/11 | 被控端 + 主控端 | WinUI 3 / Windows App SDK、.NET 10 |
| Linux（x64） | 被控端服务宿主 + 桌面宿主 | .NET 10 + systemd；IPC 走 Unix 域套接字；桌面宿主为 GTK3/WebKit2GTK + 共享 TypeScript 前端 |
| Android 12+ | 仅主控（M4） | .NET MAUI |
| Web | 主控/查看（M4） | TypeScript + WebCodecs + WebTransport |
| 服务器 | 信令 / 中转 / STUN/TURN / Web 托管（M3） | ASP.NET Core 10、QUIC |

## 实现语言现状

以仓库当前代码为准（2026-12-09）：

| 语言/工具链 | 是否使用 | 实际位置与职责 |
|---|---|---|
| C# / .NET 10 | 是 | `NyanDesk.Core`（设备身份、9 位设备码、服务器密钥策略/DPAPI 存储）、`NyanDesk.Kernel` / `NyanDesk.Kernel.Windows`（采集源、输入后端与可选驱动适配点）、`NyanDesk.Ipc`（命名管道/HMAC/ACL）、`NyanDesk.Service`（Windows 服务）、`NyanDesk.Desktop`（WinUI 3 壳、首页/设备/设置、托盘、单实例、协议激活）、测试项目 |
| C++20 / MSVC | 是（M2-1） | `src/native/NyanDesk.Capture`：DXGI 显示器枚举、单帧 BGRA 捕获、C ABI 导出与 `NyanDesk.CaptureProbe` CLI；Windows 真机验收通过，已编入桌面发布输出并接入首页预览与设置页诊断（见 [Windows 真机验收](docs/WINDOWS-ACCEPTANCE.md)） |
| TypeScript | 是（`web/`） | 共享 Web UI（TypeScript + Vite）：Linux 宿主内嵌与纯 Web 远程控制台共用同一份构建产物；通过统一传输接口访问后端 |
| 纯 C / MFC / ATL / C++/CLI | 否 | 未使用；Windows API 通过 C# P/Invoke 与 C++/Win32/COM 调用，UI 为 WinUI 3 而非 MFC |

`NyanDesk.Agent` 目前提供 `--describe` / `--probe-kernel`（`details` 输出逐源结构化原因）以及 Windows 真机验收探针 `--capture <dxgi|wgc> <索引> <bmp>`、`--input-probe`（不启动采集循环、不安装驱动）；`NyanDesk.SecureHelper` 仍为占位进程。

## 里程碑

按 Spec §0.3 执行：M0 规格与合规 → M1 骨架与设备码 → M2 采集编码 → M3 传输 → M4 Android/Web → M5+。

M1 交付范围：

- 仓库骨架与集中依赖管理（`Directory.Packages.props`）。
- `NyanDesk.Core`：Ed25519 设备身份、DPAPI 保护存储、9 位设备码、服务器密钥校验与 DPAPI 凭据存储。
- `NyanDesk.Ipc`：命名管道帧、HMAC 会话、ACL、设备身份与服务器登录消息。
- `NyanDesk.Service`：Windows 服务骨架、设备身份、服务器密钥登录状态。
- `NyanDesk.Agent` / `NyanDesk.SecureHelper`：M1 占位进程（`--describe` 输出状态；不由服务启动、不申请 uiAccess）。
- `NyanDesk.Desktop`：WinUI 3 壳、自定义标题栏、Mica、NavigationView、首页/设备/设置/关于、托盘、单实例、协议激活。
- `NyanDesk.Capture`（C++20/MSVC）：M2 原生采集库；DXGI 显示器枚举与单帧捕获探针。
- WiX v6 MSI 安装包：安装服务、桌面程序、协议注册与开始菜单快捷方式，支持标准卸载。
- CI：GitHub Actions 双平台矩阵——Windows 全解决方案（构建、测试、许可证门禁）与 Linux（构建、测试、真实 PostgreSQL 17 服务容器）见 `.github/workflows/ci.yml`；推送 `v*` 标签自动构建 Linux 服务/服务器包与 Windows MSI 并发布 Release，见 `.github/workflows/release.yml`。
- 最新发布：[v0.3.8-alpha-7f4cd5](https://github.com/xiaoluo2333/nyandesk/releases/tag/v0.3.8-alpha-7f4cd5)（MSI + Linux server/service）；人工验收项见 [Issues](https://github.com/xiaoluo2333/nyandesk/issues)。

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

自包含发布 + MSI（服务 + WinUI 3 桌面，win-x64；需要 WiX Toolset v6）：

```powershell
# 版本目录名必须与提交标题中的版本一致，例如 0.0.1-alpha-1a2b3c
pwsh ./build/win_build.ps1 -Version 0.0.1-alpha-m1-20261209 `
  -Dotnet C:\Users\luowe\.local\share\dotnet10\dotnet.exe
```

输出固定在版本化目录中，禁止直接写到 `dist_windows/` 根：

```text
dist_windows/<version>/
├─ service/
├─ desktop/
├─ installer/
│  └─ NyanDesk-<version>.msi
├─ build-provenance.json
└─ sha256sums.txt
```

`win_build.ps1` 先调用 `native_build.ps1 -SkipProbe` 构建原生采集库并检查产物（`NyanDesk.Capture.dll` 必须出现在桌面发布输出中），再发布托管项目；`build-provenance.json` 含 `schemaVersion: 1` 与 `gitDirty`（由 `git status --porcelain --untracked-files=no` 计算，正式产物必须为 `false`，构建前请保持工作树干净）。

安装（需要管理员）：

```powershell
msiexec /i ".\dist_windows\<version>\installer\NyanDesk-<version>.msi"
```

卸载（需要管理员）：

```powershell
msiexec /x ".\dist_windows\<version>\installer\NyanDesk-<version>.msi"
# 或：设置 > 应用 > NyanDesk > 卸载
```

MSI 安装到 `%ProgramFiles%\NyanDesk\desktop` 与 `%ProgramFiles%\NyanDesk\service`，注册 `NyanDesk` 服务（LocalSystem、自动启动）、`nyandesk://` / `xlrd://` 协议与开始菜单快捷方式。卸载默认保留 `%ProgramData%\NyanDesk`（设备身份与服务器密钥），彻底清除需手动删除该目录。

Linux（服务宿主、桌面宿主与共享库；WinUI 桌面壳不在 Linux 构建范围内）：

```bash
# 只构建/测试跨平台项目（不含 WinUI 与原生采集）
dotnet build NyanDesk.Linux.slnf -c Debug
dotnet test NyanDesk.Linux.slnf -c Debug

# 前端产物（宿主与服务端共用同一份 web/dist）
./build/web_build.sh --no-install

# 发布服务与桌面宿主到 dist_linux/<version>/{service,host}
# （--dev 允许脏工作区，provenance 标记 gitDirty=true）
DOTNET=$HOME/.dotnet/dotnet ./build/linux_build.sh --dev --version 0.0.1-alpha-<6位哈希>
```

产物目录结构（按版本目录隔离，禁止直接写到 `dist_linux/` 根）：

```text
dist_linux/<version>/
├─ service/                 NyanDesk.Service（自包含）
├─ host/                    NyanDesk.Shell.Linux（自包含）+ web/ 前端产物
├─ provenance.json
└─ sha256sums.txt
```

运行与诊断（普通用户即可，无需 root）：

```bash
export NYANDESK_DATA_DIR=$HOME/.local/share/nyandesk
./dist_linux/<version>/service/NyanDesk.Service --print-identity
./dist_linux/<version>/service/NyanDesk.Service --console      # 前台运行
./dist_linux/<version>/service/NyanDesk.Service --query-identity
./dist_linux/<version>/service/NyanDesk.Service --query-server-login
```

- 数据目录：root / systemd 为 `/var/lib/nyandesk`（0750，`secrets/` 0700）；普通用户为 `$XDG_DATA_HOME/nyandesk`；可用 `NYANDESK_DATA_DIR` 覆盖。
- IPC：Unix 域套接字，默认 `/run/nyandesk/*.sock` 或 `$XDG_RUNTIME_DIR/nyandesk/*.sock`；`NYANDESK_IPC_SOCKET` 可覆盖路径；`NYANDESK_IPC_GROUP=<组名>` 时套接字 0660、目录 0750，允许该组成员连接。
- 密钥保护：Windows 用 DPAPI；Linux 用 AES-256-GCM 加密文件 + `secrets/master.key`（0600）。
- systemd unit 模板：[build/systemd/nyandesk.service](build/systemd/nyandesk.service)，安装到 `/opt/nyandesk` 后 `systemctl enable --now nyandesk`。

服务端控制面与纯 Web 托管（Linux 原生）：

```bash
# 前端产物与 Linux 宿主共用同一份 web/dist
./build/web_build.sh --no-install
dotnet run --project src/NyanDesk.Server -- --urls http://127.0.0.1:5080
# 或发布到 dist_server/<version>/server（含 web/ 与 web-kernel/）
./build/server_build.sh --dev --version 0.0.1-alpha-<6位哈希>
```

- 首次启动生成 114 字符服务器密钥，以 AES-256-GCM 加密写入 `.xlkey`（0600）并只打印一次；主密钥在 `master.key`，并混入机器指纹绑定。
- 换机或丢失主密钥时执行 `NyanDesk.Server secret reset [--data-dir <路径>]`：删除 `.xlkey` 与旧版 `admin-key.json`，生成新密钥并仅打印一次。
- 自签证书（无域名私有连接）：`NyanDesk.Server cert generate [--hostname <主机名>]... [--ip <IP>]...` 生成自签 CA 与服务器证书（SAN 覆盖本机 IP、回环与可配置主机名，私钥 0600/受限 ACL，绝不打印私钥），并输出 CA 导出路径与下载路径 `/api/v1/certificate/ca`；`cert import` 支持 PEM/PFX（PFX 口令仅从环境变量或文件读取），`cert rotate` 轮换并归档旧证书，`cert show` 查看指纹，`cert export-ca` 导出 CA，`cert install-trust` 安装系统信任根。`--urls https://…` 加载 `<data>/certs` 并强制 TLS 1.3；缺少证书时启动失败并提示先生成。公开证书端点：`GET /api/v1/certificate`、`GET /api/v1/certificate/ca`。
- 证书双轨与 80/443：Web 设置页「证书与 TLS」支持自签（默认，私有链路用）、公开证书导入（IP 版/域名版）三选一，导入时真实校验 SAN 覆盖当前访问主机或 IP、证书链完整性与私钥配对，成功后热加载且失败保留原证书回滚；IP 版仅导入校验（Let's Encrypt 不签 IP），域名版 ACME 自动签发仅预留 `<data>/tls-settings.json` 的 `acme` 字段与文档（不实现、不引入依赖）。配置 443 时 443 为 Web 轨道、其他 HTTPS 监听继续使用自签证书作为私有轨道；80 端口策略默认「只跳转」（仅 301 到 HTTPS，不处理业务）或关闭。Web 设置页同时给出私有 CA 浏览器信任指引与 CA 下载。Windows WinUI 设置页「连接」标签页已同步同一组能力（证书类型三选一、公开证书导入校验与热加载、服务器证书指纹/SAN/链/有效期查看、导出 CA、安装信任根指引、80 端口策略），经服务 IPC 调用服务端控制端点 `GET /api/v1/tls`、`POST /api/v1/tls/import|mode|port80`（`X-NyanDesk-Server-Key` 鉴权 + 限流）。浏览器侧强制 HTTPS + WSS；Linux 宿主/Windows/Android 继续私有协议（详见 [证书双轨与私有 CA](docs/CERTIFICATES.md)）。
- 设置 `NYANDESK_POSTGRES=<连接串>` 切换到 PostgreSQL 17 存储（启动时自动迁移）；未设置时使用 `devices.json` 与 `audit.jsonl`。
- 端点：`GET /api/v1/health`、`POST /api/v1/devices/register`、`POST /api/v1/auth/server-key`、`GET /api/v1/certificate`、`GET /api/v1/certificate/ca`、`WebSocket /signal`、`WebSocket /data`（同会话密文直转）、`WebSocket /relay`（零知识中继，短时令牌 + 配额）、`GET /api/v1/web/tls`、`POST /api/v1/web/tls/import`、`POST /api/v1/web/tls/mode`、`POST /api/v1/web/tls/port80`（Web 会话 Cookie + `X-NyanDesk-Web: 1`）。契约与实现差异见 [控制面协议](docs/PROTOCOL-SLICE.md)。
- 纯 Web 控制台：`GET /app/` 托管与 Linux 宿主相同的 `web/dist`；`GET /api/v1/web/session`、`POST /api/v1/auth/web-login`、`POST /api/v1/auth/web-logout`、`GET /api/v1/devices` 使用 HttpOnly、SameSite=Strict、4 小时绝对过期 Cookie（5 次/分钟/IP，失败不区分设备名/密钥；无设备时接受兜底设备名 `xiaoluo114514QAQ`）。
- 浏览器代码包：`GET /api/v1/web/kernel/manifest.json` 返回按版本号命名的资源清单，资源位于 `/app/kernel/<version>/...`；纯 Web 进入时下载到 Cache API 并在刷新后由 Service Worker 从缓存加载内核，版本升级自动失效重下。Linux 宿主不加载该代码包。
- Web 会话链路：浏览器用一次性内存身份调用 `POST /api/v1/web/sessions` 创建会话（响应附带主机公钥与碰撞计数，浏览器按 9 位设备码校验并钉扎主机身份），通过 `WS /signal` 完成 HELLO/PING/PONG 与 `session.request / accept / answer / reject / hangup / candidate` 信令状态机；先尝试 WebRTC data channel P2P 直连，直连不可用或超时后回落到 `WS /relay` 零知识中继，中继只转发双向 ND-HS/2 AES-256-GCM 密文，握手与加解密均在浏览器内完成；挂断通过 `POST /api/v1/sessions/{id}/close` 撤销会话令牌。Linux 宿主不参与该链路，继续只走 .NET 内核。
- 隐藏管理后台：服务端每次启动生成随机入口 `/admin/safe-{code}`，安全码只写入服务端日志（`Admin console entry: ...`），主界面任何页面都不提供入口；登录密码复用服务器密钥。提供已认证设备列表、服务器密钥重置（旧密钥与 Web 会话立即失效）、纯查询式审计日志（按 kind/device/session 过滤），以及独立的「服务器日志」页面：读取 `<data>/server.log` 日志文件并由 WebSocket 实时推送（页面离开/暂停即关闭连接，恢复后补拉，落后过多自动刷新）。Linux 桌面壳在代码层禁止访问：宿主不提供 `/admin` 路由并返回 403、禁止打开后台链接，WebView 带 `NyanDeskHost` 标识，服务端对带该标识的请求直接 403；Linux 产物不包含管理后台静态文件。
- Web UI 采用浅色工作台风格（`#F2F3F5` 背景、白色圆角主面板、蓝色强调色、左侧设备区 + 导航、顶部状态徽标 + 标题、内容区最大宽度 960 px 居中）；设备首页为壁纸预览与下方独立控制区，设置内集中连接/日志/诊断标签页，详见 [界面信息架构](docs/UI-INFORMATION-ARCHITECTURE.md)。Linux 宿主与纯 Web 共用同一份 `web/dist`，样式改动两边同时生效。

Linux 桌面宿主（.NET + GTK3/WebKit2GTK，不使用 Electron；需先启动本地服务）：

```bash
# 运行系统依赖：libgtk-3-0、libwebkit2gtk-4.1-0（Debian/Ubuntu）
# 开发运行
dotnet run --project src/NyanDesk.Shell.Linux
# 发布版
./dist_linux/<version>/host/NyanDesk.Shell.Linux --no-window --print-url   # 仅回环 Web UI
./dist_linux/<version>/host/NyanDesk.Shell.Linux                          # 原生 WebKitGTK 窗口
```

- 宿主在 `127.0.0.1` 随机端口启动 Kestrel，只提供打包的 `web/` 前端并注入一次性 bootstrap 令牌；桥接 API 复用 `NyanDesk.Core` / `NyanDesk.Ipc` / `NyanDesk.Client`，不读取私钥，服务器密钥只交给本地服务。设置内日志标签页通过 `GET /host/api/logs` 读取 `<data>/host.log`（4 MB 轮转），不依赖 IPC 推送；`--debug` 将宿主日志等级降到 ALL（含 Debug/Trace）。
- 设置页「连接」标签页的「证书与 TLS」卡片通过 `/host/api/certificate*` 提供生成（本地证书包）、导入（PEM/PFX，PFX 口令不落日志不保存）、查看指纹（真实 TLS 探测并展示服务器/CA 指纹）、导出 CA、安装系统信任根（Linux `update-ca-certificates`/`trust anchor`，失败给出可复制命令；Windows Root 证书存储路径已在 Windows 真机验收通过：先尝试 LocalMachine，被拒回退 CurrentUser 并以存储枚举确认，见 [Windows 真机验收](docs/WINDOWS-ACCEPTANCE.md)）。宿主健康检查与探测使用 `TlsTrustContext` 信任已导入私有 CA 并保持主机名校验，不关闭证书校验；旧 CA 场景给出轮换提示与指纹对照。
- 前端与纯 Web 版共用同一份 `web/dist`，通过 `web/src/api/transport.ts` 的统一传输接口选择适配器：Linux 宿主走本地桥接，纯 Web 走同源 HTTP。主界面包不包含远程内核逻辑；纯 Web 版进入时先按版本下载/缓存“代码包”（`web/src/kernel/webKernel.ts`，Cache API，版本变化自动失效），Linux 版跳过该步骤。
- 会话连接路径固定为「直连优先、中继兜底」：纯 Web 的浏览器内核（`web/src/kernel/browser/`，构建为 `web-kernel/kernel.js`）在浏览器本地执行 `/signal` 信令、WebRTC data channel 直连、`/relay` 零知识中继与 ND-HS/2 端到端加解密；中继只转发密文不解密。Linux 继续由 .NET 宿主调用内核（Linux 宿主不加载 Web 内核）。云端只承担发现/信令与中继兜底，不承载业务逻辑。
- 界面文案只保留字段标签、操作提示与空状态；纯 Web 的远程会话面板保留一条真机双端人工验收提示（真实 NAT 穿透与画面质量），功能保持启用。

原生采集（M2，需要 Visual Studio C++ 工具链与 CMake）：

```powershell
pwsh ./build/native_build.ps1
./artifacts/native/NyanDesk.Capture/Release/NyanDesk.CaptureProbe.exe --list
./artifacts/native/NyanDesk.Capture/Release/NyanDesk.CaptureProbe.exe --capture 0 frame.bmp
```

### 采集源 / 输入后端抽象与无显示器降级

- 采集源统一为可插拔 `ICaptureSource`（位置、分辨率枚举、帧输出、显式失败原因）：DXGI 桌面复制、Windows.Graphics.Capture、可选虚拟显示器适配、Headless 合成器；输入注入统一为可插拔 `IInputInjectionBackend`（SendInput、可选虚拟 HID 驱动、未来特权服务）。上层只依赖接口，不感知具体实现。
- 启动时按顺序探测并选择可用采集源；探测异常转换为 `initialization_failed` 等显式原因，不向 UI 抛出裸异常。无显示器时界面如实显示「无显示器，仅画面」（使用软件 Headless 合成器）或「无可用画面」及原因；设置 → 诊断提供「采集与输入」卡片列出全部采集源、输入后端与失败原因。可用 `NYANDESK_HEADLESS=off` 关闭软件合成回退以查看「无可用画面」状态。
- 主安装包继续零内核驱动：仅预留可选驱动适配点（`IOptionalDriverAdapter` / `IVirtualDisplayDriverAdapter` / `IVirtualInputDriverAdapter`），驱动一律作为可选组件由用户自行安装；只接入 MIT/BSD/Apache-2.0 等宽松许可组件，GPL/AGPL（如 Sunshine）仅参考思路，不复制代码。
- Windows 侧实现（DXGI 桌面复制 / Windows.Graphics.Capture / SendInput / 驱动适配）已编入 `NyanDesk.Kernel.Windows`，并在 Windows 真机验收通过：DXGI/WGC 首帧 2560×1600 与显示器枚举一致、SendInput 可逆注入通过，设置页诊断与采集源标签标注「Windows 已验证」（失败时显示结构化原因并保留功能），见 [Windows 真机验收](docs/WINDOWS-ACCEPTANCE.md)。
- 无显示器解决方式：硬件可使用 HDMI/DP 假负载（dummy plug / 欺骗器）；Windows 可配合 EDID 覆盖维持输出；Linux 可使用 `vkms` 内核模块或 headless 合成器 / 合成输出；涉及第三方驱动的方案均由用户自行安装并遵守其许可，不随本安装包分发。

服务诊断（无需管理员）：

```powershell
./dist_windows/<version>/service/NyanDesk.Service.exe --print-identity --data-dir <临时目录>
./dist_windows/<version>/service/NyanDesk.Service.exe --query-identity        # 查询正在运行的服务
./dist_windows/<version>/service/NyanDesk.Service.exe --query-server-login    # 服务器登录状态（仅掩码/指纹）
./dist_windows/<version>/service/NyanDesk.Service.exe --console --data-dir <临时目录>
```

桌面调试：`NyanDesk.Desktop.exe --debug` 显示 Debug 徽标与调试页；`--background` 以 `WS_EX_NOACTIVATE` 后台显示（不抢焦点、不置顶、保留任务栏图标）；`--debugcli [page=settings|logs|diagnostics] [snapshot=<png>] [log=<count>]` 强制日志等级 ALL 并启用自检输出。协议激活 `nyandesk://` 只唤起并聚焦应用。首次启动的桌面实例会转发给已运行实例并退出。首页使用服务器地址 + 服务器密钥登录；设备码仍用于远程连接定位。设置页「外观」提供浅色 / 深色 / 跟随系统三选一，使用 WinUI 原生 `RequestedTheme`（`ElementTheme.Default` 跟随系统并实时响应系统主题变化），默认浅色；选择持久化到 `%LOCALAPPDATA%\NyanDesk\appearance.txt` 并在启动时应用；浅色基线复用已完成 WinUI 桌面皮肤的令牌、控件模板与字体资源。

## 文档

- [M0 冻结记录](docs/adr/0000-m0-freeze-record.md)
- [许可证与依赖 allowlist](docs/adr/0001-license-and-dependency-allowlist.md)
- [UI 基准](docs/adr/0002-ui-baseline.md)
- [设备码与设备身份](docs/adr/0003-device-code-and-identity.md)
- [本地 IPC](docs/adr/0004-local-ipc.md)
- [移除二维码/设备绑定与服务器密钥登录](docs/adr/0005-remove-qr-pairing-server-key-login.md)
- [M2 采集与编码计划](docs/M2-PLAN.md)
- [架构摘要](docs/ARCHITECTURE-SUMMARY.md)
- [界面信息架构](docs/UI-INFORMATION-ARCHITECTURE.md)
- [自签证书体系](docs/CERTIFICATES.md)
- [Linux 平台适配计划](docs/LINUX-PLATFORM-PLAN.md)
- [控制面协议切片（nd/1）](docs/PROTOCOL-SLICE.md)
- [M1 验收记录](docs/M1-ACCEPTANCE.md)
- [Windows 真机验收](docs/WINDOWS-ACCEPTANCE.md)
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

- 端到端加密、零知识中转（M3 起）；M1 仅本地设备身份、服务器密钥凭据与 IPC。
- 设备私钥与服务器密钥使用 DPAPI 保护；不写入日志、不提交仓库；IPC 只返回服务器密钥掩码与指纹。
- 默认无遥测、无云依赖、无第三方分析。

## 调试

- `NyanDesk.Desktop.exe --debug`：显示 Debug 设置页（M1 起仅占位，Spec §7.8）。
- `--debugcli --help`：调试 CLI（开发中）。
- 调试日志默认不回传；不得在日志中记录密钥、验证码、令牌或屏幕内容。

