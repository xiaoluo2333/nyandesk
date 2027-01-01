# NyanDesk 架构摘要

> 来源：`README.md`、`spec_agent/NyanDesk-SPEC.md`（v2.2）的目录与 §0.3，以及仓库当前代码。
> 整理时间：2026-12-14。详细规格以 Spec 为准，本文只做速查；改动架构时先改 Spec，再改本文。

## 1. 产品与里程碑

自托管、端到端加密、零内核驱动、低延迟的远程桌面 / 游戏串流系统。被控端以 Windows 为主，主控端覆盖 Windows、Android、Web。

按 Spec §0.3 的里程碑顺序执行（不得跳级）：

| 里程碑 | 交付物 | 退出条件 |
|---|---|---|
| M0 | 规格冻结、许可证清单、威胁模型、UI 方案 | 依赖 allowlist 通过 |
| M1 | 仓库骨架、WinUI 3 壳、服务安装、9 位设备码、服务器密钥登录 | 干净 Windows 安装后可启动、显示设备码、无 Win32 标题栏 |
| M2 | DXGI/WGC/GDI 采集、Media Foundation 编码、本地预览 | 1080p60 本机预览稳定、ACCESS_LOST 可恢复 |
| M3 | QUIC 传输、信令、P2P/中继、E2EE 数据面、键鼠输入 | 跨 NAT 可连、中继零知识 |
| M4 | Android / Web 主控 | 两端可连接并操作 Windows |
| M5 | UAC/锁屏、文件、剪贴板、音频 | 安全桌面可见可控 |
| M6 | 游戏模式、高刷、HDR、自适应码率 | 达到 §19 预算 |
| M7 | 安全审计、模糊测试、签名、SBOM | 无高危漏洞、安装包签名 |
| M8 | P1/P2 能力 | 按功能表验收 |

## 2. 进程与信任边界

| 进程 | Windows 形态 | Linux 形态（本次适配目标） | 职责 |
|---|---|---|---|
| Desktop | WinUI 3，Medium IL | 独立桌面壳（TBD，见 §5） | 唯一人机界面；不监听端口、不提权、不存明文私钥 |
| Service | Windows 服务，LocalSystem，Session 0 | systemd 系统服务，专用系统用户 `nyandesk` | 设备身份、登录状态、IPC 服务端；后续承载会话/传输编排 |
| Agent | 用户会话，Medium IL，`uiAccess=true` | 暂未适配（Linux 采集方案未定） | 采集、编码、输入注入 |
| SecureHelper | SYSTEM + `uiAccess` | 不存在对应机制 | 仅安全桌面采集/输入 |
| Server | ASP.NET Core 控制面 + C++ Edge | 同左（Linux 原生部署为主） | API、信令、中继、Web 托管 |
| Android / Web | MAUI / TS | — | 仅主控 |

统一约束：端到端加密、中继零知识、默认无遥测、零内核驱动、不引入 GPL/AGPL。

## 3. 现有代码结构（2026-12-14）

