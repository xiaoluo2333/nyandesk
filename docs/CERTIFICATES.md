# 证书双轨与私有 CA 信任体系

- 状态：已实现（自签私有 CA、Web 与 WinUI 公开证书导入/热加载、80/443 分层与 80 跳转策略；Linux 全链路自动化与云桌面实测通过；Windows Root 证书存储路径、WinUI 设置页证书操作与公开证书导入校验已在 Windows 真机验收通过，见 [Windows 真机验收](WINDOWS-ACCEPTANCE.md)）
- 相关：Spec §26.8、§27.3；`NyanDesk.Core/Certificates/*`、`NyanDesk.Server/CertificateCli.cs`、`NyanDesk.Server/Endpoints/CertificateEndpoints.cs`、`NyanDesk.Server/Endpoints/TlsSettingsEndpoints.cs`、`NyanDesk.Server/Endpoints/TlsControlEndpoints.cs`、`NyanDesk.Server/Tls/*`、`NyanDesk.Shell.Linux/HostBridge.cs`、`NyanDesk.Desktop/Pages/SettingsPage.xaml(.cs)`、`NyanDesk.Desktop/Services/CertificateProbeService.cs`
- 约束：Apache-2.0；零内核驱动；不引入 GPL/AGPL；不新增第三方依赖；TLS 校验始终开启，不得为连通而关闭校验。

## 0. 证书双轨与监听分层

| 轨道 | 证书 | 用途 | 默认 |
|---|---|---|---|
| 私有链路（Private） | 本地自签 CA + 服务器证书（`<data>/certs/`） | Linux 宿主、Windows、Android 等客户端，走 nd/1 控制面/私有协议（HTTPS/WSS + 端到端加密），不使用浏览器 Web/HTTP | 开启，默认证书类型 |
| Web 浏览器（Web） | Web 设置页三选一：`self_signed`（默认，复用私有链路证书）、`public_ip`（导入公开证书 IP 版）、`public_domain`（导入公开证书域名版） | 浏览器控制台 `/app/`、`/api/v1/web/*`、浏览器信令/中继 WebSocket | `self_signed` |

- 多监听分层：当配置了 443 监听时，443 属于 Web 轨道（按设置选择自签或公开证书），其他 HTTPS 端口（如 8443/8787）固定使用自签证书作为 Private 轨道，保证公开证书启用后其他客户端仍可用自签证书与私有协议；没有 443 监听时（单端口部署或测试）配置的 HTTPS 监听使用当前生效的 Web 轨道证书（默认自签，导入公开证书后热加载）。
- 浏览器侧一律 HTTPS + WSS：非本机回环的明文 HTTP 浏览器路径返回 400 `https_required`；浏览器内核在非 loopback 的 HTTP 页面或 `ws://` 地址上直接拒绝建立连接；HTTPS 响应附带 HSTS。
- 兼容性与回滚：自签文件路径与格式不变；公开证书存放在 `<data>/certs/public/`（`fullchain.crt` + `server.key` 0600），不改线格式、密钥存储与握手流程；`public` 槽位写入前先完整校验并在内存构建 TLS 证书上下文，写入/激活失败时恢复旧文件、旧设置与旧证书引用并继续服务；可随时在 Web 设置页切回自签证书。私有 CA 下载端点 `/api/v1/certificate/ca` 与 `GET /api/v1/certificate` 保持可用（后者反映当前生效的服务器证书）。

## 1. 证书模型

## 1. 证书模型

- 自签本地 CA：RSA-3072，10 年有效期，`BasicConstraints CA=true, pathLen=0`，`KeyUsage=KeyCertSign|CrlSign|DigitalSignature`。
- 服务器叶子证书：RSA-2048，90 天有效期，`BasicConstraints CA=false`，`KeyUsage=DigitalSignature|KeyEncipherment`，`EKU=serverAuth`，SAN 覆盖：
  - 本机回环（`localhost`、`127.0.0.1`、`::1`）；
  - 本机主机名与本机活动网卡的单播 IP（IPv4/IPv6）；
  - 通过 `--hostname` / `--ip` 追加的主机名与 IP。
- 私钥：PKCS#8 PEM；Unix 权限 `0600`，证书目录 `0700`；Windows 使用受保护 DACL（当前账户、SYSTEM、Administrators）。私钥绝不写入日志、API 响应、CLI 标准输出或 `provenance.json`。
- 指纹：证书 DER 的 SHA-256（小写十六进制存储，界面按 `AA:BB:…` 分组显示）。

## 2. 服务端 CLI

