# 控制面协议切片（nd/1 control plane）

> 状态：已实现（2026-12-14）。范围：设备注册、服务器密钥登录、信令通道握手与心跳。
> 完整数据面（QUIC/WebTransport、E2EE 媒体帧）按 Spec M3 后续实现；本文件是客户端与服务端共同遵守的第一版契约。
>
> 实现：`NyanDesk.Protocol`（共享）、`NyanDesk.Server`（ASP.NET Core）、`NyanDesk.Client`（HttpClient + ClientWebSocket）。
> 验证：协议 28 项、客户端 7 项、服务端 19 项、跨层集成 6 项（真实 HTTP + WebSocket，loopback）。

## 1. 传输与编码

| 项 | 约定 |
|---|---|
| 协议版本 | `nd/1`（`ProtocolConstants.VersionLabel`） |
| 控制 API | HTTPS/HTTP + JSON，路径前缀 `/api/v1`；开发环境允许明文 `http://127.0.0.1` |
| 信令 | WebSocket `/signal`，每个 WS 二进制消息恰好承载一个 nd/1 帧 |
| 帧头 | Spec §17.3，42 字节定长，大端；`headerLen` 必须为 42 |
| 控制帧负载 | UTF-8 JSON（`ControlMessage` 信封） |
| 上限 | 控制负载 ≤ 1 MiB，JSON ≤ 256 KiB；超限返回 `ERROR` 并关闭 |
| 未知帧类型 | 返回 `ERROR`（码 1016，消息 `unsupported frame type`），不主动断开 |
| 版本不匹配 | 返回 `ERROR`（码 1010）后关闭 |

## 2. 错误响应

统一结构（HTTP 与 WS 一致）：

```json
{ "error": { "code": 1012, "message": "authentication failed", "diagnosticId": null } }
```

码值见 Spec §17.14（`ProtocolErrorCode`）。认证失败一律 `1012`，不区分“设备不存在/密钥错误/时间戳过期”。

## 3. 设备签名（`DeviceRequestSignature`）

所有写操作必须签名，请求头：

| 头 | 内容 |
|---|---|
| `X-NyanDesk-Device` | Ed25519 公钥，unpadded base64url |
| `X-NyanDesk-Timestamp` | Unix 秒 |
| `X-NyanDesk-Signature` | base64(Ed25519 签名) |

签名原文（UTF-8，`\n` 分隔）：

```text
ND-SIG/1
{METHOD}
{PATH}
{UNIX_SECONDS}
{lowercase_hex_sha256(request_body)}
```

- `PATH` 含查询串时不含 query，只含路径（例如 `/api/v1/devices/register`）。
- 时间戳允许 ±120 s，超出即 `1012`（防重放）。
- 服务端按公钥重新推导 9 位设备码，并与请求体/令牌中的设备码比对。

## 4. 端点

### GET `/api/v1/health`

无需认证。

```json
{ "product": "NyanDesk", "version": "0.0.1-alpha-xxxxxx", "protocol": "nd/1", "serverTimeUtc": "2026-12-14T05:00:00Z" }
```

### POST `/api/v1/devices/register`

签名请求体：

```json
{ "collisionCounter": 0, "deviceName": "office-pc", "platform": "linux" }
```

成功 200：

```json
{ "deviceCode": "264058113", "deviceCodeDisplay": "264-058-113", "fingerprint": "45fe…", "registeredAtUtc": "…" }
```

- 设备码由公钥 + `collisionCounter` 确定性派生（`DeviceCode.Derive`），与客户端本地算法一致。
- 同一公钥重复注册幂等，返回首次注册时间。
- 不同公钥撞码返回 409，错误码 `1001`，客户端应把 `collisionCounter` 加一后重试。
- 服务端持久化：设备码 → 公钥、指纹、碰撞计数、设备名、平台、注册时间。

### POST `/api/v1/auth/server-key`

签名请求体：

```json
{ "serverKey": "<114 字符服务器密钥>", "deviceCode": "264058113" }
```

成功 200：

```json
{ "token": "<opaque>", "expiresAtUtc": "…", "serverTimeUtc": "…", "serverVersion": "0.0.1-alpha-xxxxxx" }
```

- 服务器密钥以 AES-256-GCM 加密保存在 `.xlkey`，启动时解密一次并在内存中持有；比较使用常量时间。
- 令牌为 32 字节 CSPRNG（base64url），内存保存，绑定设备码与公钥，TTL 10 分钟；不落盘、不写日志。
- 连续失败按 IP + 设备码限流：5 次/5 分钟，超限返回 429，错误码 `1003`。

## 5. 信令握手（`/signal`）

连接：`GET /signal`，`Authorization: Bearer <token>` 或 `?token=`（二选一，优先 Header）。