| 项目 | TFM | 跨平台 | 说明 |
|---|---|---|---|
| `NyanDesk.Core` | net10.0 | 是 | Ed25519 设备身份、9 位设备码、服务器 URL/密钥策略、登录状态序列化与存储抽象、自签证书生成/导入、私有 CA 信任库、TLS 信任上下文与系统信任根安装 |
| `NyanDesk.Kernel` | net10.0 | 是 | 采集源/输入后端抽象与按序选择、无显示器降级（Headless 合成器）、可选驱动适配点与许可证策略 |
| `NyanDesk.Kernel.Windows` | net10.0-windows10.0.19041.0 | 否（Windows，已真机验收） | DXGI 桌面复制（原生库桥接）、Windows.Graphics.Capture、SendInput 后端与 Windows 组合根 |
| `NyanDesk.Protocol` | net10.0 | 是 | nd/1 帧头、控制消息、错误码、Ed25519 请求签名 |
| `NyanDesk.Ipc` | net10.0 | 是 | 帧格式、HMAC 握手、消息编解码、命名管道（Windows）/ Unix 域套接字（Linux） |
| `NyanDesk.Client` | net10.0 | 是 | 控制面客户端：签名请求、服务器密钥登录、信令 WebSocket |
| `NyanDesk.Server` | net10.0 | 是 | ASP.NET Core 控制面：health、设备注册、服务器密钥登录、`/signal` |
| `NyanDesk.Service` | net10.0;net10.0-windows | 是 | 服务宿主、数据目录、IPC 服务端、诊断 CLI |
| `NyanDesk.Shell.Linux` | net10.0 | 是（GTK3/WebKit2GTK + Web 前端） | Linux 桌面宿主：回环 Kestrel 桥接 + 原生 WebView，复用 Core/IPC/Client |
| `NyanDesk.Desktop` | net10.0-windows10.0.19041.0 | 否（WinUI 3） | 壳、导航、托盘、单实例、协议激活 |
| `NyanDesk.Agent` / `SecureHelper` | net10.0-windows10.0.19041.0 / net10.0-windows | 占位 | Agent 提供内核探测输出（`--describe` / `--probe-kernel [details]`）与真机验收探针（`--capture <dxgi|wgc> <索引> <bmp>`、`--input-probe`），SecureHelper 仅 `--describe` |
| `NyanDesk.Capture` | C++20 / MSVC | 否 | DXGI 枚举、单帧捕获、C ABI 导出与 `NyanDesk.CaptureProbe` 探针；Windows 真机验收通过并编入桌面发布输出 |

测试：`NyanDesk.Core.Tests`（119）、`NyanDesk.Kernel.Tests`（12）、`NyanDesk.Ipc.Tests`（32）、`NyanDesk.Protocol.Tests`（55）、`NyanDesk.Client.Tests`（7）、`NyanDesk.Server.Tests`（67）、`NyanDesk.Integration.Tests`（9，真实 HTTP/WebSocket/HTTPS）、`NyanDesk.Service.Tests`（15）、`NyanDesk.Shell.Tests`（26），合计 342；前端 `vitest` 61 项。

协议/安全基线（M1 已实现的部分）：设备私钥、服务器密钥均落盘加密；IPC 只返回密钥掩码与指纹；命名管道 ACL 限制本机用户；帧级 HMAC-SHA256。

## 4. 平台适配层（Windows / Linux 共用核心，不分叉）

原则：**领域逻辑不出现 `#if WINDOWS`**；平台差异收敛到少量适配接口，按操作系统在组合根（Service/壳的入口）选择实现。

| 关注点 | 接口/边界 | Windows 实现 | Linux 实现 |
|---|---|---|---|
| 密钥保护 | `IDeviceIdentityStore` / `IServerLoginStateStore` + `IEncryptionKeyProvider` | DPAPI（`Dpapi*Store`） | AES-256-GCM 文件 + 主密钥文件（`Encrypted*Store`、`FileMasterKeyProvider`，0600/0700） |
| 存储选择 | `SecretStoreFactory` | DPAPI | 加密文件 |
| 私有 CA 与 TLS 信任 | `CertificateGenerator` / `ClientCertificateStore` / `TlsTrustContext` | 共用 Core；Root 存储通过 crypt32 `CertAddCertificateContextToStore`（Windows 已验证：LocalMachine 被拒回退 CurrentUser 并以枚举确认） | 共用 Core；系统信任根走 `/usr/local/share/ca-certificates` + `update-ca-certificates`（回退 `trust anchor`） |
| 本地 IPC | `IpcServerEndpoint` + 传输实现 | 命名管道 + ACL + `GetImpersonationUserName` | Unix 域套接字 + 文件权限 + `SO_PEERCRED` |
| 服务宿主 | `IHost` 生命周期 | `AddWindowsService()` | 控制台宿主 + systemd unit（`Type=simple`） |
| 数据目录 | 路径布局类型 | `%ProgramData%\NyanDesk` | `/var/lib/nyandesk`（服务）/ `$XDG_DATA_HOME/nyandesk`（用户态） |
| 运行时目录 | IPC 套接字路径 | 管道名 | `/run/nyandesk/*.sock`，回退 `$XDG_RUNTIME_DIR` |
| 托盘/桌面壳 | 壳层自身 | WinUI 3 + H.NotifyIcon | GTK3 + WebKit2GTK + 共享 `web/dist`（`NyanDesk.Shell.Linux`，见 ADR-0006） |
| 屏幕采集 | `ICaptureSource`（统一位置/分辨率/帧/失败原因） | DXGI 桌面复制（原生 C ABI 桥接）、Windows.Graphics.Capture（均已真机验收） | 平台专用实现未接入；启动探测返回明确原因并按序降级到可选虚拟显示器适配 / Headless 合成器 |
| 输入注入 | `IInputInjectionBackend` | SendInput（已真机验收） | 占位后端返回平台不支持原因；接口可替换为驱动/特权服务后端 |
| 可选驱动适配 | `IOptionalDriverAdapter` / `IVirtualDisplayDriverAdapter` / `IVirtualInputDriverAdapter` | 虚拟显示 / 虚拟输入适配点（不随安装包分发，用户自行安装） | 同左；未安装时返回 `driver_not_installed` 及可选组件说明 |

