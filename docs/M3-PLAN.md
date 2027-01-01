# M3 实施计划（数据面 / E2EE / PostgreSQL / .xlkey）

目标：在 M2 控制面之上打通「会话创建 → 审批 → 候选交换 → 数据面握手 → E2EE 输入/媒体 → 中继回退」，
并落地 PostgreSQL 持久化与 `.xlkey` 服务器密钥文件。Windows 与 Linux 共用同一套核心代码。

## 切片与验收

| 切片 | 内容 | 文件 | 测试 | 风险与对策 |
|---|---|---|---|---|
| S1 | ND-HS/2 握手、AES-256-GCM 帧、1024 重放窗口、双阶段重密钥、SAS | `src/NyanDesk.Protocol/Security/*` | 握手互通、SAS 一致、篡改/重放/乱序拒绝、重密钥后旧帧宽限 | 密钥方向映射错误 → 用互通测试锁定；X25519 低阶点 → 全零共享秘密拒绝 |
| S2 | 输入事件二进制编解码、限速、释放全键、光标更新/预测、视频分片重组 | `src/NyanDesk.Protocol/Input/*`、`src/NyanDesk.Protocol/Media/*` | 编解码往返、64 事件上限、令牌桶、释放全键、200ms 超时 | 键码平台差异 → 仅映射确定性键；分片超 MTU → 载荷 1024B，加密后 ≤1100B |
| S3 | 会话创建/审批/候选交换/ICE、`signal.peer` 路由、presence 查询 | `src/NyanDesk.Server/Sessions/*`、`src/NyanDesk.Server/Signal/SignalHub.cs`、`Client/NyanDeskServerClient.cs` | 未知主机 404、生命周期、候选归属、无会话拒绝路由、他人 token 401 | 会话劫持 → 令牌绑定 session+role+device；枚举 → 统一 401/404 文案 |
| S4 | 零知识中继、短时令牌、带宽/时长配额 | `src/NyanDesk.Server/Relay/*` | 双端密文原样转发、跨会话不串流、超配额 1008 关闭 | 中继解析内容 → 只做字节拷贝并统计；滥用 → 令牌 2 分钟 + 令牌桶 |
| S5 | 数据通道抽象、WebSocket `/data`、QUIC 传输（运行时探测）、端到端会话 | `src/NyanDesk.Protocol/Transport/*`、`Security/SecureSession.cs`、`Server/Data/*`、`Client/Transport/*` | 内存回环握手、输入/视频/光标往返、篡改拒绝、身份钉扎失败、经服务器密文端到端 | 云端无 libmsquic → 运行时探测并回退 WebSocket；QUIC 无 datagram API → 单流长度分帧 |
| S6 | PostgreSQL 17 存储（设备/会话/中继审计）与迁移、JSON 开发回退 | `src/NyanDesk.Server/Storage/*`、`migrations/*.sql` | 存储契约测试（无 `NYANDESK_TEST_POSTGRES` 时跳过） | 云端无 PG → 提供回退与可重复迁移；SQL 注入 → 全参数化 |
| S7 | `.xlkey` 加密服务器密钥、master key、`secret reset` | `src/NyanDesk.Server/Crypto/XlKey*.cs` | 往返、篡改、权限 0600、指纹、轮换 | 无 TPM → 文件 + machine-id 派生；丢失 master key → 明确的 reset 流程 |
| S8 | 文档、CI 矩阵、产物目录、截图、提交推送 | `docs/*`、`.github/workflows/*`、`build/*` | 全量 `dotnet test NyanDesk.Linux.slnf` | Windows 构建 → CI `windows-latest` 独立矩阵 |

## 数据面帧序

1. 控制器 `POST /api/v1/sessions` → 拿到 controller session token。
2. 主机 `POST /api/v1/sessions/{id}/approve` → 拿到 host session token。
3. 双方 `POST /candidates`，`GET /ice` 取对端候选与 relay 凭据。
4. 双方通过信令交换 offer/answer（SDP 或 QUIC 参数），随后连接 `/data`（直连回退）或 `/relay`。
5. 在数据通道上跑 ND-HS/2：X25519 + Ed25519 签名 + HKDF-SHA256 + Finished MAC，输出 6 位 SAS。
6. 之后所有 `Input/Video/Cursor/Stats/Rekey` 帧均为 AES-256-GCM 密文；服务器与中继只见密文。

## 验收口径

- 无 PostgreSQL / 无 libmsquic 的机器仍可构建、运行控制面与 WebSocket 数据面；相关集成测试按环境变量跳过并在输出中说明。
- 人机协同项（SAS 比对、Wayland 注入、托盘）在 UI 标注为「待人工验证」，不因未测试而禁用功能。

## 验收状态（2026-12-17）