```text
C → S  WS 连接（校验令牌；无效 → HTTP 401，不升级）
C → S  HELLO(0x01)  { "type":"signal.hello", "payload":{ "protocol":"nd/1",
                       "deviceCode":"264058113", "role":"controller", "publicKeyBase64":"<std base64>" } }
S → C  HELLO(0x01)  { "type":"signal.hello_ack", "payload":{ "protocol":"nd/1",
                       "sessionId":"<8 字节 hex>", "serverVersion":"…", "serverTimeUtc":"…" } }
C → S  PING(0x51)   { "type":"signal.ping", "payload":{ "nonce": 123 } }
S → C  PONG(0x52)   { "type":"signal.pong", "payload":{ "nonce": 123, "serverTimeUtc":"…" } }
任一方 DISCONNECT(0x60) 正常关闭
```

- `role`：`controller`（主控）或 `host`（被控）。首版仅记录，不路由。
- 帧的 `sessionId` 字段在 HELLO 之前为 0，`hello_ack` 之后使用服务端分配值。
- 空闲 60 s 无帧则关闭（`1004`/`1013` 由服务端记录，不额外发送）。
- 令牌错误、设备码与令牌绑定不一致 → `ERROR(1012)` 后关闭。

## 6. 代码位置

| 层 | 位置 |
|---|---|
| 共享协议 | `src/NyanDesk.Protocol` |
| 服务端 | `src/NyanDesk.Server` |
| 客户端 | `src/NyanDesk.Client` |
| 测试 | `tests/NyanDesk.Protocol.Tests`、`tests/NyanDesk.Server.Tests` |

## 7. 已知边界

- 数据面（ND-HS/2 握手、AES-256-GCM 帧、`/data`、`/relay`、输入/视频/光标）在 M3 已实现，帧序见 [M3 计划](M3-PLAN.md)。
- `GET /api/v1/health` 的 `dataPlane` 字段暴露 `transport`、`quicSupported` 与 `quicReason`；服务器启动时同样探测 msquic。QUIC 数据面本身留待具备 libmsquic 的切片，当前统一走 WebSocket（`/data` 优先，必要时 `/relay`）。
- PostgreSQL 17 持久化与 `.xlkey` 加密服务器密钥已实现；未配置 `NYANDESK_POSTGRES` 时回退 JSON 文件。
- Web 后台、一次性链接、审计导出不在本切片。
- Web 控制台已接入真实浏览器会话链路（`/signal` 信令、WebRTC 直连优先、`/relay` 零知识中继兜底、ND-HS/2 浏览器侧加解密）；真实双机 NAT 穿透与画面编码质量仍需人工验收。Linux 宿主不参与该链路。

### Web 控制台与浏览器内核包

| 方法与路径 | 说明 |
|---|---|
| `GET /app/` | 托管与 Linux 宿主相同的 `web/dist`（含 `sw.js` 与静态资源） |
| `GET /api/v1/web/session` | 读取 HttpOnly Cookie 会话；无效返回 401 `unauthorized` |
| `POST /api/v1/auth/web-login` | 设备名 + 服务器密钥登录；需 `X-NyanDesk-Web: 1`；4 小时绝对过期；5 次/5 分钟/IP |
| `POST /api/v1/auth/web-logout` | 撤销会话并删除 Cookie；需 `X-NyanDesk-Web: 1` |
| `GET /api/v1/devices` | 已登录 Web 会话可读取的设备列表 |
| `GET /api/v1/web/kernel/manifest.json` | 返回 `{version, files:[{path,url,size,sha256}]}` |
| `GET /app/kernel/{version}/{**path}` | 版本化浏览器内核资源；版本不匹配返回 404 |
| `POST /api/v1/web/sessions` | 使用 Web Cookie 创建会话；需 `X-NyanDesk-Web: 1`；请求体 `{hostDeviceCode, permission, controllerPublicKey}`，返回会话令牌、信令令牌、`hostPublicKey` 与 `hostCollisionCounter`；控制器公钥已注册时返回 409 `device_code_collision` |
| `POST /api/v1/web/signal-token` | 为浏览器临时身份签发 `/signal` 令牌；需 Cookie 与 `X-NyanDesk-Web: 1` |

- Web 登录失败统一返回 401 `login_failed`，不区分设备名或密钥错误；无任何已注册设备时仅接受兜底设备名 `xiaoluo114514QAQ`，首台设备注册后失效。
- Web 端点错误体为 `{"error":{"code":"...","message":"..."}}`（字符串码，与桌面桥接一致）；其余控制面端点仍使用数字 `ProtocolErrorCode`。
- 浏览器内核资源只供纯 Web 使用；Linux 桌面宿主不包含、不加载 `web-kernel/`。`web-kernel/` 同时包含 `kernel.json` 与 `THIRD_PARTY_LICENSES.txt`（随内核包分发的 MIT 许可声明）。

### Web 控制台会话链路

