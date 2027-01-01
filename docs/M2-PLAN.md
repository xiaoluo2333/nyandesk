# M2 计划：采集与编码

- 状态：进行中
- 日期：2026-12-09
- 依据：Spec §22.3、§8、§9、§19
- 前置：M1 已收口（自动化证据见 [M1-ACCEPTANCE](M1-ACCEPTANCE.md)；管理员/视觉人工项已登记，不阻塞）

## 目标

在不引入内核驱动、不复制 copyleft 代码的前提下，建立 Windows 采集与编码流水线：

1. DXGI Desktop Duplication / WGC / GDI 采集抽象，多显示器与光标元数据。
2. Media Foundation 硬件编码；软件 H.264/VP9/AV1 回退（按可用性）。
3. 本地预览窗口、性能 HUD、采集/编码统计。
4. 失败矩阵、ACCESS_LOST 恢复、显示器热插拔、分辨率/DPI 变化。

M2 退出以 Spec §22.3 为准：1080p60 本地预览 30 分钟稳定；1440p120 在硬件允许时运行；100 次分辨率切换/热插拔不崩溃；性能达到 §19 预算的 80%。

## 技术定位（本仓库现状）

- C#/.NET：WinUI 3 UI、Core 领域模型、IPC、Windows 服务、测试与打包。
- C++20（MSVC）：M2 起负责采集/编码原生层；首个切片为 `NyanDesk.Capture` 静态库 + 桌面采集探针。
- 不引入 Rust/Go/Python 运行时；不引入 GPL/AGPL；不引入内核驱动或专有采集 SDK。

## 切片计划

### M2-1 原生构建骨架 + 显示器枚举 + DXGI 单帧采集（本次）

**文件**

- `src/native/CMakeLists.txt`
- `src/native/NyanDesk.Capture/CMakeLists.txt`
- `src/native/NyanDesk.Capture/include/nyandesk/capture/display_capture.h`
- `src/native/NyanDesk.Capture/src/display_capture.cpp`
- `src/native/NyanDesk.Capture/cli/main.cpp`
- `build/native_build.ps1`
- `docs/M2-PLAN.md`

**内容**

- DXGI 适配器/输出枚举，输出设备名、分辨率、桌面坐标、主屏标记。
- `IDXGIOutput1::DuplicateOutput` 单帧 BGRA 捕获；`DXGI_ERROR_ACCESS_LOST`、`DXGI_ERROR_UNSUPPORTED` 结构化返回。
- CLI：`NyanDesk.CaptureProbe --list`、`--capture <index> <bmp>`。
- `/W4 /WX`、C++20、RAII、`Microsoft::WRL::ComPtr`。

**测试**

- 构建成功（MSVC v145 + Windows SDK 10.0.26100）。
- `--list` 在开发机输出至少一个显示器。
- `--capture 0` 生成有效 BMP（宽度/高度/文件大小校验）。
- 在无显示/远程会话下返回 `NoDisplays` 或 `DeviceError`，不崩溃。

**风险**

- 开发机为单 GPU/混合 GPU，枚举顺序与主屏标记可能因环境而异。
- DXGI 复制在 RDP/虚拟机/受保护内容上可能返回 `Unsupported` 或黑屏；必须显式返回状态，不伪造帧。
- 首次 `AcquireNextFrame` 可能超时；CLI 以 1 秒超时返回 `Timeout`。

### M2-2 多显示器、光标与热插拔

- 增加 `DisplayTopology` 快照与变化检测（`IDXGIFactory1::IsCurrent`）。
- `DXGI_OUTDUPL_FRAME_INFO` 光标指针形状/位置元数据；不把光标烧进桌面帧。
- 分辨率/DPI/刷新率变化时重建 duplication；100 次切换压力测试。
- 文件：`display_topology.*`、`cursor_metadata.*`；测试：C++ 单元测试 + CLI `--soak`。

### M2-3 WGC 与 GDI 回退

- WGC（`Windows.Graphics.Capture`）用于窗口/受保护内容与 DXGI 失败场景。
- GDI `BitBlt` 作为最后回退（低帧率，明确标注）。
- 能力矩阵：DXGI / WGC / GDI 选择与降级原因。
- 风险：WGC 需要 WinRT 初始化与图形会话；UAC/安全桌面不在 M2 范围。

### M2-4 Media Foundation 编码