```bash
NyanDesk.Server cert generate [--data-dir <路径>] [--hostname <主机名>]... [--ip <IP>]... [--force]
NyanDesk.Server cert rotate   [--data-dir <路径>] [--hostname <主机名>]... [--ip <IP>]...
NyanDesk.Server cert import   [--data-dir <路径>] --ca <PEM> --cert <PEM> --key <PEM>
NyanDesk.Server cert import   [--data-dir <路径>] --pfx <PFX> [--password-env <变量名> | --password-file <文件>]
NyanDesk.Server cert show     [--data-dir <路径>]
NyanDesk.Server cert export-ca [--data-dir <路径>] [--out <路径>]
NyanDesk.Server cert install-trust [--data-dir <路径>]
NyanDesk.Server --urls https://0.0.0.0:8443
```

- 文件落盘：`<data>/certs/ca.crt`、`ca.key`、`server.crt`、`server.key`。
- 生成/导入完成后自动导出 CA 副本到 `<data>/certs/exports/nyandesk-ca-<指纹前8位>.crt` 并打印本地路径与下载路径 `/api/v1/certificate/ca`。客户端可通过文件拷贝、浏览器下载或 `cert export-ca --out` 获取 CA。
- 服务端监听 `https://` 时加载 `<data>/certs/server.crt` + `server.key`，强制仅 TLS 1.3；缺少证书时启动失败并提示先运行 `cert generate`。
- 轮换（`cert rotate` 或 `generate --force`）把旧证书/私钥移入 `<data>/certs/archive/<UTC时间戳>/`，生成新的 CA 与叶子证书，并输出旧/新 CA 指纹；重启服务端后生效。已导入旧 CA 的客户端会收到明确的「证书不受信任 / 可能已轮换」错误与指纹对照，需重新获取并导入新 CA。
- `cert import` 校验：CA 必须带 CA 基本约束且未过期；服务器证书必须由该 CA 签发、带 `serverAuth` 且未过期；私钥必须与证书匹配。PFX 口令只从环境变量（默认 `NYANDESK_CERT_PASSWORD`）或文件读取，不接受命令行明文参数，也不打印。
- `cert install-trust` 调用系统信任安装（见 §4），失败时逐行打印可执行命令并返回非零退出码。

## 2.1 Web 设置页证书管理与公开证书导入校验

Web 控制台设置页（`/app/` 连接标签页）新增「证书与 TLS」卡片，显示当前证书指纹/SAN/证书链/有效期，提供：

- 证书类型三选一：自签（默认，私有链路用）、公开证书导入（IP 版）、公开证书导入（域名版）；导入后热加载，不重启服务。
- 公开证书导入支持 PEM（证书链文件 + 私钥文件，或合并为一个 PEM）与 PFX（口令仅用于本次解析，不落盘、不写日志）。
- 导入校验（`PublicCertificateValidator`）：
  - 私钥与叶子证书配对（不匹配返回「私钥与证书不匹配」）；
  - 叶子证书有效期、`serverAuth` EKU、CA 基本约束检查；
  - 证书链完整性：使用系统信任库或随包提供的根 CA 构建链，缺少中间证书/根不被信任返回「证书链不完整…」；
  - SAN 必须覆盖当前访问主机名或 IP（取请求 Host）：不匹配明确拒绝并说明差异，例如「证书只覆盖 a.example.com，当前用 1.2.3.4 访问」；IP 版要求 IP SAN 且当前为 IP 访问，域名版要求 DNS SAN（支持通配符）且当前为域名访问。
- 失败回滚：校验失败或保存/热加载失败时旧证书继续服务，磁盘文件与 `tls-settings.json` 回滚到原状态，并返回明确错误；失败导入不会中断现有 HTTPS/WSS 连接。
- IP 版公开证书无法自动签发（Let's Encrypt 不签发 IP 证书），本实现仅提供导入与校验。
- 域名版 ACME 自动签发仅预留配置字段（`<data>/tls-settings.json` 的 `acme`: `enabled=false`、`email`、`domains`、`directoryUrl`、`challenge="http-01"`）与界面只读占位，本片不实现自动签发、不引入新依赖；服务端读取时强制 `enabled=false`。
- 80 端口策略：默认「只跳转」；配置 443 时默认自动附带 80 监听，只返回 `301 Moved Permanently` 到同主机 HTTPS 同路径，不进入业务管道、不处理任何 API/静态/WebSocket 请求；策略为「关闭」时启动不绑定 80，运行中切换为关闭则 80 立即停止响应（重启后不再监听）。
- 私有 CA 浏览器信任指引：设置页提供 CA 指纹、下载 CA 链接（`/api/v1/certificate/ca`）与说明「下载 CA 安装到系统受信任根，或首次访问时手动信任一次」。

Web 端点（均需 Web 会话 Cookie，写操作需 `X-NyanDesk-Web: 1` 且同源）：