### 采集源 / 输入后端预留与无显示器降级（2027-01-01）

- `NyanDesk.Kernel`：`ICaptureSource` 统一输出 `DisplayDescriptor`（索引、输出名、适配器、宽高、坐标、主屏、是否虚拟）与 `CapturedFrame`（BGRA8、stride、像素、时间），失败一律返回 `CaptureFailureReason`（`no_displays` / `platform_unsupported` / `driver_not_installed` / `component_unavailable` / `initialization_failed` 等），不向调用方抛出裸异常。
- 启动时按顺序探测：DXGI 桌面复制 → Windows.Graphics.Capture → 可选虚拟显示器 → Headless 合成器；`CaptureSourceSelector` 记录所有探测结果与拒绝原因，上层只消费 `CaptureSelection`。无物理显示器但有 Headless 合成器时状态为 `headless_frames`（UI 文案「无显示器，仅画面」+ 原因）；没有任何可用画面源时为 `no_frames`（「无可用画面」+ 全部源原因）；`NYANDESK_HEADLESS=off` 可禁用软件合成回退。
- `IInputInjectionBackend`：SendInput、可选虚拟 HID 驱动、未来特权服务三个实现按序探测，接口不变即可替换；`AdapterInputBackend` 作为薄适配层接入未来后端。
- 驱动适配点只提供接口与探测：`DriverPolicy.BundledInInstaller=false`、`RequiresUserInstall=true`；主安装包不包含任何内核驱动，宽松许可可接，GPL/AGPL（Sunshine 等）只参考思路不复制代码。Windows 专属实现（DXGI/WGC/SendInput）已在 Windows 真机验收通过，UI 标注「Windows 已验证」（失败时保留功能并显示结构化失败原因），见 [Windows 真机验收](WINDOWS-ACCEPTANCE.md)。
- 无显示器硬件/系统解决方式：HDMI/DP 假负载（dummy plug）、Windows EDID 覆盖、Linux `vkms` 或 headless 合成器 / 合成输出；第三方驱动均由用户自行安装。
- Linux 宿主 `HostBridge` 在启动时探测并将 `capture` 状态写入 `/host/api/status`（含采集源列表、输入后端、驱动适配、`windowsVerificationPending`），设置 → 诊断「采集与输入」卡片与首页预览卡显示降级文案和原因；Linux 端不新增 UI 代码，界面全部来自共享 `web/dist`。

### Windows 真机验收与 WinUI 设置页同步（2027-01-01）