1. 浏览器为每次会话生成一次性 Ed25519 身份（仅内存），用 `POST /api/v1/web/sessions` 创建 `Pending` 会话；响应中的 `hostPublicKey` 由浏览器按 `hostCollisionCounter` 重算 9 位设备码并与用户输入比对，随后在 ND-HS/2 握手中钉扎该主机公钥。
2. 浏览器以 `GET /signal?token=...` 建连，发送 `signal.hello`（`role=controller`）、接收 `signal.hello_ack`，并用 `signal.ping` / `signal.pong` 测量 RTT。
3. 浏览器经 `signal.peer` 发送控制帧：`session.request`（含 `sessionId`、`permission`、`controllerDeviceCode`、`controllerPublicKey`，可选 WebRTC `offer`）、`session.candidate`、`session.hangup`；接收 `session.accept` / `session.answer`（可选 `answer` SDP 与 `hostPublicKey`）、`session.reject`、`session.hangup`、`session.candidate`。
4. 直连优先：若 `session.accept`/`session.answer` 携带 SDP answer，浏览器在 WebRTC data channel 上等待打开（超时默认 5 s）；打开后在该通道上执行 ND-HS/2。
5. 中继兜底：无 WebRTC 能力、直连失败或超时，浏览器用会话令牌调用 `POST /api/v1/relay/token?sessionId=...`，连接 `GET /relay?token=...`，在两段 WebSocket 之间由服务端原样转发密文；浏览器与主机在该通道上执行同一套 ND-HS/2 握手与 AES-256-GCM 帧，服务端只见密文与路由元数据。
6. 会话状态通过 `GET /api/v1/sessions/{id}` 轮询同步：`1/2`（Approved/Active）进入连接流程，`3` Rejected 显示对方拒绝，`4` Closed 显示会话已关闭，`5` Expired 显示会话已过期。主机拒绝后控制器令牌保留只读会话状态，但不能换取中继令牌或接入 `/data`、`/relay`。
7. 挂断发送 `session.hangup` 信令、加密 `DISCONNECT` 帧与 `DISCONNECT` 控制帧，并调用 `POST /api/v1/sessions/{id}/close` 关闭会话、撤销令牌与写入 `session.closed` 审计。
8. 信令 token 与 Web 会话失效后无法重连；浏览器内核包不包含任何预置密钥，临时私钥随会话结束清零。

### 隐藏管理后台（仅浏览器）

入口形如 `/admin/safe-{code}`，`code` 每次服务端启动随机生成且只写入服务端日志，主界面不提供任何链接。

| 方法与路径（相对入口） | 说明 |
|---|---|
| `GET /` | 管理后台页面（管理后台静态资源位于 `/assets/`） |
| `GET /api/session` | 管理会话状态（HttpOnly Cookie，默认 1 小时绝对过期） |
| `POST /api/login` | 使用服务器密钥登录；需 `X-NyanDesk-Web: 1`；按 IP 限流 |
| `POST /api/logout` | 撤销管理会话 |
| `GET /api/devices` | 已认证设备列表 |
| `POST /api/keys/reset` | 重置服务器密钥（新密钥仅返回一次；旧密钥、Web 会话与管理会话失效并续签当前管理会话） |
| `GET /api/audit?limit=&kind=&device=&session=` | 纯查询审计记录（`kind` 支持包含匹配）；不提供 WebSocket 或实时推送 |
| `GET /api/server-logs?limit=` | 读取服务端日志文件（`<data>/server.log`，不是审计记录）最近若干行 |
| `GET /api/server-logs/ws` | 服务器日志 WebSocket：连接后推送 `{"type":"ready"}` 与 `{"type":"log","line":"..."}`；页面离开/暂停关闭连接，无连接时服务端无后台推送任务 |

- 入口校验失败一律 404；携带 `NyanDeskHost` User-Agent 或 `X-NyanDesk-Host-Client` 头的请求一律 403；跨源 Origin 一律 403。
- Linux 桌面宿主本地不映射 `/admin*`（返回 403），且禁止通过宿主外链打开管理后台。

## 8. 实现约定（与上文细节差异）

- `diagnosticId` 为空时错误 JSON 省略该字段（不影响解析）。
- 控制面请求体上限 64 KiB；WebSocket 单消息上限 1 MiB；JSON 信封上限 256 KiB。
- HELLO 只校验 `protocol` 与 `deviceCode`（与令牌绑定比对），`publicKeyBase64` 暂不比对，`role` 仅记录。
- 认证类失败关闭码 1002/1007/1008；空闲超时以 1001 关闭并记录日志，不额外发送错误帧。
- 重复注册返回首次记录（不更新名称/平台）；登录成功清零该 IP+设备码的失败计数。
- 服务器版本来自程序集 InformationalVersion，发布脚本通过 `-p:Version` 注入。