| 方法 | 路径 | 说明 |
|---|---|---|
| GET | `/api/v1/web/tls` | 返回证书类型、当前证书公开信息与链、80 策略、浏览器信任指引、预留 ACME 字段、最近热加载时间/错误 |
| POST | `/api/v1/web/tls/import` | 导入公开证书（`mode=public_ip/public_domain`，PEM 或 PFX），校验通过后热加载 |
| POST | `/api/v1/web/tls/mode` | 切回自签证书（公开证书通过导入切换） |
| POST | `/api/v1/web/tls/port80` | 设置 80 端口策略（`redirect` / `off`） |

WinUI 设置页「连接」标签页已同步上述能力：证书类型三选一（自签 / 公开证书导入 IP 版 / 公开证书导入域名版）、公开证书导入校验与热加载回滚、当前服务器证书指纹/颁发者/SAN/证书链/有效期展示、80 端口策略（只跳转（301 → 443）/ 关闭，默认只跳转）。桌面端经本地服务 IPC `ServerTls` 调用服务端控制端点（`X-NyanDesk-Server-Key` 鉴权 + 限流，不依赖 Web 会话）：

| 方法 | 路径 | 说明 |
|---|---|---|
| GET | `/api/v1/tls` | 返回当前证书类型、服务器证书公开信息与链、80 策略、最近热加载时间/错误 |
| POST | `/api/v1/tls/import` | 导入公开证书（`mode=public_ip/public_domain`，PEM 证书链 + 私钥或 PFX），校验通过后热加载 |
| POST | `/api/v1/tls/mode` | 切回自签证书（`mode=self_signed`） |
| POST | `/api/v1/tls/port80` | 设置 80 端口策略（`redirect` / `off`） |

## 3. 服务端公开端点

| 方法 | 路径 | 说明 |
|---|---|---|
| GET | `/api/v1/certificate` | 返回 CA/服务器证书的公开元数据：指纹、主题、颁发者、有效期、序列号、SAN、CA 下载路径 |
| GET | `/api/v1/certificate/ca` | 下载 CA PEM（`application/x-pem-file`，`Content-Disposition: attachment`） |

端点不返回任何私钥；未生成证书时返回 404 与可操作的错误信息。

## 4. 系统信任根

- **Linux**（`SystemTrustInstaller`）：
  - 有权限时写入 `/usr/local/share/ca-certificates/nyandesk-ca-<指纹前8位>.crt`，执行 `update-ca-certificates`；失败则回退尝试 `trust anchor --store <路径>`。
  - 无权限或两条命令均失败时返回 `installed=false`、`requiresElevation=true` 与可直接复制的命令（`sudo install`、`sudo update-ca-certificates`、`sudo trust anchor --store`），不会静默成功或静默失败。
- **Windows**（已实现，Windows 真机验收通过，见 [Windows 真机验收](WINDOWS-ACCEPTANCE.md)）：
  - 通过 crypt32 `CertOpenStore(CERT_STORE_PROV_SYSTEM_W, Root)` + `CertCreateCertificateContext` + `CertAddCertificateContextToStore` 写入 Root 存储；
  - 先尝试 `LocalMachine\Root`（需要管理员）；访问被拒绝（Win32 5/1223 或安全提示被拒绝）时回退 `CurrentUser\Root` 并明确提示「已安装到当前用户 Root 证书存储，并已通过证书存储枚举确认；如需全机信任，请以管理员身份重新安装」，不静默失败；
  - 安装后以 `X509Store(Root, CurrentUser/LocalMachine)` 枚举确认证书指纹，并在界面显示存储枚举结果（LocalMachine\Root / CurrentUser\Root 命中情况）；
  - 均失败时返回 `certutil -addstore -f Root "<CA文件路径>"` 等可执行命令；
  - 界面标题常驻「Windows 已验证」徽标，操作保持可用，不隐藏或禁用。

## 5. 客户端（设置页与 .NET TLS）

设置页「连接」标签页的「证书与 TLS」卡片提供：

- **生成**：生成本地 CA + 服务器证书包到 `<data>/certificates/generated/`（私钥 0600）。仅写本地目录，不自动替换已信任 CA；可在服务端用 `cert import` 使用。
- **导入**：支持 PEM（`.pem/.crt/.cer/.ca`）与 PFX（`.pfx/.p12`，需口令输入）。导入只保存 CA 公钥证书与元数据，不保存 PFX 中的私钥；口令只用于本次解析，不落盘、不进日志、导入后立即清空输入框。重复导入相同 CA 显示未替换；导入不同 CA 显示旧→新指纹并提示已替换信任根。
- **查看指纹**：通过当前信任库对填写的服务器地址执行真实 TLS 校验（`GET /api/v1/certificate`），展示服务器证书指纹、CA 指纹、是否与已导入 CA 匹配、SAN 与有效期；失败时显示原因与 TLS 握手实际呈现的服务器证书指纹。旧 CA 场景会明确提示证书可能已轮换。
- **导出 CA**：把受信任 CA（或尚未导入信任根时的本地生成 CA）导出到 `<data>/certificates/exports/nyandesk-ca-<指纹前8位>.crt`，并显示路径与指纹。
- **安装信任根**：调用 §4 的系统信任安装；失败时在卡片内列出可复制命令，成功时给出存储枚举确认结果与回退范围提示。
- **Windows 已验证** 徽标常驻卡片标题；WinUI 设置页在 Windows 真机验收中已实测：导入 CA → 安装 Root（LocalMachine 被拒 → CurrentUser 回退 → 存储枚举与 certutil 确认指纹）→ IP 直连 8443 私有 CA TLS 校验通过（主机名与链校验保持开启，不为连通关闭校验）→ 服务器证书类型三选一与公开证书导入校验（错私钥、域名版用 IP 访问被拒绝；合法链热加载）→ 80 端口策略切换并持久化。