- Windows 真机验收（Win11 / .NET 10.0.404 / Windows App SDK 2.7.0 / 2560×1600@150%）全部通过：WinUI 后台启动（`WS_EX_NOACTIVATE`、非置顶、任务栏图标正常）；服务端 CLI 生成自签 CA 与服务端证书；设置页导入 CA 并安装 Root（LocalMachine 被拒回退 CurrentUser，存储枚举与 certutil 确认指纹）；IP 直连 8443 私有 CA 的 TLS 校验通过；DXGI 与 Windows.Graphics.Capture 首帧均为 2560×1600 且显示器枚举一致；SendInput 可逆注入通过；公开证书导入校验（错私钥、域名版用 IP 访问均被拒绝，合法链热加载成功）；80 端口策略切换持久化；日志标签页读文件且 debugcli 强制 ALL。详见 [Windows 真机验收](WINDOWS-ACCEPTANCE.md)。
- Web/Desktop 共享控制端点：`TlsControlEndpoints` 新增 `GET /api/v1/tls`、`POST /api/v1/tls/import|mode|port80`（`X-NyanDesk-Server-Key` 鉴权与限流），IPC 新增 `ServerTls` 请求/响应，服务端 `ServiceServerTlsClient` 使用已保存的服务器密钥调用；WinUI 设置页通过同一链路完成证书类型三选一、公开证书导入校验与热加载、指纹/SAN/链查看、导出 CA 与 80 端口策略。
- WinUI 设置页与主窗口皮肤：从已完成桌面分支找回并复用浅色皮肤资源（`App.xaml` 调色板令牌 `BgBrush/SurfaceBrush/LineBrush/TextBrush/AccentBrush` 等、`FieldTextBoxStyle`/`FieldPasswordBoxStyle`/`NyanButtonStyle` 控件模板、`UiFontFamily`/`MonoFontFamily`），以同名 `ThemeDictionaries` 提供深色令牌；主窗口恢复 204 px 白色侧栏 + 48 px 标题栏 + 画布布局。外观三选一（浅色/深色/跟随系统）使用 WinUI 原生 `RequestedTheme`，默认浅色并持久化到 `%LOCALAPPDATA%\NyanDesk\appearance.txt`；`ElementTheme.Default` 跟随系统主题并实时响应系统切换。
- 构建脚本：`native_build.ps1` 增加 `-SkipProbe` 与原生库存在/大小校验；`win_build.ps1` 先构建原生再发布托管项目，校验 `NyanDesk.Capture.dll` 在桌面发布输出中，provenance 增加 `schemaVersion: 1` 与 `gitDirty`（`git status --porcelain --untracked-files=no`）。

### 加密核对结论（2027-01-01，本片只核对不改结构）

按“认证层最强、连接层高性能但不降强度”核对现有实现；未改动任何加密模块（线格式、密钥存储、握手流程保持不变）。

| 项 | 设想 | 现状 | 结论 |
|---|---|---|---|
| 请求签名 | Ed25519、±120s 防重放、私钥不出设备 | `DeviceRequestSignature` 绑定方法/路径/时间戳/请求体 SHA-256；`ServerOptions.ClockSkew` 与 `DefaultClockSkew` 均为 2 分钟；设备私钥仅在本地 `DeviceIdentity` 使用，IPC 只返回公钥/设备码/指纹 | 一致 |
| 握手 | ND-HS/2 + 六位 SAS 人工比对 | `NdHs2Handshake`：X25519 + Ed25519 签名 + HKDF-SHA256 + transcript-bound Finished MAC；SAS 取 HKDF 8 字节 mod 10^6；浏览器内核 `ndhs2.ts` 同构并显示 SAS | 一致（SAS 人工比对属 UI 提示，不做强制阻断） |
| Argon2id | 认证层使用 Argon2id | `Argon2id` 用于 `.xlkey` 文件密钥派生（m=32 MiB, t=3, p=1）；登录/管理端 `AdminKeyStore.VerifyAsync` 对解密后的内存明文做常量时间比较，`DeviceEndpoints` 注释“Always run the Argon2id comparison”与实际不符；`Argon2idHasher`（m=64 MiB）除盐生成外未被调用 | 不一致，见最小修法 |
| 数据面套件 | 自适应：AES-NI → AES-256-GCM，否则 ChaCha20-Poly1305，均 256 位 | `.NET SecureChannel` 与浏览器 `SecureChannel` 均固定 AES-256-GCM（32 字节密钥、16 字节标签、4 字节 salt + 64 位序号 nonce、1024 重放窗口、双阶段重密钥宽限），无 ChaCha20-Poly1305 回退，ND-HS/2 ClientHello/ServerHello 中 4 字节保留字段为 0，无套件协商 | 不一致，见最小修法；未削减强度（参数均为 256 位） |

