# ADR-0006: Linux 桌面壳技术选型

- 状态：Accepted（2026-12-14 实现并验证）
- 日期：2026-12-14
- 相关：Spec §4.1、§5.3、§21.1、ADR-0002（UI 基线）

## 背景

Windows 壳使用 WinUI 3 / Windows App SDK，该技术栈仅支持 Windows，无法在 Linux 上构建或运行。Linux 需要自己的桌面壳，但领域逻辑（设备身份、服务器登录、协议、会话编排）必须与 Windows 共用，不能分叉。

## 候选方案

| 方案 | 许可 | 优点 | 缺点 |
|---|---|---|---|
| **Avalonia** | MIT | 成熟跨平台 .NET UI；XAML + MVVM，与 WinUI 概念接近；Linux 原生窗口（X11/Wayland）；单进程、无浏览器依赖；可与 Core 直接同进程 | 非 WinUI 兼容层，XAML 需另写；引入约 10 MB 依赖树；主题需与 Windows 版对齐 |
| Uno Platform | Apache-2.0 | 复用 WinUI XAML 语法，理论上 Windows/Linux 共用 UI 代码 | Linux 走 Skia 后端，平台支持与调试体验弱于 Avalonia；依赖更重；版本升级风险高 |
| GTK4 + Gir.Core | LGPL-2.1 | 与 Linux 桌面集成最自然 | LGPL 组件进入依赖树，触碰 allowlist 红线，直接排除 |
| 本地 Web UI（Kestrel + 浏览器） | MIT（框架内） | 零新 GUI 依赖；可复用 Web 主控代码 | 不是桌面应用形态；多一个本地端口与浏览器进程；与“桌面壳”定位不符 |
| Electron / Tauri | MIT | 生态大 | Chromium/WebView 体积与安全面过大；违反最小依赖原则 |

## 决定

采用 **Avalonia**（MIT）实现 Linux 桌面壳，作为独立项目 `NyanDesk.Shell.Linux`，仅依赖 `NyanDesk.Core`、`NyanDesk.Protocol`、`NyanDesk.Ipc` 与 `NyanDesk.Client`：

- 壳层只做展示与输入，不含业务规则；所有状态经本地 IPC（Unix 域套接字）或服务端协议获取。
- 密钥不出服务；壳只显示设备码、服务器地址掩码与登录态。
- Windows 壳继续使用 WinUI 3，不共享 XAML；共享的是 ViewModel 契约与文案资源，后续按需抽取。
- 新增依赖需登记 license allowlist、THIRD_PARTY_NOTICES 与 SBOM。

## 后果

- 需要在 CI 增加 Linux GUI 冒烟（Xvfb + 截图）与依赖许可检查。
- 两套壳的视觉一致性靠设计令牌（颜色、间距、字号）约束，不做代码级复用。
- 若 Avalonia 在目标发行版出现兼容问题，回退方案是 Uno Platform（同为 MIT/Apache-2.0 区间），不影响 Core/协议层。

## 未决

- 托盘（StatusNotifierItem）是否首版支持。
- Wayland 下全局快捷键与窗口置顶的支持范围。
- 是否需要在 Linux 壳内嵌采集预览（依赖 Linux 采集方案）。
