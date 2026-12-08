# ADR-0004: 本地 IPC 协议（命名管道）

- 状态：Accepted
- 日期：2026-12-08
- 相关：Spec §5.3、§7.5、§17.1、§17.3

## 范围

M1 仅用于 `NyanDesk.Desktop`（Medium IL）与 `NyanDesk.Service`（LocalSystem）之间的设备身份查询与健康检查。不承载远程会话、输入或文件。

## 传输与 ACL

- 管道名：`NyanDesk.Service.v1`。
- `NamedPipeServerStreamAcl.Create`，`PipeDirection.InOut`、字节模式、异步、最多 4 个实例。
- ACL：
  - `SYSTEM`、`Administrators`：完全控制；
  - `Authenticated Users`：读写（仅本地；管道不暴露网络）；
  - 当前服务账户：完全控制（仅它可创建新的管道实例，防止本地用户冒充服务端点）；
  - `NetworkSid`：显式拒绝。
- 服务端在接受连接后调用 `GetImpersonationUserName()`，为空则立即断开；不记录用户名（仅记录拒绝事件计数）。
  - 必须先读取客户端的 `Hello`（至少一次管道写入），否则 Windows 返回 `ERROR_CANNOT_IMPERSONATE`（1368）。因此身份检查发生在握手读取之后、任何已认证请求之前。
- 单连接时限：握手 10 s，空闲 30 s；超时断开。

## 帧格式（本地）

| 字段 | 长度 | 说明 |
|---|---|---|
| Magic | 2 B | `0x4E 0x44`（"ND"） |
| Version | 1 B | `1` |
| Type | 1 B | 消息类型 |
| PayloadLen | 4 B | 大端 u32，上限 1 MiB |

- 握手完成后，每条消息 = 帧头 + 负载 + `HMAC-SHA256` 32 字节 tag；tag 覆盖帧头与负载。
- 负载上限 1 MiB（对齐 Spec §17.1 最大控制消息）；超限立即断开并记录。
- 未识别 `Type` 返回 `Error` 帧（不崩溃、不断开），`Error` 负载为 UTF-8 JSON `{"code":"...","message":"..."}`，不含敏感信息。
- 所有长度/边界检查在分配内存前完成；拒绝截断帧。

## 握手

```text
Client -> Server : Hello     payload = clientNonce(16)
Server -> Client : HelloAck  payload = serverNonce(16)
sessionKey = HKDF-SHA256(ikm = clientNonce || serverNonce,
                         salt = UTF8("NyanDesk/IPC/v1"),
                         info = UTF8("session-key"), length = 32)
```

- `Hello`/`HelloAck` 不带 HMAC；之后的每条消息必须带 HMAC。
- 会话密钥不落盘、不写日志；连接结束即丢弃。
- 安全边界：本协议的身份认证依赖命名管道 ACL + 本地 SID 校验。HMAC 提供消息完整性与损坏检测。M1 不宣称 IPC 能抵御本机管理员或内核级恶意软件（Spec §4.4）。
- 后续里程碑：绑定设备公钥签名/Windows Hello，替换纯 ACL 信任模型（记录为 M3 前评审项）。

## 消息类型

| Type | 名称 | 方向 | 负载 |
|---|---|---|---|
| `0x01` | Hello | C→S | 16 B nonce |
| `0x02` | HelloAck | S→C | 16 B nonce |
| `0x10` | GetIdentity | C→S | 空 |
| `0x11` | IdentityResult | S→C | JSON：`deviceCode`、`publicKey`(base64)、`fingerprint`(hex)、`collisionCounter` |
| `0x12` | Ping | C→S | 空 |
| `0x13` | Pong | S→C | 空 |
| `0x7F` | Error | S→C | JSON `{code,message}` |

- `deviceCode` 为 0..999999999 的整数；显示格式化在客户端完成。
- 服务端只在身份加载成功时返回 `IdentityResult`；失败返回 `Error`，错误码固定为 `identity_unavailable`，不泄露文件路径或密钥细节。

## 测试要求

- 编解码往返、坏 magic/version、超长、截断、超大负载拒绝。
- HMAC：篡改帧头/负载/tag 均拒绝；常数时间比较。
- 命名管道集成：握手成功、GetIdentity 返回稳定设备码、未知类型返回 Error、错误 HMAC 断开。
- 并发：至少 2 个客户端同时查询不串包。

## 风险

- `Authenticated Users` 读写意味着同机其他标准用户可查询设备码（设备码是公开标识，可接受）；但不得在 M1 通过 IPC 暴露私钥或验证码。
- Windows 10 上 `NamedPipeServerStreamAcl` 行为需在 M2 前回归验证。
