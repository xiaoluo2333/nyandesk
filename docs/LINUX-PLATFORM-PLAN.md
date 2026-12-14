# 切片 1 计划：Linux 平台适配层（服务宿主 / IPC / 路径与权限）

> 状态：实施中（2026-12-14）。上游基线 `main@e99e870`。按 Spec §21.1/§27.2/§28.1 与 ADR-0004 执行。

## 目标

让 `NyanDesk.Service` 与手机/桌面壳共享的 `Core`、`Ipc` 在 Linux 上原生构建、运行、可自动化验证，同时不改变 Windows 行为；领域代码不分叉。

## 设计

1. **单一 IPC 服务实现 + 传输适配**
   - `IpcServer`（跨平台）：接受循环、并发槽位、HMAC 握手、消息分发（现 `IpcPipeServer` 全部逻辑）。
   - `IpcChannelListener`（internal）：`AcceptAsync` 返回连接（流 + 对端身份校验回调）。
     - `NamedPipeListener`（Windows）：`NamedPipeServerStreamAcl` + `GetImpersonationUserName`。
     - `UnixSocketListener`（Linux）：Unix 域套接字 + `SO_PEERCRED`（同 uid / root / 可选组）。
   - `IpcServerEndpoint` 决定使用哪种监听器；客户端同理由 `IpcClientConnection.ConnectAsync(endpoint, ...)` 分流。
   - 安全语义保持：先握手再校验对端身份；Unix 套接字 0600，目录 0700。

2. **服务宿主**
   - `NyanDesk.Service` 改为多目标 `net10.0;net10.0-windows`：Linux 用 `net10.0` 产物，Windows 保留 `net10.0-windows` 与现有 ACL 代码（`#if WINDOWS`）。
   - Windows：`AddWindowsService()`；Linux：普通 `IHost`（systemd `Type=simple`，不新增 NuGet 依赖）。
   - 诊断 CLI（`--print-identity`/`--query-*`/`--console`）两端可用。

3. **路径与权限**
   - `ProgramDataLayout` → `ServiceDataLayout`：
     - Windows：`%ProgramData%\NyanDesk`，DACL（SYSTEM/Administrators/当前账户）。
     - Linux：root 为 `/var/lib/nyandesk`，非 root 为 `$XDG_DATA_HOME/nyandesk`（回退 `~/.local/share/nyandesk`）；目录 0750、密钥目录 0700。
   - 密钥存储：Windows DPAPI；Linux `SecretStoreFactory` + `FileMasterKeyProvider`（`<root>/secrets/master.key`，0600）。

4. **构建与产物**
   - `build/linux_build.sh`：要求工作区干净、读取 6 位短哈希，发布到 `dist_linux/<version>/service/`，生成 `provenance.json` 与 `sha256sums.txt`；预留 `dist_server/<version>/`。
   - `NyanDesk.Linux.slnf` 解决方案筛选器，避免 Linux 上构建 WinUI/原生项目。

## 涉及文件

- 新增：`src/NyanDesk.Ipc/IpcServer.cs`、`IpcChannelListener.cs`、`Channels/NamedPipeListener.cs`、`Channels/UnixSocketListener.cs`（删除 `IpcPipeServer.cs`）
- 修改：`src/NyanDesk.Ipc/IpcClientConnection.cs`、`UnixIdentity.cs`、`UnixPeerCredentials.cs`
- 修改：`src/NyanDesk.Service/NyanDesk.Service.csproj`、`Program.cs`、`IpcServerHostedService.cs`、`ProgramDataLayout.cs`（重命名/改造）
- 新增：`build/linux_build.sh`、`build/systemd/nyandesk.service`、`NyanDesk.Linux.slnf`
- 测试：`tests/NyanDesk.Ipc.Tests`（改为按平台自动选择管道/套接字）、`tests/NyanDesk.Service.Tests`（跨平台数据目录 + 存储选择）

## 测试

- 单元：`IpcServerEndpoint` 路径解析、`ServiceDataLayout` 两平台布局、加密存储读写/篡改检测（已有）、密钥文件 0600。
- 集成：同一套 IPC 用例在 Linux 上跑 Unix 套接字（身份/Ping/登录登出/未知类型/并发/错误映射/停止幂等）。
- 端到端（云桌面）：后台启动 `NyanDesk.Service --console`，用 `--query-identity`、`--query-server-login` 验证真实 IPC；`stat` 校验套接字与密钥文件权限。

## 风险

| 风险 | 处置 |
|---|---|
| 重构 `IpcPipeServer` 引入 Windows 回归 | 保留原握手/ACL/身份校验顺序；Windows CI 跑同一套集成测试 |
| Linux 无法运行 Windows 目标的项目 | 多目标 TFM + `EnableWindowsTargeting` 仅做编译校验；CI 负责真实 Windows 构建 |
| 套接字残留导致二次启动失败 | 启动前检测并删除仅属于当前用户的陈旧 socket；退出时清理 |
| 容器内无 systemd | unit 文件只做静态校验（`systemd-analyze verify` 可用则校验），运行验证用控制台宿主 |
| 权限过宽 | 目录 0700/0750、socket 0600、密钥 0600，测试断言 |