.NET 侧 TLS 校验（`TlsTrustContext`）：

- 系统自带信任链验证通过且主机名匹配时直接接受（仍保留平台校验）；
- 否则使用 `X509ChainTrustMode.CustomRootTrust` 将已导入私有 CA 作为唯一自定义根重建证书链，并强制 `serverAuth` EKU、有效期、主机名匹配（`RemoteCertificateNameMismatch` 或自定义 SAN 匹配）；
- 不提供任何「无条件返回 true」或关闭校验的分支；`NyanDeskServerClient` 的 HTTP 与 WebSocket（`/signal`、`/data`、`/relay`）以及宿主健康检查/证书探测均使用同一校验上下文；
- 失败原因细化：未导入 CA、主机名不匹配、证书过期、旧 CA（可能已轮换，附服务器证书与已导入 CA 指纹）、用途不匹配等。

## 6. 测试覆盖

- `NyanDesk.Core.Tests/CertificateTests.cs`：生成 SAN/有效期/链验证、PEM/PFX 导入与口令错误信息脱敏、私钥权限、密钥不匹配、过期 CA、客户端信任库替换与导出、服务端生成/轮换归档/导入校验、TLS 信任与轮换错误、Linux 系统信任权限提示。
- `NyanDesk.Core.Tests/PublicCertificateTests.cs`：公开证书完整链/IP 与域名 SAN 校验、SAN 不匹配错误文案、通配符匹配、私钥不匹配、缺少中间证书/仅叶子证书、PFX 导入与错误口令脱敏、过期证书、公开槽位私钥 0600。
- `NyanDesk.Server.Tests/CertificateEndpointsTests.cs`：证书端点元数据与 CA 下载、HTTPS 服务端 TLS 校验与未信任拒绝、缺少证书启动失败、CLI 生成/显示/导出/导入。
- `NyanDesk.Server.Tests/TlsSettingsTests.cs`：监听规划（443 Web / 其他 HTTPS Private / 80 默认只跳转 / off 移除 80 / 无 443 单监听）、80 网关只 301 不进入业务管道且 off 立即停止响应、`tls-settings.json` 默认值/预留 ACME 字段/0600 权限。
- `NyanDesk.Server.Tests/TlsSettingsEndpointsTests.cs`：Web 会话与 CSRF 鉴权、默认状态、公开证书导入热加载（无需重启的下一次 TLS 握手呈现新证书）、SAN 不匹配明确拒绝且旧证书继续服务、切回自签、80 策略两种模式持久化、`GET /api/v1/certificate` 反映当前证书。
- `NyanDesk.Shell.Tests/CertificateBridgeTests.cs`：宿主桥接证书接口鉴权、生成/导入/导出/信任安装、PFX 错误口令不回显且不写日志、IP 直连健康检查与指纹探测。
- `NyanDesk.Integration.Tests/CertificateTrustIntegrationTests.cs`：真实 HTTPS/WSS 链路（健康检查、注册、登录、信令 Ping）、无 CA 拒绝、CA 轮换后旧客户端明确报错、重新导入新 CA 后恢复。
- `web/tests/certificate.test.ts`：指纹格式化/缩写、文件类型识别、SAN 展示、Base64 导入、IP HTTPS 地址校验。
- `web/tests/tls.test.ts` 与 `browserKernelSession.test.ts`：证书类型三选一文案、证书链信任描述、远程传输 CSRF/端点、浏览器内核强制 HTTPS + WSS（拒绝非回环 `http://`/`ws://`）。
- Windows 真机验收修复：`CertificateLoader.LoadPkcs12` 增加 `X509KeyStorageFlags.Exportable`（修复 PFX 导入后再导出/重打包在 Windows 上失败）；`SystemTrustInstaller` 写入 Root 后调用 `VerifyCertificateInWindowsRoot` 以 `X509Store` 枚举确认指纹，未枚举到即判定安装未生效并给出失败原因与 `certutil` 命令（不静默失败）。