- H.264 硬件 MFT 优先；`MFT_ENUM_FLAG_HARDWARE`，失败回退软件。
- 输入 NV12/BGRA 转换；关键帧/码率/帧率控制；编码统计。
- 软件 VP9/AV1 仅在可用且许可证/性能满足时接入；不在 M2 引入 FFmpeg。
- 测试：1080p60 30 分钟、码率/帧率/延迟采样；编码器缺失时不崩溃。

### M2-5 C# 互操作与本地预览

- 稳定 C ABI（`NyanDeskCapture*`）导出；C# `LibraryImport` 封装。
- WinUI 3 本地预览窗口（SwapChainPanel 或 WriteableBitmap 首版）。
- 性能 HUD：FPS、帧时间、采集/编码 ms、分辨率、色度。
- 测试：托管集成测试 + 发布版 UIA/截图；预览 30 分钟稳定。

### M2-6 失败矩阵与验收

- 覆盖：RDP、锁屏、UAC、显示器拔插、驱动重置、GPU 切换、受保护内容。
- 自动化压力脚本 + 人工矩阵记录；更新威胁模型与第三方声明。
- 退出标准逐项对照 Spec §22.3。

## 许可与安全

- 仅使用 Windows SDK / MSVC / Media Foundation（平台 SDK 例外）；不新增第三方原生库。
- 采集层不记录画面内容；日志只含显示器 ID、分辨率、状态码。
- 不注入游戏/受保护进程，不绕过 DRM；受保护内容黑屏是明确限制。
- 零内核驱动约束不变。

## 本次交付状态

- M2-1 代码与构建脚本落地。
- 构建：`pwsh build/native_build.ps1`，MSVC 19.51 / Windows SDK 10.0.26100，`/W4 /WX` 通过。
- 枚举：开发机 `AMD Radeon 780M Graphics`，`\\.\DISPLAY1`，1707×1067 逻辑坐标，primary=true。
- 采集：`--capture 0` 返回 `status=ok`，生成 2560×1600 BGRA BMP（16,384,054 字节），头部/尺寸校验通过。
- M2-2 多显示器/光标/热插拔、M2-3 WGC/GDI、M2-4 编码、M2-5 预览待后续切片。
- M1 的人工验收项继续记录在 M1-ACCEPTANCE，不阻塞 M2。

### 采集源 / 输入后端接口预留与无显示器降级（0.4.9-alpha）

- 新增 `NyanDesk.Kernel`：`ICaptureSource`（DXGI 桌面复制、Windows.Graphics.Capture、虚拟显示器、Headless 合成器）、`IInputInjectionBackend`（SendInput、虚拟 HID 驱动、特权服务）、`IOptionalDriverAdapter` 及薄适配接口；按序探测并输出统一位置/分辨率/帧/显式失败原因。
- 新增 `NyanDesk.Kernel.Windows`：DXGI（经 `NyanDesk.Capture` C ABI 桥接）、Windows.Graphics.Capture、SendInput 与 Windows 组合根；Agent `--describe` / `--probe-kernel` 可输出探测结果。上述 Windows 专属实现已在 Windows 真机验收通过：DXGI 与 Windows.Graphics.Capture 首帧均为 2560×1600、显示器枚举与系统一致、SendInput 可逆注入通过；UI 与采集源标签标注「Windows 已验证」，失败时保留功能并显示结构化原因（见 [Windows 真机验收](WINDOWS-ACCEPTANCE.md)）。
- 无显示器降级：启动时按序探测，失败原因结构化（不抛裸异常）；仅 Headless 合成器可用时 UI 显示「无显示器，仅画面」，无可用画面源时显示「无可用画面」及逐源原因；`NYANDESK_HEADLESS=off` 可关闭软件合成回退。HostBridge `/host/api/status` 新增 `capture` 状态，设置 → 诊断新增「采集与输入」卡片，首页预览显示降级原因。
- 驱动策略：主安装包零内核驱动，驱动一律作为可选组件由用户自行安装；仅接入宽松许可（MIT/BSD/Apache-2.0），GPL/AGPL（Sunshine 等）只参考思路不复制代码。
- 无显示器解决方式：HDMI/DP 假负载、Windows EDID 覆盖、Linux `vkms` 或 headless 合成器；详见 [架构摘要](ARCHITECTURE-SUMMARY.md) 与 README。
- 测试：`NyanDesk.Kernel.Tests` 12 项、`CaptureBridgeTests` 4 项、前端 `capture.test.ts` 5 项；Windows 侧运行已在 Windows 真机验收通过（DXGI/WGC 首帧、显示器枚举、SendInput 可逆注入、结构化失败原因），证据与脚本见 [Windows 真机验收](WINDOWS-ACCEPTANCE.md)。
