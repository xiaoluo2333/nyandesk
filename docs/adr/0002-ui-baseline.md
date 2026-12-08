# ADR-0002: UI 基准（Windows / Android）

- 状态：Accepted
- 日期：2026-12-08
- 相关：Spec §7、§16.7、§20、§28.9

## 决策

### Windows（M1 起，WinUI 3）

- 视觉与交互以 Spec §7、§20.2 设计 Token 为准：夜猫黑 `#0E1116`、猫眼青 `#35D6C8`、电光紫 `#7C5CFF`、肉球粉 `#FF8FB1`。
- 必须使用 WinUI 3 官方自定义标题栏路径：
  - `ExtendsContentIntoTitleBar = true`；
  - `Window.SetTitleBar(...)` 定义拖拽区；
  - 系统 caption buttons 保留原生命中行为，使用 `AppWindow.TitleBar.RightInset` 预留区域；
  - 不使用 `DwmExtendFrameIntoClientArea` 伪无边框方案。
- 标题栏高度 48 px（100% DPI），仅承载品牌、设备状态与纯文本，交互控件不放入拖拽区，避免自定义 hit-test 复杂度。
- 背景使用 Mica（`MicaBackdrop`）；主题跟随系统，支持浅色/深色。
- 主导航：首页、设备、会话（M1 占位）、文件（M1 占位）、设置、关于。M1 只交付首页/设备/设置/关于的可用页面。

### Android（M4）

- `spec_agent/NyanDesk-Android-Prototype.html` 为唯一视觉与交互基准（桃红 `#D93B6F` 浅色 / `#FF7C9C` 深色、底部四标签、会话页沉浸式）。
- `NyanDesk-Android-UI-Mockups.html` 仅作历史布局参考，不作为验收依据。
- 原型是设计稿，不是生产代码；M4 使用 .NET MAUI 重新实现，不复制 HTML/CSS/JS。
- Android 仅主控，不实现被控相关权限（MediaProjection/Accessibility）。

## M1 实现约束

- 所有用户可见文案中文优先，并提供 en-US 资源键；XAML 使用 `x:Uid`，禁止硬编码文案。
- 不使用第三方图标字体/CDN；图标使用内联 Path 或原创资源。
- M1 不实现会话画面、统计 HUD、连接信息悬浮窗（§28.9 属 M3/M4 验收）。
- 占位页面必须明确“未实现/后续里程碑”，不得展示伪造的连接、延迟或设备数据。

## 验收

- 主窗口无可见 Win32 标题栏；拖动、双击最大化、Snap Layouts、右键系统菜单、Alt+Space 正常。
- 100%–300% DPI 下 caption buttons 与标题栏文本不重叠。
- 首页在服务可用时显示 9 位设备码；服务不可用时显示明确错误态与重试，不显示随机/缓存伪码。

## 实现偏差（2026-12-08）

- WinUI 3 的 `Microsoft.Windows.ApplicationModel.Resources.ResourceLoader` 在 unpackaged 自包含模式启动时触发原生 stowed exception（0xC000027B）。因此：
  - XAML 文案继续使用 `x:Uid` + `Strings/{zh-CN,en-US}/Resources.resw`；
  - 代码侧文案使用 `Services/Strings.cs` 镜像表（仅 12 个键），文件内注明必须与 resw 同步。
- WinUI 生成的 `<TargetName>.pri` 不会自动进入 `dotnet publish` 输出；已在 `NyanDesk.Desktop.csproj` 增加 `CopyPriToPublishDirectory` target，缺失该文件会导致发布版启动即崩溃。
- 托盘使用 H.NotifyIcon.WinUI（MIT）；`ContextFlyout` 提供菜单，而不是旧版 WPF 的 `ContextMenu` 属性。
