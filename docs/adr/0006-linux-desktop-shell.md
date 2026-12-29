# ADR-0006: Linux 桌面壳技术选型

- 状态：Accepted（2026-12-21 修订：GTK3/WebKit2GTK 原生宿主 + 共享 Web 前端，移除 Avalonia）
- 日期：2026-12-14（初版）；2026-12-21（修订）
- 相关：Spec §4.1、§5.3、§21.1、ADR-0001（依赖 allowlist）、ADR-0002（UI 基线）

## 背景

Windows 壳使用 WinUI 3 / Windows App SDK，该技术栈仅支持 Windows，无法在 Linux 上构建或运行。Linux 需要自己的桌面壳，但领域逻辑（设备身份、服务器登录、协议、会话编排）必须与 Windows 共用，不能分叉。

初版曾选择 Avalonia（MIT）实现 Linux 桌面壳。随后项目新增了 TypeScript + Vite 共享 Web 前端（`web/`），同时服务 Linux 宿主与 Web 远程控制台；继续维护一套 Avalonia XAML 会形成两套 UI 实现，与“同一套界面、业务逻辑只有一套”的目标冲突。

## 候选方案

| 方案 | 许可 | 优点 | 缺点 |
|---|---|---|---|
| **GTK3 + WebKit2GTK + 本地 Kestrel 桥接** | GTK3 / WebKit2GTK 为系统动态库（LGPL-2.1+ / BSD 系）；.NET 宿主为本项目 Apache-2.0 | 复用共享 Web 前端；原生窗口；不引入 Electron/Chromium；.NET 宿主继续复用 Core/IPC/Client；系统库不随产物分发 | 需要目标桌面安装 GTK3 与 WebKit2GTK 运行库；GTK/WebKit 通过 P/Invoke 调用，需要版本探测与回退 |
| Avalonia | MIT | 成熟跨平台 .NET UI；单进程、无 WebView 依赖 | 需要另写一套 XAML UI；与 Web 远程界面重复；依赖树约 10 MB |
| Uno Platform | Apache-2.0 | 理论上复用 WinUI XAML | Linux 后端弱于 Avalonia；依赖更重；版本升级风险高 |
| GTK4 + Gir.Core | LGPL-2.1 | 与 Linux 桌面集成自然 | LGPL 托管组件进入依赖树，触碰 allowlist 红线，排除 |
| Electron / Tauri | MIT | 生态大 | Chromium/WebView 体积与安全面过大；Electron 违反最小依赖原则 |

## 决定

采用 **GTK3 + WebKit2GTK 原生宿主 + 本地 Kestrel 桥接 + 共享 Web 前端**，项目仍为 `NyanDesk.Shell.Linux`（.NET 10，无 Avalonia 依赖）：

- 宿主进程启动本地 Kestrel，仅监听 `127.0.0.1` 随机端口；提供打包在 `host/web/` 的 TypeScript/Vite 前端静态资源。
- 页面注入一次性 bootstrap 令牌（`window.__NYANDESK_HOST__`），桥接 API（`/host/api/*`）校验 Host/Origin/Sec-Fetch-Site 与令牌；只监听回环地址，不暴露到网络。
- 桥接层复用 `NyanDesk.Core` / `NyanDesk.Ipc` / `NyanDesk.Client`：
  - 设备码、本地服务连接状态与服务器登录态来自 Unix 域套接字 IPC；
  - 服务器健康检查由 `NyanDeskServerClient` 使用临时内存身份完成，不读取私钥；
  - 服务器密钥只交给本地服务校验/保存，桥接响应只返回掩码与指纹，不回传明文。
- 原生窗口通过 P/Invoke 调用 `libgtk-3.so.0`、`libgobject-2.0.so.0` 与 `libwebkit2gtk-4.1.so.0`（兼容 4.0）；加载失败或缺少运行库时打印原因并回退为浏览器访问同一回环地址。
- 前端只负责展示与交互；解码、采集、加密等性能敏感路径仍在 .NET / C++ 中实现，不下放到 JavaScript。
- 纯 Web 版与 Linux 版共用同一份 `web/dist`；前端后端访问统一收敛到 `NyanDeskTransport`（`web/src/api/transport.ts`），宿主/浏览器只替换传输适配器。纯 Web 版入口按版本下载并缓存“代码包”（Cache API，版本变化自动失效），下载完成后进度归零并刷新；Linux 宿主跳过该步骤。
- 传输抽象同时固定连接路径为「直连优先、中继兜底」（`connectionPlan`）：优先 P2P 直连，只有打洞/直连失败才回落中继；中继零知识、只转发密文不解密。纯 Web 版正常情况下在浏览器本地运行缓存内核，不经过远程后端；Linux 版由 .NET 宿主调用 Windows 内核。
- 云端只承担发现/信令与直连失败时的零知识中转，不承载业务逻辑；Web 版与 Windows/C 版一样以本地实现为主。Linux 宿主不得加载或执行 Web 内核代码包（`requiresWebKernel=false`），必须经本地桥接调用 .NET 内核。
- `NyanDesk.Server` 托管共享 `web/dist` 到 `/app/`，提供 Web 会话/登录/登出/设备列表与版本化内核清单；纯 Web 的代码包由 Service Worker 在刷新后从 Cache Storage 提供，Linux 宿主产物不包含 `web-kernel/`。
- 管理后台使用独立随机入口 `/admin/safe-{code}`（只写服务端日志）与独立静态资源，登录复用服务器密钥；审计日志页为纯查询，服务器日志页读取 `<data>/server.log` 并提供 WebSocket 实时推送/暂停恢复/落后自动刷新。Linux 宿主产物不包含管理后台，HostBridge 拒绝 `/admin*`/后台外链，WebView 标记 `NyanDeskHost`，服务端对宿主请求直接 403。共享前端与管理后台均采用浅色工作台视觉，信息架构见 [UI-INFORMATION-ARCHITECTURE.md](../UI-INFORMATION-ARCHITECTURE.md)。
- 宿主设置内提供独立日志标签页，通过 `GET /host/api/logs` 读取 `<data>/host.log`（非 IPC 推送），支持暂停/继续、清空视图与等级过滤；`--debug` 时宿主日志最低等级为 ALL（含 Debug/Trace）。
- 系统动态库不随发布产物分发，不属于 NuGet/npm 依赖树；GTK3（LGPL-2.1+）与 WebKit2GTK（LGPL-2.1+ / BSD 系）均非 GPL/AGPL。新增托管依赖仍受 ADR-0001 allowlist 约束。

## 后果

- Linux 与 Web 远程控制台共用同一套前端与文案，UI 回归面收敛；Windows 端 WinUI 3 保持不变。
- 需要目标桌面提供 GTK3 与 WebKit2GTK 4.1 运行库（Debian/Ubuntu：`libgtk-3-0`、`libwebkit2gtk-4.1-0`）。
- 需要在 CI/云桌面做真实窗口启动与截图冒烟；无显示环境可用 `--no-window` 仅提供回环 Web UI。
- 托盘（StatusNotifierItem）、Wayland 置顶与 Linux 采集预览仍未实现，界面只展示真实字段与状态，不写功能自述或验收说明。

## 未决

- 托盘（StatusNotifierItem）是否首版支持。
- Wayland 下全局快捷键与窗口置顶的支持范围。
- 是否需要在 Linux 壳内嵌采集预览（依赖 Linux 采集方案）。