| 切片 | 状态 | 证据 |
|---|---|---|
| S1 握手/E2EE | 已完成 | `NdHs2Tests`：互通 SAS、篡改/重放/乱序、双阶段重密钥 |
| S2 输入/媒体 | 已完成 | `InputChannelTests`：编解码往返、64 事件上限、令牌桶、释放全键、光标预测、视频分片与 200 ms 超时 |
| S3 会话信令 | 已完成 | `SessionEndpointsTests`、`SignalEndpointTests`、`ClientServerIntegrationTests` |
| S4 零知识中继 | 已完成 | `RelayTests`：密文原样转发、跨会话拒绝、带宽配额 |
| S5 数据通道 | 已完成（WebSocket 直连/中继；QUIC 直连为运行时探测的可选加速） | `DataChannelIntegrationTests`：真实注册登录 → 建会话 → 审批 → `/data` 与 `/relay` 双链路 ND-HS/2 + 输入/视频往返 |
| S6 存储 | 已完成 | `StorageContractTests`：JSON 与 PostgreSQL 双后端、迁移幂等；CI 用 `postgres:17` 服务容器实跑 |
| S7 `.xlkey` | 已完成 | `XlKeyTests`：往返、篡改、0600、指纹、reset；`secret reset` 子命令 |
| S8 文档/CI/产物 | 已完成 | Windows + Linux 双平台 CI（含 PostgreSQL 容器）、`v*` 标签发布 Release、`dist_server/<version>` 与 `dist_linux/<version>` 版本化产物 |
| S9 Web 控制台会话链路 | 已完成（浏览器侧；真机 NAT 穿透与画面质量待人工验收） | `WebSessionChainTests`、`browserKernelSession.test.ts`、`browserKernelCrypto.test.ts`：Cookie 建会话/信令路由/中继密文/关闭、HELLO/PING/PONG、WebRTC 直连优先、直连失败回落零知识中继、ND-HS/2 与 AES-256-GCM 浏览器侧互通 |
| S10 自签证书与私有 CA | 已完成（Linux 全链路实测；Windows Root 安装、WinUI 设置页证书操作与公开证书导入校验已在 Windows 真机验收通过） | `CertificateTests`、`CertificateEndpointsTests`、`CertificateBridgeTests`、`CertificateTrustIntegrationTests`、`certificate.test.ts`：CA/服务器证书生成与 SAN、0600 私钥、PEM/PFX 导入与口令脱敏、HTTPS/TLS 1.3 与 WSS 校验、IP 直连、CA 轮换与旧 CA 提示、系统信任根引导；[自签证书体系](CERTIFICATES.md)、[Windows 真机验收](WINDOWS-ACCEPTANCE.md) |

待人工验收（自动化无法覆盖，UI 中标注且不禁用）：SAS 六位码人工比对、真实双机 NAT 穿透与画面编码质量、Wayland 注入与窗口置顶、托盘常驻、Linux 采集预览、MSI 安装/卸载与托盘视觉；Windows Root 证书存储安装（含提权回退提示与设置页证书操作）已于 Windows 真机验收通过，见 [Windows 真机验收](WINDOWS-ACCEPTANCE.md)。

## 交付物（v0.3.8-alpha-7f4cd5）

- Release：<https://github.com/xiaoluo2333/nyandesk/releases/tag/v0.3.8-alpha-7f4cd5>
  - `NyanDesk-0.3.8-alpha-7f4cd5.msi`（Windows，WiX v6，服务 + WinUI 3 桌面）
  - `nyandesk-server-0.3.8-alpha-7f4cd5.tar.gz`、`nyandesk-service-0.3.8-alpha-7f4cd5.tar.gz`（Linux）
- 云桌面本地版本化产物：`dist_server/0.3.8-alpha-7f4cd5/`、`dist_linux/0.3.8-alpha-7f4cd5/`（各含 `provenance.json` 与 `sha256sums.txt`）。
- 云桌面实测截图：`/workspace/nyandesk-assets/m3/linux-shell-m3.png`（Xvfb + 发布版服务器 + 发布版服务）：设备码 785-854-727、服务器 `0.3.8-alpha-7f4cd5` 可用、服务器密钥登录成功（掩码回显）、日志显示「数据面 websocket · QUIC 不可用（libmsquic 不可用）」、底部「需人工验收」提示。
- CI：Windows（构建/测试/许可证门禁）与 Linux（构建/测试/PostgreSQL 17 服务容器/产物打包）均通过。

## 自签证书切片（0.4.8-alpha）

- 云桌面实测：发布版服务端 CLI `cert generate` → 客户端设置页导入 CA → 以 `https://127.0.0.1:<port>`（域名无关 IP 直连）通过健康检查与证书指纹探测；截图位于 `/workspace/nyandesk-assets/m6/cert-ip-tls-settings.png`。
- 发布产物：`dist_server/0.4.8-alpha-<hash>/` 与 `dist_linux/0.4.8-alpha-<hash>/`，`provenance.json` 的 `gitDirty=false`，`sha256sums.txt` 随附。
- Windows 真机验收（已验证）：Windows Root 证书存储安装（`CertAddCertificateContextToStore`，LocalMachine 被拒回退 CurrentUser，写入后以 `X509Store` 枚举确认指纹，失败给出 `certutil` 命令）、Windows 桌面设置页证书操作（导入 CA、指纹探测、导出 CA、安装信任根）、IP 直连私有 CA 的 TLS 校验、服务器证书三选一（自签/公开证书 IP 版/公开证书域名版）、公开证书导入校验与热加载、80 端口策略切换与持久化；证据与未覆盖项见 [Windows 真机验收](WINDOWS-ACCEPTANCE.md)。

## 人工验收与后续工作项

- [#1 SAS 六位码人工比对](https://github.com/xiaoluo2333/nyandesk/issues/1)
- [#2 Linux 采集预览、Wayland 注入与窗口置顶](https://github.com/xiaoluo2333/nyandesk/issues/2)
- [#3 Windows MSI 安装/卸载与托盘视觉](https://github.com/xiaoluo2333/nyandesk/issues/3)
- [#4 QUIC 数据面与 NAT 穿透（后续切片）](https://github.com/xiaoluo2333/nyandesk/issues/4)

已知边界：会话状态仍保存在服务器内存（含审计落库），重启后需重新建会话；QUIC 仅做运行时探测与能力上报，数据面统一 WebSocket。