最小修法建议（不改现有结构、保持线格式/存储兼容，改动前先补互通测试并准备回滚）：

1. **Argon2id 登录校验**：不改 `.xlkey` 格式。启动解密服务器密钥后，用进程随机盐预计算 `expected = Argon2id(serverKey, salt)` 存内存；每次 `VerifyAsync(candidate)` 计算 `Argon2id(candidate, salt)` 并常量时间比较（受现有 5 次/5 分钟限流约束，必要时用可校准参数或先做长度/常量时间预检）。若出于延迟考虑保留明文常量时间比较，则修正 `DeviceEndpoints` 注释并标记 `Argon2idHasher` 仅作 KDF 工具，避免实现与注释不一致；回滚只需恢复 `VerifyAsync` 原逻辑。
2. **数据面套件协商**：利用 ND-HS/2 握手消息中已存在的 4 字节保留字段（当前恒 0）作为向后兼容的套件位图：默认 `0` 表示沿用 AES-256-GCM，旧端与新端互通不变；新端在字段中声明 ChaCha20-Poly1305 能力，双方取交集决定套件。`SecureChannel` 仅把 AEAD 原语抽成内部 `IAead`（AES-GCM / ChaCha20-Poly1305 均 256 位密钥、16 字节标签），帧格式、nonce 布局、密钥派生与重密钥流程不变；浏览器端 WebCrypto 继续优先 AES-256-GCM（现代平台硬件加速），仅在检测不到 AES 能力时用宽松许可的 `@noble/ciphers`（MIT）增量补充 ChaCha20-Poly1305。性能优化仍只放在编码、帧大小与拥塞控制，不改加密参数。回滚可移除套件位并回到固定 AES-256-GCM，旧帧/旧密钥文件无需迁移。
3. 其余核对项无需改动：重放窗口 1024、重密钥（2^32 包 / 10 分钟 + 旧密钥 2 秒/64 帧宽限）、TLS 1.3 与私有 CA 校验、`.xlkey` XChaCha20-Poly1305 + Argon2id KDF 均保持现状。

### Web 公开证书双轨与 80/443 分层（2027-01-01）

- 双轨：私有链路（Linux 宿主/Windows/Android）默认继续使用 `<data>/certs` 自签私有 CA 证书与 nd/1 私有协议；Web 浏览器控制台在 `web/` 设置页三选一：`self_signed`（默认，私有链路用）、`public_ip`（公开证书导入 IP 版）、`public_domain`（公开证书导入域名版）。配置 443 时 443 监听为 Web 轨道，其他 HTTPS 监听固定 Private 自签轨道；无 443 时单监听使用当前生效轨道并可热切换。
- 校验与热加载：`PublicCertificateValidator` 检查私钥与叶子证书配对、有效期、`serverAuth` EKU、证书链完整性（系统信任根或随包根 CA，缺中间证书明确拒绝）与 SAN 覆盖当前访问主机名/IP（错误示例「证书只覆盖 a.example.com，当前用 1.2.3.4 访问」）；`ServerTlsManager` 通过 Kestrel `OnAuthenticate` + `SslStreamCertificateContext` 热替换证书无需重启，校验/保存/激活失败时回滚文件、设置与内存引用并保留原证书继续服务。
- IP 版公开证书只做导入校验（Let's Encrypt 不签 IP）；域名版 ACME 自动签发仅在 `<data>/tls-settings.json` 预留 `acme` 配置字段（`enabled=false` 强制、`email/domains/directoryUrl/challenge`）与文档说明，不实现、不引入新依赖。
- 80/443 与 WSS：浏览器侧强制 HTTPS + WSS（非回环明文 HTTP 浏览器路径返回 400 `https_required`，浏览器内核拒绝非 loopback `http://`/`ws://`，HTTPS 响应 HSTS）；80 端口默认「只跳转」仅返回 301 到同主机 HTTPS 同路径且不进入业务管道，策略「关闭」时不监听 80（运行中关闭立即停止响应）。设置页提供私有 CA 浏览器信任指引（CA 指纹/下载/手动信任一次）。
- 接口：`GET /api/v1/web/tls`、`POST /api/v1/web/tls/import`、`POST /api/v1/web/tls/mode`、`POST /api/v1/web/tls/port80`（Web Cookie + `X-NyanDesk-Web: 1`）；`GET /api/v1/certificate` 反映当前生效服务器证书，`/api/v1/certificate/ca` 保持私有 CA 下载。未改动线格式、密钥存储与握手流程。

