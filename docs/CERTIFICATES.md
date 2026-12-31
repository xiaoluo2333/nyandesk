# 自签证书与私有 CA 信任体系

- 状态：已实现（Linux 全链路自动化与云桌面实测通过；Windows Root 证书存储路径已编码，待 Windows 环境验收）
- 相关：Spec §26.8、§27.3；`NyanDesk.Core/Certificates/*`、`NyanDesk.Server/CertificateCli.cs`、`NyanDesk.Server/Endpoints/CertificateEndpoints.cs`、`NyanDesk.Shell.Linux/HostBridge.cs`
- 约束：Apache-2.0；零内核驱动；不引入 GPL/AGPL；不新增第三方依赖；TLS 校验始终开启，不得为连通而关闭校验。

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
- **Windows**（已实现，待 Windows 验收）：
  - 通过 crypt32 `CertOpenStore(CERT_STORE_PROV_SYSTEM_W, Root)` + `CertCreateCertificateContext` + `CertAddCertificateContextToStore` 写入 Root 存储；
  - 先尝试 `LocalMachine\Root`（需要管理员）；访问被拒绝时回退 `CurrentUser\Root` 并提示「如需全机信任请以管理员身份重新安装」；
  - 均失败时返回 `certutil -addstore -f Root "<CA文件路径>"` 等可执行命令；
  - 界面用「Windows 待验收」徽标与说明标注，不隐藏或禁用相关操作。

## 5. 客户端（设置页与 .NET TLS）

设置页「连接」标签页的「证书与 TLS」卡片提供：

- **生成**：生成本地 CA + 服务器证书包到 `<data>/certificates/generated/`（私钥 0600）。仅写本地目录，不自动替换已信任 CA；可在服务端用 `cert import` 使用。
- **导入**：支持 PEM（`.pem/.crt/.cer/.ca`）与 PFX（`.pfx/.p12`，需口令输入）。导入只保存 CA 公钥证书与元数据，不保存 PFX 中的私钥；口令只用于本次解析，不落盘、不进日志、导入后立即清空输入框。重复导入相同 CA 显示未替换；导入不同 CA 显示旧→新指纹并提示已替换信任根。
- **查看指纹**：通过当前信任库对填写的服务器地址执行真实 TLS 校验（`GET /api/v1/certificate`），展示服务器证书指纹、CA 指纹、是否与已导入 CA 匹配、SAN 与有效期；失败时显示原因与 TLS 握手实际呈现的服务器证书指纹。旧 CA 场景会明确提示证书可能已轮换。
- **导出 CA**：把受信任 CA（或尚未导入信任根时的本地生成 CA）导出到 `<data>/certificates/exports/nyandesk-ca-<指纹前8位>.crt`，并显示路径与指纹。
- **安装信任根**：调用 §4 的系统信任安装；失败时在卡片内列出可复制命令。
- **Windows 待验收** 徽标常驻卡片标题，说明 Windows Root 安装路径待 Windows 环境验收。

.NET 侧 TLS 校验（`TlsTrustContext`）：

- 系统自带信任链验证通过且主机名匹配时直接接受（仍保留平台校验）；
- 否则使用 `X509ChainTrustMode.CustomRootTrust` 将已导入私有 CA 作为唯一自定义根重建证书链，并强制 `serverAuth` EKU、有效期、主机名匹配（`RemoteCertificateNameMismatch` 或自定义 SAN 匹配）；
- 不提供任何「无条件返回 true」或关闭校验的分支；`NyanDeskServerClient` 的 HTTP 与 WebSocket（`/signal`、`/data`、`/relay`）以及宿主健康检查/证书探测均使用同一校验上下文；
- 失败原因细化：未导入 CA、主机名不匹配、证书过期、旧 CA（可能已轮换，附服务器证书与已导入 CA 指纹）、用途不匹配等。

## 6. 测试覆盖

- `NyanDesk.Core.Tests/CertificateTests.cs`：生成 SAN/有效期/链验证、PEM/PFX 导入与口令错误信息脱敏、私钥权限、密钥不匹配、过期 CA、客户端信任库替换与导出、服务端生成/轮换归档/导入校验、TLS 信任与轮换错误、Linux 系统信任权限提示。
- `NyanDesk.Server.Tests/CertificateEndpointsTests.cs`：证书端点元数据与 CA 下载、HTTPS 服务端 TLS 校验与未信任拒绝、缺少证书启动失败、CLI 生成/显示/导出/导入。
- `NyanDesk.Shell.Tests/CertificateBridgeTests.cs`：宿主桥接证书接口鉴权、生成/导入/导出/信任安装、PFX 错误口令不回显且不写日志、IP 直连健康检查与指纹探测。
- `NyanDesk.Integration.Tests/CertificateTrustIntegrationTests.cs`：真实 HTTPS/WSS 链路（健康检查、注册、登录、信令 Ping）、无 CA 拒绝、CA 轮换后旧客户端明确报错、重新导入新 CA 后恢复。
- `web/tests/certificate.test.ts`：指纹格式化/缩写、文件类型识别、SAN 展示、Base64 导入、IP HTTPS 地址校验。
