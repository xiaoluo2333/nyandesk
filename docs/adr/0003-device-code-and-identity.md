# ADR-0003: 9 位设备码与设备身份

- 状态：Accepted
- 日期：2026-12-08
- 相关：Spec §6.2 F-001、§13.4、§14.4、§17.1

## 设备身份

- 首次启动生成 Ed25519 密钥对（RFC 8032）。实现使用 BouncyCastle.Cryptography（MIT），不自创密码学。
- 私钥只以 32 字节 seed 形式存在；存储优先级：
  1. TPM 2.0（CNG Platform Crypto Provider）——M1 未实现，M7 前补齐；
  2. DPAPI（`ProtectedData.Protect`，`DataProtectionScope.CurrentUser`，附加 entropy `NyanDesk/device-identity/v1`）——M1 默认。
- M1 文件位置：`%ProgramData%\NyanDesk\device-identity.bin`，由 `NyanDesk.Service`（LocalSystem）创建与读取；目录 ACL 仅 SYSTEM 与 Administrators。
- 文件内容仅为 DPAPI blob；明文结构为 `"NDID" | version(1) | collisionCounter(u32 BE) | seed(32) | publicKey(32)`，加载时校验公钥与 seed 派生结果一致。
- 禁止把私钥、seed、DPAPI blob 写入日志或诊断包。

## 设备码派生

输入：Ed25519 公钥 32 字节、`collisionCounter`（u32，默认 0）。

```text
prefix  = UTF8("NyanDesk/device-code/v1")
digest  = SHA-256(prefix || 0x00 || publicKey(32) || collisionCounter(u32 BE) || attempt(u8))
value   = BE_UInt64(digest[0..8])
limit   = 2^64 - (2^64 mod 1_000_000_000)
若 value >= limit：attempt++ 重算（最多 255 次，仍失败则 collisionCounter++ 重来）
否则 code = value mod 1_000_000_000
```

- 结果范围 `0..999_999_999`，允许前导零，固定 9 位十进制。
- 显示格式：`123-456-789`（3-3-3）；存储/协议中使用无分隔符的 9 位字符串或整数。
- 设备码是公开标识，不是密码，可打印、可出现在地址簿；二维码入口已按 ADR-0005 移除。
- 冲突处理：服务端注册返回冲突时 `collisionCounter++` 并持久化，重新派生；本地 M1 仅支持读取已持久化的计数器。

## 二维码（已移除）

二维码载荷、QRCoder 渲染与首页入口已按 [ADR-0005](0005-remove-qr-pairing-server-key-login.md) 移除。设备码与设备身份保留，继续用于远程连接定位与 M3 设备认证。

## 测试要求

- RFC 8032 测试向量（空消息与单字节消息）签名/验签通过，篡改签名失败。
- 设备码：确定性、前导零、9 位边界、`collisionCounter` 改变导致码变化、拒绝采样分支可达且不产生越界值。
- DPAPI：保存/加载往返、密文中不出现 seed 明文、损坏文件被拒绝。

## 未决

- TPM 优先路径（CNG `NCrypt`）与跨账户迁移策略；M1 采用 DPAPI 并在 Spec §24.2 记录。