### 自签证书与私有 CA（2026-12-31）

- `NyanDesk.Core.Certificates`：自签 CA（RSA-3072/10 年）与服务器证书（RSA-2048/90 天，SAN 覆盖回环、本机 IP、主机名与自定义主机名/IP）；PEM/PFX 导入、私钥/目录 0600/0700（Windows 受限 DACL）、原子落盘。
- 服务端：`NyanDesk.Server cert generate/rotate/import/show/export-ca/install-trust`；`https://` 监听自动加载 `<data>/certs` 并仅允许 TLS 1.3，缺证书启动失败并提示先生成；公开端点 `GET /api/v1/certificate` 与 `GET /api/v1/certificate/ca`（仅公开信息与 CA，不含私钥）；轮换归档到 `certs/archive/<时间戳>/`。
- 客户端：Linux 宿主桥接 `/host/api/certificate*` 提供生成/导入/查看指纹/导出 CA/安装信任根；Windows 设置页直接复用 `ClientCertificateStore` 与 `SystemTrustInstaller`（Root 路径已在 Windows 真机验收通过：LocalMachine 被拒回退 CurrentUser 并以存储枚举确认）；PFX 口令只在请求内使用，不落盘、不写日志。
- .NET TLS：`TlsTrustContext` 在保留系统校验与主机名匹配的前提下，用 `X509ChainTrustMode.CustomRootTrust` 信任已导入私有 CA；HTTP 与 WebSocket（`/signal`、`/data`、`/relay`）及宿主健康检查/证书探测统一使用，不提供关闭校验路径；旧 CA 场景返回含服务器/CA 指纹的轮换提示。
- 系统信任根：Linux 无权限或命令失败返回 `requiresElevation` 与可复制命令；Windows 先尝试 `LocalMachine\Root`，失败回退 `CurrentUser\Root` 并提示提权，均失败返回 `certutil` 命令。详见 [自签证书体系](CERTIFICATES.md)。

### 共享 Web 前端与传输边界（2026-12-21）

- 纯 Web 版与 Linux 版使用完全相同的 `web/dist` 构建产物，不维护第二套页面。
- 前端只通过 `web/src/api/transport.ts` 的 `NyanDeskTransport` 访问后端；页面与组件不直接调用 `fetch`。
  - Linux 宿主适配器 `createHostTransport()`：调用回环 Kestrel 桥接 `/host/api/*`，由 .NET 宿主复用 Core/IPC/Client 调用本地服务与 Windows 内核代码。
  - 纯 Web 适配器 `createRemoteTransport()`：同源调用 `/api/v1/*`，由浏览器直接连接远程后端。
- 前端不包含“远程内核”逻辑；纯 Web 版进入时由 `web/src/kernel/webKernel.ts` 提示下载“代码包”（网页语言实现的内核资源），使用按版本命名的 Cache Storage 缓存，下载完成后进度归零并自动刷新；刷新后直接复用缓存，版本升级时旧缓存失效并重新下载。Linux 宿主 `requiresWebKernel=false`，跳过该步骤。
- 连接路径在 `NyanDeskTransport.connectionPlan` 中统一表达为「直连优先、中继兜底」：先尝试 P2P 直连，只有打洞/直连失败才回落到中继；中继保持零知识、只转发密文不解密。纯 Web 版在浏览器本地运行缓存内核（`web/src/kernel/browser/` → `web-kernel/kernel.js`）：`/signal` HELLO/PING/PONG 与 `session.request/accept/answer/reject/hangup/candidate` 状态机、WebRTC data channel 直连优先、`/relay` 零知识中继兜底、ND-HS/2 握手与 AES-256-GCM 加解密均在浏览器内完成，主机公钥按 9 位设备码校验后钉扎；Linux 版由 .NET 宿主调用 Windows 内核，同样优先直连，且不得加载 Web 内核。云端只做发现/信令与中继兜底，不承担业务逻辑。
- `NyanDesk.Server` 托管同一份 `web/dist` 到 `/app/`，并提供 `/api/v1/web/session`、`/api/v1/auth/web-login|web-logout`、`/api/v1/devices`、`/api/v1/web/sessions`、`/api/v1/web/signal-token`、`/api/v1/sessions/{id}/close`、`/api/v1/web/kernel/manifest.json` 与 `/app/kernel/<version>/...` 版本化内核资源；Web 会话 Cookie 为 HttpOnly/SameSite=Strict、4 小时绝对过期，登录按 IP 5 次/5 分钟限流，无设备时接受兜底设备名 `xiaoluo114514QAQ`。
- 纯 Web 下载的代码包包含 `web-kernel/kernel.js` 与 `kernel.json`；刷新后 Service Worker 从 Cache Storage 提供内核模块，不重复访问服务器；`NyanDesk.Server` 发布产物包含 `web/`、`web/admin/` 与 `web-kernel/`，Linux 宿主产物仅包含 `web/`（并排除 `admin/`）。
- 隐藏管理后台入口 `/admin/safe-{code}` 每次启动随机生成且只写服务端日志，登录复用服务器密钥；提供设备列表、密钥重置、纯查询审计日志，以及独立的服务器日志页（读取 `<data>/server.log` 并通过 WebSocket 实时推送、支持暂停/恢复与落后自动刷新）。Linux 宿主在代码层禁止访问：HostBridge 拒绝 `/admin*` 与后台外链、WebView UA 带 `NyanDeskHost`，服务端对宿主请求直接 403。
- 共享前端与管理后台采用浅色工作台视觉（浅灰背景 + 白色圆角主面板 + 蓝色强调），内容区最大宽度 960 px 居中；设备区、壁纸预览与下方控制区、设置内连接/日志/诊断标签页、开始协助页与日志页位置见 [界面信息架构](UI-INFORMATION-ARCHITECTURE.md)。Linux 宿主与浏览器远程界面共用同一份前端，管理后台使用同一套设计变量。
- Linux 宿主日志：HostBridge 的 `GET /host/api/logs` 读取 `<data>/host.log`（由宿主日志 Provider 落盘，4 MB 轮转），设置内日志标签页以终端风格展示并支持暂停/继续/清空视图/等级过滤；`--debug` 时宿主日志最低等级为 ALL（含 Trace/Debug）。

## 5. 未决问题（动手前需要确认）

1. **Linux 桌面壳技术选型**：已改为 GTK3 + WebKit2GTK 原生宿主 + 共享 Web 前端，见 [ADR-0006](adr/0006-linux-desktop-shell.md)；Avalonia 依赖已移除。系统库 GTK3/WebKit2GTK 不随产物分发，NOTICE 已登记。
2. **Linux 采集/输入**：PipeWire（屏幕捕获 portal）或 X11 XShm；Wayland 下输入注入受限。属 M2 范围，本次不做。
3. **服务器存储**：Spec 指定 PostgreSQL 17；云端首切片可用 JSON/SQLite 开发存储，接口保持可替换。
4. **Linux 安装形态**：Spec §28.1 要求单文件自解压安装器；本次先产出 `dist_linux/<version>/` + systemd unit + 安装脚本，单文件安装器后续补齐。

## 6. 构建产物约定

- 版本号只到 alpha/beta；提交标题为 `{版本号}-{6位短哈希}`。
- 产物按版本目录存放：`dist_windows/<version>/`、`dist_linux/<version>/`、`dist_server/<version>/`；禁止直接写在 `dist_*` 根目录。
- 每次切换开发机前必须提交并推送到远端，保证 Windows 本地可直接 `git pull` 续写。
