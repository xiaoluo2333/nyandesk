# NyanDesk 喵桌

## 远程桌面 / 游戏串流系统 — 产品与技术规格书

| 项 | 内容 |
|---|---|
| 文档版本 | Spec v2.2 |
| 日期 | 2026-12-08 |
| 状态 | 待评审（Review）；v2.2 增加仓库地址与 Apache-2.0 许可；增加 Android 隐藏调试设置、PC `--debug` 调试页与 `--debugcli`（含手机日志中转） |
| 产品代号 | NyanDesk / 喵桌 |
| 仓库地址 | https://github.com/xiaoluo2333/nyandesk |
| 目标平台 | Windows 10/11（WinUI 3）、Android（仅主控）、Web（主控/查看） |
| 服务端 | 自托管信令 + 中转 + STUN/TURN + Web 托管 |
| 主要语言 | C# / .NET 10、C++20（MSVC）、TypeScript（Web 前端） |
| 文档许可 | CC BY 4.0 |
| 代码许可 | Apache-2.0（已选定，见 LICENSE） |
| 文档用途 | 人类评审 + 直接作为 AI 编码 Agent 的执行提示词 |

**交付物：**

- `NyanDesk-SPEC.md`：本规格书（含 AI Agent 提示词包）。
- `NyanDesk-Android-UI-Mockups.html`：Android 主控端 4 套极简布局 + 我的页样式对照（自包含、可交互、无外部资源）。
- `NyanDesk-Android-Prototype.html`：Android 主控端完整交互原型：设备、远程、发现、我的、设置、安全、关于、服务器设置、会话、会话设置、连接信息、文件传输与横屏（单文件、桃红浅/深色）。
- `README.md`：项目说明、仓库地址、许可、第三方文字引用与 CC 声明模板。
- `LICENSE`：Apache License 2.0 全文。

---

# 0. 文档使用说明与 AI Agent 元指令

## 0.1 这份文档是什么

这是一份“规格书 + 执行提示词”的混合文档。它同时服务两类读者：

1. **人类产品负责人**：用于确认产品边界、功能优先级、安全取舍、UI 方向。
2. **AI 编码 Agent**：用于在无人值守或半自动模式下，按里程碑实现项目。文档中的“必须 / 应当 / 可以”按 RFC 2119 语义理解：
   - **必须（MUST）**：不满足即视为不合格。
   - **应当（SHOULD）**：默认执行；偏离时必须在实现说明中给出理由。
   - **可以（MAY）**：可选能力，不得影响 P0 交付。

## 0.2 给 AI Agent 的主提示词（可直接复制）

```text
你是 NyanDesk（喵桌）项目的实现 Agent。你的任务不是“生成一个 demo”，而是按 /workspace/NyanDesk-SPEC.md 逐里程碑交付可运行、可测试、可审计的生产级代码。

【项目目标】
构建一套自托管、端到端加密、低延迟的远程桌面与游戏串流系统：
- Windows 被控端 + 主控端（WinUI 3，Windows 11 风格，禁用 Win32 标题栏）
- Android 主控端（仅主控，不做被控）
- Web 主控端（WebCodecs + WebTransport，WebSocket 回退）
- 自托管服务器：信令、QUIC/WebTransport 中转、STUN/TURN、Web 静态托管
- P0：远控 + 游戏串流优先；P1：办公与运维；P2：企业能力

【硬性约束】
1. 语言：C# / .NET 10、C++20（MSVC）、TypeScript。不得引入 Rust/Go/Python 作为运行时依赖。
2. 界面：Windows 端必须使用 WinUI 3 + Windows App SDK 2.x；必须 ExtendsContentIntoTitleBar + AppWindowTitleBar 自定义标题栏；禁止可见的 Win32 系统标题栏。
3. 采集：严格宽松协议栈。只用 DXGI Desktop Duplication、Windows Graphics Capture、GDI BitBlt 兜底；编码只用 Media Foundation + 宽松许可软件编码器。禁止 NVFBC / NVIDIA Capture SDK / 任何专有 Capture SDK。
4. 内核：零内核驱动。禁止 IddCx 虚拟显示驱动、禁止 ViGEmBus、禁止任何 .sys。虚拟屏/隐私屏驱动/虚拟手柄均不做。
5. 安全：应用层端到端加密；中转服务器零知识；设备密钥优先 TPM；登录/控制面使用抗量子混合套件；数据面使用性能优先的 AEAD；禁止自创密码学原语。
6. 许可证：只允许 MIT / BSD-2 / BSD-3 / Apache-2.0 / ISC / CC0 / Unlicense / MS-PL / Zlib / 公有领域。禁止 GPL / AGPL / LGPL / SSPL / RSALv2 / BUSL / Commons Clause / 专有 SDK。平台 SDK（Windows App SDK、Windows SDK、.NET、Android SDK、MSVC 运行库）是唯一例外。
7. 禁止从 RustDesk（AGPL）、Sunshine/Moonlight（GPL）、TigerVNC（GPL）、noVNC（MPL）等 copyleft 项目复制任何代码。只能参考公开的功能描述与协议思想，必须 clean-room 实现。
8. 禁止任何反作弊绕过、DRM 绕过、隐藏式远控、UAC 静默提权、凭据窃取、键盘记录器行为。
9. 禁止默认遥测、默认云依赖、默认第三方分析脚本。
10. 禁止把密钥、验证码、令牌、屏幕内容写入日志。

【工作方式】
- 先读完整 Spec，再输出“本轮实现计划”：目标、涉及文件、测试、风险。
- 按里程碑垂直切片实现，一次只做一个可验收的切片；不要一次性铺开整个仓库。
- 每个切片必须包含：实现、单元测试、集成测试（可运行）、失败路径、日志、指标、文档更新。
- 新增依赖前必须查许可证；不满足 allowlist 就停止并说明，不得擅自替换。
- 所有公共协议字段、错误码、状态机必须先更新 Spec/协议表，再写实现。
- 遇到歧义先提问；无法提问时，选择最保守、最安全、最可回滚的方案，并在交付说明中标注假设。
- 代码标识符、注释、提交信息用英文；用户可见文案用 zh-CN，并提供 en-US 资源键。
- 提交信息使用 Conventional Commits；每个 PR 只做一件事；禁止提交构建产物、密钥、证书私钥、测试抓包中的隐私数据。

【完成定义（DoD）】
- 能在干净机器上按文档构建、安装、卸载。
- 关键路径有自动化测试；安全边界有负向测试。
- 性能达到 Spec §19 的预算；不达标必须给出测量数据与优化计划。
- 没有未登记许可证的依赖；THIRD_PARTY_NOTICES 完整。
- 没有内核驱动、没有专有 SDK、没有 Win32 标题栏。
- 代码通过格式、静态分析、依赖漏洞扫描。
```

## 0.3 Agent 的里程碑执行顺序

| 里程碑 | 交付物 | 退出条件 |
|---|---|---|
| M0 | 规格冻结、许可证清单、威胁模型、UI 方案选定 | 人类确认 Spec v1.0；依赖 allowlist 通过 |
| M1 | 仓库骨架、WinUI 3 壳、自定义标题栏、服务安装、9 位设备码 | 干净 Windows 11 安装后可启动、可显示设备码、无 Win32 标题栏 |
| M2 | DXGI/WGC/GDI 采集、Media Foundation 编码、本地预览、性能基准 | 1080p60 本机预览稳定；ACCESS_LOST 可恢复；不崩溃 |
| M3 | QUIC 传输、信令、P2P/中继、E2EE 数据面、键鼠输入 | 两台机器跨 NAT 可连；中继零知识验证通过 |
| M4 | Android 主控端、Web 主控端 | 两端均可连接并操作 Windows；断线可重连 |
| M5 | UAC/锁屏安全桌面、文件传输、剪贴板、音频 | UAC 界面可见可控；管理员程序不卡死；文件/剪贴板/音频通过 |
| M6 | 游戏模式、高刷、4:4:4、HDR 色调映射、自适应码率 | 达到 §19 游戏场景预算；游戏全屏可采集 |
| M7 | 安全审计、模糊测试、打包签名、文档 | 无高危漏洞；安装包签名；SBOM 完整 |
| M8 | P1/P2 能力 | 按功能表逐项验收 |

## 0.4 Agent 禁止事项清单（再次强调）

- 不得实现或建议任何内核驱动、虚拟显示驱动、虚拟手柄驱动。
- 不得接入 NVFBC、NVIDIA Capture SDK、AMD 专有 Capture SDK、Intel 专有 Capture SDK。
- 不得把 H.264/HEVC 作为唯一默认编码；默认优先 AV1/VP9/Opus。
- 不得使用 Win32 标题栏、不得用 `DwmExtendFrameIntoClientArea` 伪装成“无标题栏”但保留系统 chrome 的做法。必须使用 WinUI 3 官方自定义标题栏路径。
- 不得把 `uiAccess=true` 助手做成通用提权后门；它只能做安全桌面采集与输入。
- 不得把中转服务器做成可解密流量的 MITM；中转只转发密文。
- 不得在 Web 端引入第三方 CDN 脚本、统计 SDK、字体 CDN。
- 不得用“关闭 UAC”作为兼容方案。
- 不得用“管理员权限运行整个客户端”作为 UAC 兼容方案。

---

# 1. 产品定义

## 1.1 一句话描述

NyanDesk（喵桌）是一套**自托管、端到端加密、低延迟、零内核驱动**的远程桌面与游戏串流系统：Windows 端提供 WinUI 3 原生体验，Android 与 Web 作为轻量主控端，服务器同时承担信令、QUIC/WebTransport 中转、STUN/TURN 与 Web 托管。

## 1.2 产品定位

| 维度 | 定位 |
|---|---|
| 核心场景 | 远程游戏、远程办公、家庭协助、小型团队运维 |
| 与向日葵/ToDesk/UU 远程的差异 | 自托管、零知识中转、全宽松许可、零内核驱动、WinUI 3 原生、游戏低延迟优先 |
| 与 RustDesk 的差异 | 不使用 AGPL 代码；QUIC/WebTransport 数据面；WinUI 3；更严格的供应链与安全基线 |
| 与 Parsec 的差异 | 开源自托管；不做商业云；不做虚拟显示驱动；不追求 4:4:4 全平台硬解 |
| 目标用户 | 有自建服务器/公网 IP 的个人玩家、家庭、开发者、小团队 |
| 非目标用户 | 需要开箱即用商业云、需要 iOS、需要安卓被控、需要内核级隐藏/反作弊绕过的人 |

## 1.3 设计原则（按优先级）

1. **低延迟优先**：游戏场景下，延迟比压缩率、画质、CPU 占用更重要。
2. **安全默认**：默认端到端加密、默认连接审批、默认最小权限、默认无遥测。
3. **零内核驱动**：缩小攻击面，避免驱动签名、蓝屏、兼容性与供应链风险。
4. **严格宽松许可**：所有运行时依赖可商用、可闭源再分发、可审计。
5. **自托管优先**：不依赖任何商业云；单机可跑，亦可水平扩展。
6. **可回滚**：任何优化都必须有降级路径；任何采集/编码失败都不能导致被控端崩溃。
7. **人类可读**：协议、日志、错误码、UI 文案都要能被人类排障。

## 1.4 范围

### P0（首版必须交付）

- Windows 被控端：WinUI 3 壳、服务、采集、编码、输入、音频、文件、剪贴板、UAC/锁屏。
- Windows 主控端：设备列表、连接、会话窗口、多屏、全屏、游戏模式、统计 HUD。
- Android 主控端：设备列表、连接、触控/虚拟鼠标/键盘、游戏手柄映射、多屏、文件、统计。
- Web 主控端：设备列表、连接、WebCodecs 解码、键盘/鼠标、全屏、文件、统计。
- 服务器：设备注册、9 位设备码、临时/固定验证码、信令、P2P 协调、QUIC/WebTransport 中转、STUN/TURN、Web 托管、管理台。
- 安全：设备密钥、配对、E2EE、零知识中转、审计、签名更新。
- 游戏模式：高刷、低延迟、4:4:4（能力允许时）、HDR 色调映射、指针锁定、原始输入、FPS/延迟 HUD。

### P1（第二阶段）

- 多用户会话选择/切换、远程重启/自动重连、WOL（局域网助手）。
- 语音通话、麦克风回传、音频混合。
- 远程终端、任务管理器、远程命令（需显式授权）。
- 地址簿同步、设备分组、标签、批量部署。
- 权限模板、角色、时间限制、水印自定义。
- 屏幕墙、会话录制、审计导出。
- HDR 直通（客户端支持时）、10-bit、ICC 色彩管理。
- 多语言、主题、托盘快捷操作。

### P2（可选/企业）

- OIDC/SAML SSO、SCIM、组织/租户（仅自建单租户的扩展，不做商业 SaaS）。
- 审计合规模板、SIEM 导出、RFC 3161 时间戳。
- 高级网络：多路径 QUIC、IPv6-only、专线中继。
- 浏览器端游戏模式优化（WebGPU、低延迟全屏）。

### 明确不做（Non-Goals）

- **不做 Android 被控端**：不申请 MediaProjection，不申请 AccessibilityService。
- **不做 iOS**：不在本期范围。
- **不做内核驱动**：不做虚拟显示器、不做隐私屏驱动、不做虚拟手柄、不做内核采集。
- **不做 NVFBC/厂商专有 Capture SDK**。
- **不做反作弊/DRM 绕过**：受保护内容可能黑屏，这是预期行为。
- **不做隐藏式/无感远控**：必须有可见指示、连接审批、审计。
- **不做商业多租户计费 SaaS**。
- **不做“关闭 UAC”或“整个客户端管理员运行”**。
- **不做云端录制/云端转码**：录制在本地，服务器只转发密文。

## 1.5 成功标准（产品级）

- 一位普通用户能在 10 分钟内完成：安装被控端 → 看到 9 位设备码 → 在主控端输入设备码与验证码 → 成功控制。
- 一位玩家能在局域网 1440p/120fps 下感到“接近本地”的输入延迟，并能看到可解释的延迟/帧率/码率 HUD。
- 一位运维能在 UAC 弹窗、登录界面、管理员程序启动时保持会话不崩溃，并能选择是否允许控制安全桌面。
- 一位安全评审者能验证：中转服务器无法解密画面、无法伪造输入、无法重放、无法降级。
- 一位律师/合规人员能确认：运行时依赖许可证全部在 allowlist 内，代码仓库无 copyleft 污染。

---

# 2. 品牌与命名

## 2.1 名称

| 项 | 内容 |
|---|---|
| 英文名 | NyanDesk |
| 中文名 | 喵桌 |
| 读音 | /njɑːn desk/；中文“喵桌” |
| 域名建议 | `nyandesk.app`、`nyandesk.dev`、`nyandesk.io`（发布前做商标与域名检索） |
| Windows 进程名 | `NyanDesk.Desktop.exe`、`NyanDesk.Service.exe`、`NyanDesk.Agent.exe`、`NyanDesk.SecureHelper.exe` |
| Android 包名 | `app.nyandesk.client` |
| 协议 ALPN | `nyandesk/1`、`nyandesk-relay/1` |
| 自定义 URL Scheme | `nyandesk://`、`xlrd://`（作者标记，来自旧名 xiaoluord 的缩写） |

## 2.2 品牌故事

NyanDesk 的吉祥物是一只**原创黑猫娘 “Nyan”**：戴着耳机，耳朵是猫耳形状的显示器边框，尾巴末端是一枚发光的网络接口。她的工作是“轻轻跳进你的电脑”，把远方的桌面叼回来。

品牌关键词：**轻巧、敏捷、可靠、有点傲娇、但不打扰**。

## 2.3 视觉识别

| Token | 值 | 用途 |
|---|---|---|
| 夜猫黑 | `#0E1116` | 主背景（深色） |
| 猫眼青 | `#35D6C8` | 主品牌色、连接成功、在线 |
| 电光紫 | `#7C5CFF` | 次品牌色、渐变、选中态 |
| 肉球粉 | `#FF8FB1` | 强调、提醒、游戏模式 |
| 铃铛金 | `#FFC857` | 警告、延迟抖动 |
| 云朵白 | `#F7F8FB` | 浅色背景 |
| 石墨灰 | `#1A1E26` | 卡片、次级背景 |

- Logo：猫耳 + 显示器轮廓 + 一条尾巴曲线；必须为原创 SVG。
- 图标：Fluent System Icons（MIT）；不得使用未授权动漫角色、商业图库、第三方字体 CDN。
- 字体：Windows 用 Segoe UI Variable / Microsoft YaHei UI；Android 用系统字体；Web 用系统字体栈。
- 吉祥物：原创，不模仿任何现有动漫/游戏角色；发布前做版权自查（商标检索不做，见 §28.8）。

## 2.4 文案基调

- 中文：轻量、可爱但不幼稚；技术信息必须准确。
- 英文：calm, precise, slightly playful。
- 示例：
  - 连接成功：“喵，连上了。”
  - 连接失败：“没连上喵。检查设备码/验证码，或换一条中继路线。”
  - 安全桌面未授权：“安全桌面未授权。画面已暂停，但不会崩溃。”
  - 游戏模式：“游戏模式：低延迟优先，画质可能自动让路。”

---

# 3. 许可证与合规

## 3.1 项目自身许可

| 资产 | 许可 | 说明 |
|---|---|---|
| 源代码 | Apache-2.0 | 已选定；仓库根目录 `LICENSE` 为 Apache License 2.0 全文 |
| 文档/规格 | CC BY 4.0 | 可转载、可改编、需署名 |
| 品牌资产（Logo/吉祥物） | CC BY 4.0 + 商标保留 | 允许使用，但不得注册为他人商标 |
| 示例配置 | CC0-1.0 | 可自由复制 |

> 说明：Apache-2.0 与 MIT/BSD 兼容；不得把 GPL/AGPL 代码混入。若未来需要引入 LGPL 动态库，必须单独评审并改为“可选外部组件”，不得进入默认安装包。

## 3.2 运行时依赖许可 allowlist

只允许以下 SPDX 许可证（及其组合）：

- `MIT`
- `BSD-2-Clause`
- `BSD-3-Clause`
- `Apache-2.0`
- `ISC`
- `CC0-1.0`
- `Unlicense`
- `MS-PL`
- `Zlib`
- `Public Domain`
- `PostgreSQL`

禁止：

- `GPL-2.0/3.0`
- `AGPL-3.0`
- `LGPL-2.0/2.1/3.0`（默认禁止；如必须，只能动态链接、可选、可替换，并单独评审）
- `SSPL`
- `RSALv2`
- `BUSL-1.1`
- `Commons-Clause`
- 任何 `Proprietary` / `Commercial` / `Source-Available` SDK
- 任何 `Unknown` 许可证依赖

### 平台 SDK 例外

以下为平台必需组件，按“平台 SDK 例外”处理，不视为 copyleft 污染，但必须在 NOTICE 中列明：

- Windows App SDK / WinUI 3（Microsoft 许可）
- Windows SDK / Win32 / WinRT API 文档（Microsoft）
- .NET 10 运行时与 BCL（MIT）
- MSVC 运行库（Microsoft 可再分发）
- Android SDK / AndroidX（Apache-2.0）
- .NET MAUI（MIT）
- PostgreSQL（PostgreSQL License）
- OpenSSL（Apache-2.0）或 BoringSSL（ISC）
- Windows 驱动 SDK 不引入（因为零内核驱动）

## 3.3 推荐参考源与组件（全部宽松）

| 领域 | 组件/规范 | 许可 | 用途 |
|---|---|---|---|
| QUIC 客户端/服务端 | msquic | MIT | Windows/Android 原生 QUIC |
| QUIC/HTTP3/WebTransport 服务端 | ngtcp2 + nghttp3 | MIT | 中转/边缘的 QUIC 与 HTTP/3 |
| TLS | OpenSSL / BoringSSL | Apache-2.0 / ISC | 服务端 TLS |
| AV1 编码 | SVT-AV1 | BSD-3-Clause + AOMedia 专利授权 | 软件 AV1 编码 |
| AV1 编码/解码 | libaom | BSD-2-Clause | 参考实现/备用 |
| AV1 解码 | dav1d | BSD-2-Clause | Android/桌面软解 |
| VP9 | libvpx | BSD-3-Clause | VP9 编解码 |
| H.264 | OpenH264 | BSD-2-Clause（Cisco 二进制） | 兼容模式 |
| 音频 | Opus | BSD-3-Clause | 音频编解码 |
| 图像 | libyuv | BSD-3-Clause | YUV 转换 |
| 压缩 | Zstandard | BSD-3-Clause | 文件/剪贴板压缩 |
| 压缩 | LZ4 | BSD-2-Clause | 低延迟块压缩 |
| 密码学 | libsodium | ISC | 常量时间原语、Argon2id |
| 哈希 | BLAKE3 | CC0-1.0 / Apache-2.0 | 文件完整性 |
| 密码哈希 | Argon2 | CC0-1.0 / Apache-2.0 | 验证码/管理员密码 |
| STUN/TURN | coturn（可选外部） | BSD-3-Clause | 自建 STUN/TURN |
| 反向代理 | Caddy / nginx | Apache-2.0 / BSD-2-Clause | TLS/静态托管 |
| 数据库 | PostgreSQL | PostgreSQL License | 服务端持久化 |
| 遥测 | OpenTelemetry | Apache-2.0 | 指标/追踪（默认关闭导出） |
| 指标 | Prometheus | Apache-2.0 | 自托管监控 |
| UI 图标 | Fluent System Icons | MIT | Windows/Web 图标 |
| MVVM | CommunityToolkit.Mvvm | MIT | WinUI/MAUI |
| 托盘 | H.NotifyIcon | MIT | Windows 托盘 |
| 测试 | xUnit / GoogleTest / Playwright | Apache-2.0 / BSD-3 / Apache-2.0 | 测试 |

### 明确禁止引入的“看起来能用”的组件

| 组件 | 许可 | 结论 |
|---|---|---|
| RustDesk | AGPL-3.0 | 禁止复制代码；只能参考功能描述 |
| Sunshine / Moonlight | GPL-3.0 | 禁止复制代码 |
| TigerVNC / LibVNCServer | GPL-2.0 | 禁止 |
| noVNC | MPL-2.0 | 禁止复制代码（弱 copyleft 也不进入默认包） |
| libdatachannel | MPL-2.0 | 禁止进入默认包 |
| Redis | RSALv2/SSPL | 禁止作为默认依赖 |
| MinIO | AGPL-3.0 | 禁止作为默认依赖 |
| Grafana | AGPL-3.0 | 禁止打包；可外部自建 |
| NVFBC / NVIDIA Capture SDK | 专有 | 禁止 |
| AMD 专有 Capture SDK | 专有 | 禁止 |
| Intel 专有 Capture SDK | 专有 | 禁止 |
| ViGEmBus | BSD-3（但为内核驱动） | 因“零内核驱动”禁止 |
| IddCx 示例驱动 | MS-PL（但为内核驱动） | 因“零内核驱动”禁止 |

## 3.4 编解码器专利与许可（重要）

- **AV1**：AOMedia 免版税，推荐默认。
- **VP9**：Google 免版税，推荐回退。
- **Opus**：免版税，默认音频。
- **H.264**：存在 MPEG-LA 等专利池。Cisco OpenH264 二进制由 Cisco 承担其 MPEG-LA 许可费，但仅限 Cisco 提供的二进制；自行编译源码可能产生许可义务。本项目默认启用 H.264（硬件 MFT + OpenH264 软件回退），并在安装包/文档中明确告知专利情况。
- **HEVC**：专利池复杂，默认关闭；仅硬件编码可用，需用户显式启用并显示专利提示；不提供软件 HEVC 编码。
- **硬件编码**：通过 Windows Media Foundation 调用 GPU 厂商 MFT，属于操作系统/驱动路径；仍需在 NOTICE 中说明可能涉及的编解码器专利，最终由分发者自行评估。
- **本文不构成法律意见**；正式分发前应由熟悉编解码器许可的律师复核。

## 3.5 供应链与许可证门禁

- 所有依赖必须锁定精确版本，提交 lockfile / manifest。
- CI 必须运行：
  - .NET：传递依赖许可证扫描。
  - C++：vcpkg manifest 的 license 字段 + 人工复核。
  - Web：npm 传递依赖许可证扫描。
- 新增依赖必须在 PR 中附：许可证、版本、用途、替代方案、是否可移除。
- 维护 `THIRD_PARTY_NOTICES.md` 与 CycloneDX SBOM。
- 发布产物必须附 SHA-256、签名、SBOM、构建来源说明。
- 目标：SLSA Build Level 3（或等价的可复现构建与 provenance）。

## 3.6 README 文字引用与 CC 声明

- 代码使用 Apache-2.0；README、规格书与文档使用 CC BY 4.0。
- 本仓库为纯代码/规格项目，默认不包含第三方教程或文章正文；外部资料以链接引用为主，不复制原文。
- 如 README 或文档引用/改编带 CC 协议的文字（例如用文字写的开发教程），必须标注作者、标题、来源 URL、许可证与版本、是否修改，并登记到 README 的 `Third-party text notices` 表。
- 仅引入 CC BY 4.0、CC0 等；CC BY-SA 4.0 文本若引入，其改编段落按 CC BY-SA 4.0 单独共享；CC BY-NC、CC BY-ND 等不引入正文，只做链接引用。
- 无明确许可证的文字只链接或短引用，不整段复制。
- 商业软件名称、截图、图标、界面素材仅用于研究交互模式；版权归各自所有者，不复制素材或代码。参考链接不等于转载许可。

---

# 4. 威胁模型与安全目标

## 4.1 资产

| 资产 | 说明 | 敏感度 |
|---|---|---|
| 屏幕像素 | 桌面、文档、游戏画面、聊天窗口 | 极高 |
| 输入事件 | 键盘、鼠标、触控、剪贴板 | 极高 |
| 文件 | 传输中的文件、路径、内容 | 极高 |
| 剪贴板 | 文本、图片、文件列表 | 高 |
| 设备私钥 | 设备身份、会话认证 | 极高 |
| 验证码/密码 | 临时码、固定码、管理员密钥 | 极高 |
| 审计日志 | 谁在何时控制了谁 | 高 |
| 元数据 | 设备在线状态、IP、连接时间、流量大小 | 中 |
| 服务器密钥 | TLS、数据库、中转令牌 | 极高 |

## 4.2  adversary（攻击者）

1. **被动网络攻击者**：ISP、公共 Wi-Fi、骨干网抓包。
2. **主动网络攻击者**：MITM、DNS 劫持、QUIC 注入、重放、降级。
3. **恶意/被入侵的中转服务器**：试图解密、篡改、伪造输入、记录画面。
4. **恶意局域网设备**：ARP 欺骗、mDNS 伪造、STUN 伪造。
5. **被盗设备**：攻击者拿到主机或手机，试图读取密钥/历史。
6. **恶意主控者**：拿到验证码后试图越权、静默控制、偷文件。
7. **供应链攻击者**：恶意依赖、被篡改的更新包、被替换的助手二进制。
8. **本地低权限恶意软件**：试图通过 IPC 控制服务、注入助手、读取共享内存。
9. **恶意网站**：对 Web 客户端发起 XSS/CSRF/WebSocket 劫持。
10. **内部管理员**：拥有服务器权限，试图窥探用户会话。

## 4.3 安全目标

| 目标 | 要求 |
|---|---|
| 机密性 | 屏幕、输入、文件、剪贴板全程 E2EE；中转只看到密文与最少元数据 |
| 完整性 | 所有帧/消息 AEAD 认证；重放/乱序/篡改必须被拒绝 |
| 真实性 | 设备身份基于密钥；验证码只是第二因子，不是唯一凭证 |
| 前向保密 | 每次会话临时密钥；长期密钥泄露不恢复历史会话 |
| 零知识中转 | 中转无法解密、无法伪造、无法重放；只能转发与计量 |
| 最小权限 | UI 不提权；服务最小特权；助手只做安全桌面采集/输入 |
| 抗降级 | 只允许 TLS 1.3 + 现代套件；签名能力列表；禁止弱回退 |
| 可审计 | 连接、审批、文件、剪贴板、UAC、配置变更均有审计事件 |
| 供应链 | 依赖锁定、许可证门禁、签名发布、SBOM、可复现构建 |
| 隐私 | 默认无遥测；日志最小化；IP 可截断；用户可导出/删除数据 |

## 4.4 非安全目标（必须明确告知用户）

- 不能防御**主机内核级恶意软件**（内核可读屏、可注入）。
- 不能防御**用手机拍摄屏幕**。
- 不能防御**用户主动把验证码/设备码交给攻击者**。
- 不能绕过**反作弊/DRM/受保护内容**；这类画面可能黑屏。
- 不能提供**内核级隐藏**或“无感控制”；本产品明确反对此类滥用。
- 不能保证**所有游戏**都允许远程输入；部分反作弊会拦截合成输入。
- 不能替代**企业 MDM/EDR**；P2 才考虑企业集成。

## 4.5 STRIDE 摘要

| 威胁 | 场景 | 缓解 |
|---|---|---|
| Spoofing | 伪造设备/中转/信令 | 设备公钥指纹、证书固定、签名令牌、QR + SAS |
| Tampering | 篡改视频帧/输入/文件 | AEAD、序列号、哈希、签名清单 |
| Repudiation | 否认远控操作 | 审计日志哈希链、操作者身份、水印 |
| Information disclosure | 中转偷看、日志泄露 | E2EE、零知识中转、日志脱敏、密钥不落盘 |
| Denial of service | 暴力试码、连接洪水 | 速率限制、指数退避、锁定、设备码不可枚举 |
| Elevation of privilege | IPC 冒充、助手滥用 | 命名管道 ACL、SID 校验、最小特权、uiAccess 专用助手 |
| Replay | 重放输入/文件块 | 64-bit 序列、滑动窗口、时间戳、会话绑定 |
| Downgrade | 强制弱加密 | TLS 1.3 only、套件白名单、签名能力 |

---

# 5. 总体架构

## 5.1 架构图

```mermaid
flowchart TB
  subgraph Clients["主控端"]
    W["Windows 主控<br/>WinUI 3"]
    A["Android 主控<br/>.NET MAUI"]
    B["Web 主控<br/>WebCodecs + WebTransport"]
  end

  subgraph Server["自托管服务器"]
    API["ASP.NET Core 10<br/>API / 信令 / Web 托管"]
    EDGE["NyanDesk.Edge (C++)<br/>QUIC / WebTransport / Relay"]
    STUN["STUN / TURN<br/>RFC 8489 / 8656"]
    DB[("PostgreSQL")]
  end

  subgraph Host["Windows 被控端"]
    UI["NyanDesk.Desktop<br/>WinUI 3, Medium IL"]
    SVC["NyanDesk.Service<br/>LocalSystem, Session 0"]
    AG["NyanDesk.Agent<br/>User Session, uiAccess"]
    SH["NyanDesk.SecureHelper<br/>SYSTEM, Winlogon Desktop"]
    CAP["Capture<br/>DXGI / WGC / GDI"]
    ENC["Encode<br/>MF + AV1/VP9/H.264"]
    INP["Input<br/>SendInput"]
    AUD["Audio<br/>WASAPI + Opus"]
  end

  W <-->|QUIC / WebSocket| API
  A <-->|QUIC| API
  B <-->|HTTPS + WebTransport| EDGE
  W <-->|QUIC P2P / Relay| AG
  A <-->|QUIC P2P / Relay| AG
  B <-->|WebTransport via EDGE| AG

  API <--> DB
  API <--> EDGE
  EDGE <--> STUN

  UI <-->|Authenticated IPC| SVC
  SVC <-->|Authenticated IPC + Shared Memory| AG
  SVC <-->|Launch / IPC| SH
  AG --> CAP --> ENC
  AG --> INP
  AG --> AUD
  SH -->|Secure Desktop Capture/Input| CAP
```

## 5.2 信任边界

| 边界 | 一侧 | 另一侧 | 控制 |
|---|---|---|---|
| 网络边界 | 客户端/服务器 | 主机服务 | TLS 1.3 + QUIC + 应用层 E2EE |
| 会话边界 | 主控端 | 被控端 | 设备密钥 + 验证码 + 人工审批 |
| 进程边界 | WinUI 3 UI | Agent/Service | 命名管道 ACL + SID + 消息认证 |
| 会话边界 | Agent（用户会话） | SecureHelper（SYSTEM） | 服务代理 + 固定消息格式 + 最小 API |
| 安全桌面边界 | 用户桌面 | Winlogon 桌面 | SecureHelper + OpenInputDesktop/SetThreadDesktop |
| 中转边界 | 中转 | 客户端/主机 | 只转发密文；令牌鉴权；无解密能力 |
| 供应链边界 | 构建系统 | 运行环境 | 签名、哈希、SBOM、可复现构建 |

## 5.3 进程职责

### NyanDesk.Desktop（WinUI 3，Medium IL）

- 唯一的人机界面：首页、设备、会话、文件、设置、配对；审计查看在服务器 Web 后台。
- 绝不监听网络端口；绝不提权；绝不保存设备私钥明文。
- 通过命名管道与 Service/Agent 通信；所有消息带 HMAC/会话密钥。
- 会话窗口只负责渲染与输入采集；视频解码可放在独立进程/GPU 进程（P1 可选）。

### NyanDesk.Service（Windows Service，LocalSystem，Session 0）

- 开机自启；管理设备身份、验证码、连接审批、策略、审计。
- 监听 QUIC/UDP 443（可配置）；负责 E2EE 数据面、信令客户端、P2P/中继。
- 以用户令牌启动 Agent；以 SYSTEM + uiAccess 启动 SecureHelper。
- 不直接访问用户文件；不直接渲染 UI；不加载第三方编解码器。
- 最小特权：仅保留 `SeChangeNotifyPrivilege`、`SeAuditPrivilege`、`SeImpersonatePrivilege`、`SeTcbPrivilege`、`SeAssignPrimaryTokenPrivilege`、`SeIncreaseQuotaPrivilege`、`SeShutdownPrivilege`；不申请 `SeLoadDriverPrivilege`、`SeDebugPrivilege`（除非排障模式显式开启并审计）。

### NyanDesk.Agent（用户会话，Medium IL，uiAccess=true）

- 采集用户桌面（DXGI/WGC/GDI）、编码、音频、剪贴板、文件、普通输入注入。
- 以交互用户身份运行，只能访问该用户有权访问的文件。
- `uiAccess=true` 仅用于向高完整性窗口注入输入；不获得管理员令牌、不获得文件/注册表额外权限。
- 崩溃由 Service 自动重启；不得导致桌面会话崩溃。

### NyanDesk.SecureHelper（SYSTEM，活动会话，uiAccess=true）

- 只在“允许安全桌面控制”开启时按需启动。
- 只做三件事：检测输入桌面、在 Winlogon 桌面 BitBlt 采集、向 Winlogon 桌面 SendInput。
- 不监听网络、不读用户文件、不解析复杂协议；输入/输出使用固定长度共享内存 + 简单头。
- 会话结束/安全桌面消失后自动退出；Service 可随时终止。
- 必须签名、位于 `C:\Program Files\NyanDesk\`、manifest `uiAccess=true`。

## 5.4 数据流

### 视频（被控 → 主控）

1. Agent 通过 DXGI/WGC 获取 GPU 纹理。
2. GPU 着色器做 BGRA→NV12/P010、HDR 色调映射、4:4:4/4:2:0 转换。
3. Media Foundation 硬件 MFT 编码（AV1/VP9/H.264，低延迟、无 B 帧）。
4. 编码帧打包为协议帧，写入共享内存环。
5. Service 读取共享内存，应用层 AEAD 加密，通过 QUIC datagram / 流发送。
6. 中转只转发密文；主控端解密、解码、渲染。
7. 主控端通过反馈通道报告 RTT/丢包/解码耗时；Service/Agent 自适应。

### 输入（主控 → 被控）

1. 主控端采集键鼠/触控/手柄映射事件，带时间戳与序列号。
2. 通过高优先级 QUIC datagram 发送；E2EE。
3. Service 解密、鉴权、限速，路由到 Agent 或 SecureHelper。
4. Agent/Helper 在正确的桌面调用 SendInput。
5. 可选：本地光标预测，主控端立即渲染光标，减少感知延迟。

### 文件/剪贴板

- 使用独立 QUIC 双向流，分块、哈希、断点续传。
- 文件路径必须经过用户确认与沙箱策略；禁止路径穿越。
- 剪贴板文本/图片/文件列表分离通道；可分别授权。

## 5.5 关键设计决策

| 决策 | 选择 | 理由 |
|---|---|---|
| 数据面传输 | QUIC v1 + datagram | 低延迟、多路复用、加密、可迁移 |
| Web 传输 | WebTransport（HTTP/3） | 浏览器原生低延迟；2026 已 Baseline |
| 应用层加密 | 自定义 AEAD 帧 + 标准握手 | 中转零知识；不依赖 DTLS-SRTP |
| 采集 | DXGI → WGC → GDI | 零专有 SDK；覆盖 GPU/窗口/安全桌面 |
| 编码 | Media Foundation + 宽松软件编码器 | 三家 GPU 统一路径；零专有 SDK |
| 安全桌面 | Service + SYSTEM SecureHelper | 唯一可行且可控的 UAC/锁屏路径 |
| 内核驱动 | 无 | 缩小攻击面；放弃虚拟屏/虚拟手柄 |
| 账号 | 可选；设备码 + 验证码为主 | 自托管、低门槛、RustDesk 式体验 |
| 服务器 | C# 控制面 + C++ 数据面 | 开发效率 + QUIC/WebTransport 性能 |
| UI | WinUI 3 + 自定义标题栏 | 用户明确要求 Windows 11 风格 |
| Android | .NET MAUI + 共享 Core | 复用 C# 协议栈；原生视频视图 |

---

# 6. 功能规格

## 6.1 功能优先级总表

| ID | 功能 | P0 | P1 | P2 | 验收要点 |
|---|---|---|---|---|---|
| F-001 | 9 位设备码 | 是 | | | 安装后可见、可复制、可二维码 |
| F-002 | 临时验证码 | 是 | | | 8 位、10 分钟、一次性、限次 |
| F-003 | 固定验证码 | 是 | | | 12–64 位、Argon2id、可轮换 |
| F-004 | 连接审批 | 是 | | | 始终询问/允许列表/无人值守 |
| F-005 | 多显示器 | 是 | | | 枚举、切换、全屏、屏幕墙（P1） |
| F-006 | 键鼠控制 | 是 | | | 绝对/相对、原始输入、快捷键 |
| F-007 | 触控/手势 | 是 | | | 点按、长按右键、双指滚动、缩放 |
| F-008 | 游戏模式 | 是 | | | 高刷、低延迟、指针锁定、HUD |
| F-009 | 4:4:4 | 是 | | | 能力允许时启用；不支持则回退 |
| F-010 | HDR 色调映射 | 是 | | | HDR 源→SDR 客户端可看；P1 HDR 直通 |
| F-011 | 剪贴板文本/图片 | 是 | | | 双向、可关闭、大小限制 |
| F-012 | 文件传输 | 是 | | | 拖拽、断点续传、哈希校验 |
| F-013 | 音频回传 | 是 | | | WASAPI loopback + Opus |
| F-014 | UAC/锁屏采集 | 是 | | | 可选开启；不崩溃；审计 |
| F-015 | 远程重启/重连 | 是 | | | 重启后自动恢复 |
| F-016 | 自适应码率 | 是 | | | 丢包/延迟可解释地降级 |
| F-017 | 会话录制/截图 | 是 | | | 本地保存；可选水印 |
| F-018 | 审计日志 | 是 | | | 连接/审批/文件/UAC |
| F-019 | 防窥辅助（关屏） | 是 | | | 仅用户态；不承诺强隐私 |
| F-020 | 多用户会话 | | 是 | | 会话枚举/切换 |
| F-021 | 语音/麦克风 | | 是 | | Opus、回声处理 |
| F-022 | 远程终端/任务管理器 | | 是 | | 显式授权、审计 |
| F-023 | 地址簿/分组 | | 是 | | 本地/服务端同步可选 |
| F-024 | 权限模板 | | 是 | | 查看/控制/文件/音频分离 |
| F-025 | 水印 | | 是 | | 操作者/时间/会话 ID |
| F-026 | 屏幕墙 | | 是 | | 多屏同时预览 |
| F-027 | WOL | | 是 | | 局域网助手；非万能 |
| F-028 | 虚拟手柄 | 否 | 否 | 否 | 零内核驱动，明确不做 |
| F-029 | 虚拟显示器 | 否 | 否 | 否 | 零内核驱动，明确不做 |
| F-030 | Android 被控 | 否 | 否 | 否 | 明确不做 |
| F-031 | iOS | 否 | 否 | 是 | 不在本期 |
| F-032 | 企业 SSO | | | 是 | OIDC/SAML |

## 6.2 P0 功能详述

### F-001 设备码

- 被控端首次启动生成设备密钥；设备码为 9 位十进制数字，由公钥指纹派生，冲突时递增重试。
- 设备码是**公开标识**，不是密码；可出现在屏幕上、地址簿、二维码中。
- 二维码包含：协议版本、设备码、公钥指纹、服务器地址、可选中继提示。
- 设备码可自定义（P1），但必须保留 9 位数字格式与冲突检测。

### F-002/F-003 验证码

- 临时验证码：默认 8 位，字符集去除 `0/O/1/I/l` 等易混字符；默认 10 分钟；一次性；最多 5 次尝试；生成后可“刷新”。
- 支持多组临时验证码并存：每组可配置字符集（数字/大写/小写/符号）、长度、过期时间、使用次数、备注；用于不同主控者/不同时段。
- 固定验证码：12–64 位；Argon2id 哈希存储；默认不启用；启用时必须提示强度；支持轮换与“仅本次会话有效”。
- 验证码永远不以明文写入日志/数据库；只在用户主动查看时显示。
- 速率限制：每设备 5 次/分钟、每 IP 20 次/分钟；连续失败指数退避；锁定后可人工解锁。

### F-004 连接审批

三种模式：

| 模式 | 行为 | 适用 |
|---|---|---|
| 始终询问 | 每次连接弹出审批，显示主控设备名/IP/位置 | 默认，最安全 |
| 允许列表 | 仅已配对设备可连；新设备需审批一次 | 家庭/个人常用 |
| 无人值守 | 验证码正确即连；可设置时间窗/权限 | 服务器/远程办公，需明确风险提示 |

- 审批窗口必须显示：主控设备名、设备码、IP 归属地（可选）、请求的权限（查看/控制/文件/音频）、会话时限。
- 拒绝后主控端收到统一错误码，不泄露“设备是否存在”的细节。
- 被控端随时可“一键断开/锁定输入/黑屏（关屏辅助）”。

### F-005 多显示器

- 枚举所有 DXGI 输出/显示器，显示分辨率、刷新率、HDR、主屏标记。
- 主控端可选择单屏、全部屏幕（拼接/独立窗口）、跟随鼠标。
- 多屏独立编码/发送；客户端可分别解码渲染。
- 显示器热插拔、分辨率/刷新率/DPI 变化必须自动重枚举，不崩溃。
- P1 屏幕墙：多屏缩略图同时预览，点击进入。

### F-006 键鼠

- 鼠标绝对坐标使用 0–65535 归一化；相对模式用于游戏。
- 游戏模式启用原始输入（Raw Input），禁用系统鼠标加速，支持指针锁定。
- 键盘使用扫描码优先；文本输入使用 Unicode 注入；支持 IME 组合提交。
- 快捷键：Ctrl+Alt+Del（SendSAS）、Alt+Tab、Win、Esc、Ctrl+Shift+Esc；可配置是否透传。
- 客户端本地光标预测：光标移动立即渲染，服务端光标作为校正；可在设置关闭。

### F-007 触控/手势

- 单指点击=左键；长按=右键；双指滚动；双指捏合=客户端缩放（不改变远端分辨率）；三指下滑=显示工具栏。
- 虚拟触控板模式：相对移动 + 点击/双指滚动，适合精确操作。
- 屏幕键盘：支持中文输入法、组合键、Ctrl/Alt/Win 修饰键。
- 游戏模式提供虚拟摇杆/按钮，映射为键鼠（不是虚拟手柄）。

### F-008 游戏模式

- 自动检测：全屏 D3D 应用、`QUNS_RUNNING_D3D_FULL_SCREEN`、前台窗口无边框全屏。
- 低延迟优先：无 B 帧、无前向缓冲、单帧参考、按需 IDR、禁用编码器 lookahead。
- 高刷：30/60/90/120/144/165/240 可选；受编码器/网络/客户端解码能力限制。
- 4:4:4：能力允许时启用；否则 4:2:0 并明确提示。
- HDR：默认色调映射到 SDR；P1 支持 HDR10 直通。
- 指针锁定：客户端捕获相对鼠标；Esc 释放；防止鼠标跳出窗口。
- 性能 HUD：FPS、帧时间、编码/解码 ms、RTT、丢包、码率、分辨率、色度。
- 反作弊提示：部分游戏会拦截合成输入或黑屏；不提供绕过。

### F-009/F-010 画质

- 色度：4:4:4 / 4:2:2 / 4:2:0；10-bit / 8-bit；Full/Limited range。
- HDR：PQ/Rec.2020 → sRGB 色调映射；可选 HDR10 直通（P1）。
- 清晰度预设：原画/清晰/均衡/流畅/省流；自定义分辨率缩放 50–100%。
- 帧率预设：30/60/90/120/144/165/240；自适应。
- 码率：1–300 Mbps；默认自适应；可固定；预设见 §28.4。
- 色彩：不做 ICC 校色（P2）；提供“原色/鲜艳/柔和”简单模式。

### F-011 剪贴板

- 支持文本（UTF-8，≤1 MiB）、图片（PNG，≤16 MiB）、文件列表（仅路径，需用户确认）。
- 双向同步可分别开关；默认开启文本，关闭图片/文件。
- 密码管理器/敏感窗口可被排除（可选规则）。
- 大内容自动压缩/分块；失败不影响会话。

### F-012 文件传输

- 双向；拖拽到会话窗口即发送；独立文件管理器。
- 分块 1 MiB；SHA-256/BLAKE3 校验；断点续传；并发 4 流。
- 目标路径必须由被控端用户确认；默认限制在“下载/NyanDesk”目录；可配置允许根目录。
- 禁止路径穿越、符号链接逃逸、覆盖系统文件；危险扩展名提示。
- 传输进度、速度、剩余时间、失败重试；可暂停/取消。

### F-013 音频

- WASAPI loopback 采集系统声音；48 kHz 立体声；Opus 64–128 kbps；20 ms 帧。
- 可选“本地静音”（被控端扬声器静音，声音只传给主控）；需要音频端点控制权限。
- 客户端可调节音量/静音/延迟缓冲；音频与视频时间戳对齐。
- P1 麦克风回传/语音通话；P0 不做。

### F-014 UAC/锁屏

- 默认关闭“安全桌面控制”；首次安装引导说明风险，可开启。
- 开启后：Service 启动 SecureHelper；在 Winlogon 桌面采集与注入；支持 UAC、登录、锁屏、Ctrl+Alt+Del。
- 关闭后：UAC 出现时画面暂停/占位，提示“安全桌面未授权”，会话保持、不崩溃；管理员程序仍可在普通桌面启动，但 UAC 弹窗不可操作。
- 任何情况下：`DXGI_ERROR_ACCESS_LOST` 必须被捕获并恢复；禁止崩溃/卡死。
- 安全桌面会话结束自动关闭 Helper；审计记录开启/关闭/使用。

### F-015 远程重启/重连

- 支持远程重启、关机、注销、锁定；需二次确认。
- Service 开机自启；客户端指数退避自动重连；重连后恢复权限/画质设置。
- 重启期间显示“等待主机回来”；超时后提示。
- P1 支持安全模式？（不做，避免复杂性）；P1 WOL。

### F-016 自适应

- 根据 RTT、丢包、接收速率、解码耗时、客户端分辨率调整：
  - 优先降码率 → 降帧率 → 降分辨率 → 降色度/位深。
  - 网络恢复后逐步回升，避免抖动。
- 客户端可锁定画质（游戏模式默认锁定关键参数，只调码率）。
- 统计面板可解释当前选择。

### F-017 录制/截图

- 本地录制：MKV/MP4（H.264/AV1 + Opus）；可选加密录制（P1）。
- 截图：PNG；可加水印（操作者/时间/会话 ID）。
- 录制指示器必须可见；被控端可禁止录制。
- 录制文件保存在用户选择目录；不上传服务器。

### F-018 审计

- 事件：设备注册、配对、连接请求、审批/拒绝、会话开始/结束、权限变更、文件传输、剪贴板、UAC 开启/使用、配置变更、失败登录。
- 本地 SQLite 哈希链；服务端 PostgreSQL；导出 JSON/CSV。
- 日志脱敏：不记录屏幕内容、按键内容、文件内容、验证码、密钥。
- 保留期可配置；默认 30 天；支持一键清除。

### F-019 防窥辅助（关屏）

- 仅用户态：通过 DDC/CI 将物理显示器亮度调至 0，或 `SC_MONITORPOWER` 关屏；不安装驱动。
- 不承诺强隐私：本地键鼠仍可唤醒；部分笔记本/显示器不支持 DDC/CI。
- 若关屏导致采集停止，自动恢复并提示；不得让会话崩溃。
- 明确文案：“防窥辅助，不是安全桌面隐私屏”。

## 6.3 P1/P2 功能摘要

- 多用户会话：WTSEnumerateSessions，选择/切换；需要服务权限与审计。
- 语音：麦克风采集、Opus、AEC/NS/AGC（可用 WebRTC 音频处理模块？BSD；或平台 API）。
- 远程终端：ConPTY（Windows 10 1809+）或 PowerShell 子进程；显式授权、命令审计。
- 地址簿：本地 SQLite；可选服务端同步（E2EE 同步，服务器只存密文）。
- 权限模板：查看/控制/文件/音频/UAC/重启分离；时间窗；一次性。
- 水印：被控端屏幕叠加操作者信息；可配置透明度/位置；防截屏水印 P2。
- 屏幕墙：多屏缩略图；低码率预览；点击切换。
- WOL：局域网内另一台 NyanDesk 设备或常开助手发送魔法包；跨公网需路由器支持。
- SSO：OIDC（RFC 6749/7519 等）；仅自建单租户。

---

# 7. Windows 客户端与 WinUI 3 界面规格

## 7.1 平台与技术栈

| 项 | 要求 |
|---|---|
| 最低系统 | Windows 10 1809（10.0.17763）尽力支持；Windows 11 22H2+ 为主要目标 |
| UI 框架 | WinUI 3（Windows App SDK 2.x） |
| 运行时 | .NET 10 LTS；WinUI 3 自包含部署（unpackaged） |
| 语言 | C# 13 / XAML；原生互操作用 C++20（MSVC） |
| 打包 | P0：未打包 + 自研签名 bootstrapper；P2：可选 MSIX |
| 架构 | x64 为主；ARM64 P1；不支持 x86 |
| 图形 | D3D11/D3D12 互操作；Media Foundation；DXGI |
| 主题 | 深色/浅色/跟随系统；Mica/Acrylic；高对比度 |
| 语言 | zh-CN、en-US；资源文件，不硬编码 |

## 7.2 禁用 Win32 标题栏（硬性）

必须使用 WinUI 3 官方自定义标题栏路径，不能保留可见的 Win32 系统标题栏，也不能用“隐藏标题栏但保留系统边框”的伪方案。

### 实现要求

1. 窗口创建后设置 `ExtendsContentIntoTitleBar = true`。
2. 使用 Windows App SDK 2.x 的 `TitleBar` 控件（推荐）或 `AppWindow.TitleBar` 自定义：
   - `AppWindowTitleBar.IsCustomizationSupported` 必须检查；不支持时回退到系统标题栏，但需在设置中提示。
   - 标题栏背景透明；caption buttons 背景/前景/悬停/按下颜色全部自定义。
   - 使用 `AppWindowTitleBar.RightInset` / `LeftInset` 预留系统按钮区域，避免内容被遮挡。
3. 使用 `Window.SetTitleBar` 或 `InputNonClientPointerSource` 定义拖拽区域；交互控件（搜索框、按钮、标签页）必须排除在拖拽区之外。
4. 必须支持：
   - 拖动移动窗口；
   - 双击标题栏最大化/还原；
   - 拖动到屏幕边缘触发 Snap Layouts / Snap Assist；
   - 右键标题栏弹出系统菜单；
   - Alt+Space、Win+方向键、Win+Shift+方向键；
   - 高 DPI（100%–300%）下 caption buttons 不重叠；
   - 多显示器/缩放变化后重新计算 inset。
5. 标题栏高度：48 px（100% DPI）；紧凑模式 40 px；触控模式 52 px。
6. 窗口圆角、阴影、边框由 DWM 处理；不得自绘阴影导致 Snap 异常。
7. 会话窗口全屏时隐藏自定义标题栏与工具栏，仅保留悬浮热区；退出全屏后恢复。

### 标题栏内容布局

```text
[Logo 20px] [NyanDesk] [设备状态点] [搜索/命令框 ................] [最小化] [最大化] [关闭]
```

- 左侧品牌区可点击回到首页。
- 中间可放全局搜索（设备/会话/设置）。
- 右侧 caption buttons 使用系统行为，不自绘。
- 深色/浅色/高对比度下都要通过对比度检查。

## 7.3 窗口与导航

| 窗口 | 说明 | 尺寸 |
|---|---|---|
| 主窗口 | NavigationView + 内容区 | 默认 1280×800；最小 960×640 |
| 会话窗口 | 独立窗口，支持多开 | 16:9 默认；可自由缩放 |
| 文件窗口 | 双栏文件管理 | 1024×680 |
| 设置窗口 | 可在主窗口内嵌或独立 | 960×720 |
| 审批弹窗 | 置顶 ContentDialog | 480×360 |
| 托盘菜单 | 轻量快捷操作 | 系统托盘 |

### 主导航

- 首页（Home）
- 设备（Devices）
- 会话（Sessions）
- 文件（Files）
- 设置（Settings；`--debug` 时显示 Debug 子页，见 §7.8）
- 关于/许可证（About）

### 首页

- 设备码卡片：9 位数字、大字号、复制按钮、二维码按钮、刷新验证码。
- 连接卡片：输入设备码/验证码，最近连接，快速连接。
- 状态卡片：服务运行、网络、中继、版本、更新。
- 安全提示：安全桌面控制状态、最近审计事件。
- 吉祥物 Nyan 的轻量插画（可关闭/减少动态）。

### 设备页

- 列表/网格切换；搜索；标签；在线/离线；延迟；最后在线。
- 设备卡片：名称、设备码、OS、分辨率、版本、连接按钮、更多菜单。
- 空状态：引导添加设备/扫描二维码。
- P1：分组、批量操作、地址簿同步。

### 会话窗口

- 视频画布：D3D11 SwapChainPanel / WinUI `SwapChainPanel`。
- 悬浮工具栏：显示器、画质、音频、剪贴板、文件、全屏、统计、断开。
- 顶部状态条：设备名、延迟、FPS、码率、编码器、安全状态。
- **必须实现连接信息悬浮窗**：当前延迟、中转延迟、设备编码延迟、丢包率、网络类型、连接类型、画质档位与遥测开关；详见 §28.9。
- 底部输入条：键盘、鼠标模式、游戏模式、触控板。
- 多屏：标签/缩略图/独立窗口。
- 全屏：自动隐藏工具栏；鼠标移动到边缘显示。
- 断线遮罩：原因、重试、切换中继、复制诊断信息。

### 文件页

- 左本地/右远端双栏；拖拽；上传/下载队列；进度；暂停/继续；校验。
- 路径面包屑；刷新；新建文件夹；重命名；删除（需确认）。
- 安全提示：只允许用户确认的目录；不显示系统隐藏文件（可开关）。

### 设置页

- 安全：验证码、固定码、连接审批、安全桌面、审计、设备密钥、退出登录/注销设备。
- 采集：采集方式优先级、HDR、光标、多屏、隐私辅助。
- 编码：编码器、码率、帧率、色度、预设。
- 网络：服务器、中继、STUN、端口、代理、IPv6。
- 音频：回传、静音本地、缓冲。
- 输入：快捷键、游戏模式、指针锁定、触控。
- 外观：主题、Mica、语言、动效、减少动画。
- 更新：检查、通道、回滚。
- 关于：版本号、构建号、构建时间、6 位 git commit、分支、证书有效期/指纹、加密方式、许可证、第三方通知、诊断导出。

## 7.4 WinUI 3 设计系统

### 颜色

| Token | 深色 | 浅色 | 用途 |
|---|---|---|---|
| `BrandPrimary` | `#35D6C8` | `#0FA99C` | 主按钮、在线 |
| `BrandSecondary` | `#7C5CFF` | `#5B45D6` | 渐变、选中 |
| `BrandAccent` | `#FF8FB1` | `#E05C86` | 强调、游戏 |
| `SurfaceBase` | `#0E1116` | `#F7F8FB` | 背景 |
| `SurfaceCard` | `#161B23` | `#FFFFFF` | 卡片 |
| `SurfaceElevated` | `#1E2530` | `#FFFFFF` | 弹层 |
| `TextPrimary` | `#F2F5F8` | `#14171C` | 主文本 |
| `TextSecondary` | `#A7B0BD` | `#5B6470` | 次文本 |
| `Success` | `#3DDC97` | `#0F9D63` | 成功 |
| `Warning` | `#FFC857` | `#B37A00` | 警告 |
| `Danger` | `#FF6B6B` | `#C62828` | 错误 |

### 字体

- 标题：Segoe UI Variable Display；中文 Microsoft YaHei UI。
- 正文：Segoe UI Variable Text；中文 Microsoft YaHei UI。
- 等宽：Cascadia Code / Consolas。
- 字号：12/14/16/20/24/32；行高 1.4–1.6。
- 不在 XAML 中硬编码字体名；使用 `ThemeResource`。

### 间距与圆角

- 4/8/12/16/24/32 间距体系。
- 卡片圆角 8；弹层 12；按钮 6；胶囊 999。
- 阴影使用 Fluent elevation；不要自绘重阴影。

### 动效

- 页面切换 200–300 ms；连接状态 150 ms；减少动画模式下降级为淡入。
- 不使用弹跳、闪烁、过度旋转；游戏模式关闭非必要动画。
- 遵循 `UISettings.AnimationsEnabled`。

## 7.5 托盘、通知与单实例

- 托盘：H.NotifyIcon（MIT）或 Win32 `Shell_NotifyIcon` 互操作；菜单：打开主界面、连接码、暂停被控、退出。
- 通知：Windows App SDK AppNotifications；连接请求、审批、更新、错误；可关闭。
- 单实例：命名 Mutex + 命名管道；第二次启动激活已有窗口。
- 协议激活：`nyandesk://connect?code=...` 与 `xlrd://connect?code=...`；必须校验参数，不自动执行危险动作。
- 文件拖入：主窗口/会话窗口接受文件，进入传输队列前需确认。
- 启动：服务开机自启；UI 可登录自启（可选）；启动参数 `--minimized`、`--tray`。

## 7.6 无障碍与本地化

- UIA 名称/帮助文本完整；键盘 Tab 顺序合理；焦点可见。
- 支持高对比度、200% 缩放、屏幕阅读器。
- 视频画布提供文本状态替代；错误信息可复制。
- 触控目标 ≥ 40×40 px；鼠标目标 ≥ 24×24 px。
- 文案：zh-CN 为主，en-US 完整；日期/数字/文件大小本地化。
- 不在 UI 中展示内部错误码原文；提供“复制诊断信息”。

## 7.7 安全相关的 UI 行为

- 被控时：托盘图标变色；主窗口顶部显示“正在被控制”；可一键断开/锁定输入。
- 安全桌面：全屏提示“安全桌面控制中”；结束后自动恢复。
- 连接审批：显示请求者设备名、设备码、IP 归属地、权限、时限；默认拒绝按钮在安全位置。
- 验证码：默认遮罩显示；点击“查看”才显示 30 秒；复制到剪贴板后 60 秒自动清除（可选）。
- 高风险操作（文件覆盖、远程重启、开启安全桌面、无人值守）：二次确认 + 审计。
- 隐私辅助：明确“防窥辅助，不是强隐私”；开启时显示指示器。

## 7.8 Debug 设置（仅 `--debug`）

- 仅当 `NyanDesk.Desktop.exe` 以 `--debug` 启动（或 Debug 构建）时，设置导航出现「Debug」；标题栏与页面显示 `DEBUG` 徽标；无密码。
- 页面项：日志等级（Off/Error/Warn/Info/Debug/Verbose）、日志回传开关（默认关）、远程 debug 端口（默认 9229）、打开日志目录、复制诊断信息、CLI 示例与警告。
- 远程 debug 端口仅绑定 `127.0.0.1`/`::1`，不得监听公网；仅供本机工具或已认证调试通道使用。
- `--debug` 不改变安全策略、不关闭鉴权、不开放入站防火墙；关闭进程即退出调试 UI。
- 生产安装包快捷方式不带 `--debug`；发布构建可通过 feature flag 编译剔除该页。
- 日志回传与 Android 使用同一服务端 API：TLS、设备签名、脱敏、单次 ≤10 MB、保留 7 天。
- PC 端调试页不加密是刻意设计：它只在本机、以显式参数启动时出现；任何远程访问都不允许。

---

# 8. 采集子系统

## 8.1 目标与约束

- 覆盖 NVIDIA / AMD / Intel（含核显、混合显卡）。
- 优先 GPU 驱动路径（DXGI Desktop Duplication / WGC），零拷贝、低延迟。
- 支持全屏游戏、窗口化游戏、浏览器、UWP、受保护内容（可黑屏）。
- 支持 UAC、登录界面、锁屏（通过 SecureHelper，可选）。
- 任何采集失败都必须可恢复、可降级、不崩溃。
- 严格宽松：不引入 NVFBC / 厂商专有 Capture SDK。
- 备注：旧需求中的“厂商驱动级采集”已确认不进入默认构建；保持 DXGI/WGC/GDI。DXGI DD 本身即 WDDM 驱动路径，三厂商通用。

## 8.2 采集优先级

| 优先级 | 方式 | 适用 | 优点 | 缺点 |
|---|---|---|---|---|
| 1 | DXGI Desktop Duplication（D3D11） | 物理显示器、全屏游戏、桌面 | GPU 零拷贝、光标元数据、脏矩形 | 安全桌面失效；部分虚拟 GPU/远程会话不支持 |
| 2 | Windows Graphics Capture（WGC） | 窗口、显示器、UWP、跨 GPU | 系统原生、支持窗口采集、可关边框 | 老系统有黄色边框；安全桌面不可用 |
| 3 | GDI BitBlt | 安全桌面、兼容性兜底 | 支持 Winlogon 桌面、实现简单 | CPU 拷贝、无脏矩形、性能低 |
| 4 | 静态黑帧 + 提示 | 全部失败 | 不崩溃、可解释 | 无画面 |

### 选择算法

1. 枚举输出与适配器；优先使用输出所属 GPU 的 DXGI 设备。
2. 尝试 DXGI Desktop Duplication；若 `DXGI_ERROR_UNSUPPORTED`、连续 `ACCESS_LOST`、或混合 GPU 无法跨适配器，降级 WGC。
3. WGC 不可用（老系统/权限）时，降级 GDI。
4. 安全桌面激活时：
   - 若允许安全桌面控制：切换到 SecureHelper 的 GDI 路径。
   - 否则：显示占位帧；不启动 Helper；不崩溃。
5. 任一路径失败，记录原因码，UI 显示“采集降级”，并定期重试高优先级路径。

## 8.3 DXGI Desktop Duplication 规格

- 每个显示器一个 `IDXGIOutputDuplication`；同一适配器多输出可共享设备。
- 使用 `AcquireNextFrame` 获取 `DXGI_OUTDUPL_FRAME_INFO`：
  - `LastPresentTime` 用于帧计时；
  - `AccumulatedFrames` 用于判断是否有更新；
  - `TotalMetadataBufferSize` / `MoveRectCount` / `DirtyRectCount` 用于局部更新；
  - `PointerPosition` / `PointerShapeBufferSize` 用于光标。
- 光标策略：
  - 默认不把光标烧进画面；单独发送光标位置/形状/可见性，客户端本地渲染，降低感知延迟。
  - 游戏模式可切换“烧入光标”以兼容某些游戏。
- 超时处理：`DXGI_ERROR_WAIT_TIMEOUT` 不视为错误；继续等待，降低 CPU。
- `DXGI_ERROR_ACCESS_LOST`：释放 duplication，重新枚举输出；若因安全桌面，暂停并等待桌面切回。
- `DXGI_ERROR_SESSION_DISCONNECTED`：会话断开，等待重连。
- 显示器热插拔：监听 `WM_DISPLAYCHANGE` / `DisplayInformation`，重建 duplication。
- 分辨率/刷新率/DPI 变化：重建，强制 IDR，通知客户端。
- 多 GPU：优先同适配器；跨适配器时用 WGC 或 GPU 拷贝，避免 CPU 回读。
- 颜色：默认 BGRA8；HDR 输出为 FP16 + Rec.2020/PQ；转换在 GPU 着色器完成。
- 帧率：以显示器刷新率为上限；游戏模式不人为限帧；办公模式可降帧省电。

## 8.4 Windows Graphics Capture 规格

- 使用 `GraphicsCaptureItem`（窗口/显示器）；`Direct3D11CaptureFramePool`；`GraphicsCaptureSession`。
- 支持：
  - `IsCursorCaptureEnabled` 开关；
  - `IsBorderRequired = false`（Windows 11 支持时）；
  - 自由线程帧池（避免 UI 线程瓶颈）；
  - 窗口关闭/最小化事件处理；
  - 跨 GPU 采集。
- 窗口采集用于：
  - 用户选择“只共享某个窗口”；
  - DXGI 不可用的混合 GPU；
  - 某些浏览器/受保护内容的兼容路径。
- WGC 采集不到安全桌面；安全桌面走 GDI。
- 黄色边框：Windows 10 无法完全去除；UI 需提示；Windows 11 尽量关闭。
- 受保护内容：`WDA_EXCLUDEFROMCAPTURE` 窗口会黑屏；不尝试绕过。

## 8.5 GDI / 安全桌面采集

### 正常桌面兜底

- `GetDC(NULL)` + `BitBlt` 到 DIB；适用于 DXGI/WGC 都失败的场景。
- 光标：`GetCursorInfo` + `DrawIconEx` 叠加。
- 性能：仅 1080p/30fps 级别；作为最后兜底。

### 安全桌面（UAC/登录/锁屏）

安全桌面是 `WinSta0\Winlogon`（或 `WinSta0\Secure Desktop`）上的独立桌面，普通用户桌面进程无法读取像素或注入输入。必须由 SYSTEM 进程完成。

**启动链：**

1. Service（LocalSystem）检测到输入桌面切换到安全桌面（`OpenInputDesktop` + `GetUserObjectInformation(UOI_NAME)`）。
2. 若用户已允许“安全桌面控制”，Service 在活动会话中启动 `NyanDesk.SecureHelper.exe`：
   - 复制用户令牌；
   - 启用 `SeTcbPrivilege`（`AdjustTokenPrivileges`）；
   - 设置 `TokenUIAccess = 1`（`SetTokenInformation`）；
   - `CreateProcessAsUser`；
   - Helper 必须位于 `C:\Program Files\NyanDesk\`，Authenticode 签名有效。
3. Helper 轮询输入桌面；当为安全桌面时：
   - `SetThreadDesktop(OpenInputDesktop(...))`；
   - 分配离屏位图；
   - `BitBlt` 屏幕 DC；
   - `GetCursorInfo` + `DrawIconEx` 叠加光标；
   - 通过共享内存把 BGRA 帧交给 Service/Agent 编码。
4. 输入：Helper 在安全桌面调用 `SendInput`；支持 UAC 密码、按钮、Ctrl+Alt+Del（`SendSAS`）。
5. 安全桌面消失：Helper 检测到输入桌面切回，停止采集、释放资源、退出；Agent 的 DXGI duplication 重新初始化。
6. 每次切换强制编码器 IDR，避免跨桌面帧间预测伪影。

**失败与降级：**

- Helper 签名无效/不在 Program Files/无法获取 TokenUIAccess：安全桌面控制不可用；Service 记录原因；画面占位；不崩溃。
- Helper 崩溃：Service 重启，最多 3 次；仍失败则本次会话禁用安全桌面控制。
- 用户关闭“安全桌面控制”：不启动 Helper；UAC 出现时显示占位与说明；会话保持。
- 禁止：关闭 UAC、修改安全桌面策略、注入 Winlogon 进程、使用内核驱动。

**安全约束：**

- Helper 只接受固定格式的“帧请求/输入事件”，不解析复杂协议、不读文件、不联网。
- Helper 进程启用 ACG（Arbitrary Code Guard）如兼容；启用 CFG、GS、DEP。
- Service 对 Helper 的每次启动/退出/使用写审计。
- Helper 只在安全桌面激活期间存在；空闲 5 秒自动退出。

## 8.6 采集与 GPU 厂商矩阵

| GPU | DXGI DD | WGC | Media Foundation 硬编 | AV1 硬编 | 4:4:4 硬编 | 备注 |
|---|---|---|---|---|---|---|
| NVIDIA GTX 10xx | 支持 | 支持 | H.264/HEVC | 否 | 部分 | 老卡以 H.264 为主 |
| NVIDIA RTX 20/30 | 支持 | 支持 | H.264/HEVC | 否（以能力探测为准） | 部分 | 以 MF 能力探测为准 |
| NVIDIA RTX 40/50 | 支持 | 支持 | H.264/HEVC/AV1 | 是 | 部分 | 游戏模式优先 AV1 |
| AMD RX 5000/6000 | 支持 | 支持 | H.264/HEVC | 否 | 部分 | VCN 能力探测 |
| AMD RX 7000/9000 | 支持 | 支持 | H.264/HEVC/AV1 | 是 | 部分 | AV1 优先 |
| Intel 核显 UHD/Iris | 支持 | 支持 | H.264/HEVC | 视代际 | 较少 | QSV 能力探测 |
| Intel Arc | 支持 | 支持 | H.264/HEVC/AV1 | 是 | 部分 | AV1 优先 |
| 混合显卡笔记本 | 视输出所属 GPU | 支持 | 视 MFT | 视 MFT | 视 MFT | 优先 WGC 或同适配器 |

> 表中“支持”是方向性描述，最终必须以运行时 `MFTEnumEx` / `IDXGIAdapter` / `CheckVideoDecoderFormat` 能力探测为准；不得硬编码型号白名单。

## 8.7 帧 pacing 与低延迟

- 采集线程优先级：`THREAD_PRIORITY_TIME_CRITICAL`（短时间），编码线程 `ABOVE_NORMAL`；使用 MMCSS “Games” 类别。
- 不使用固定 sleep 轮询；用 `AcquireNextFrame` 超时 + 事件驱动。
- 编码器队列深度 1–2 帧；游戏模式队列深度 1。
- 不做多帧前向缓冲；B 帧=0；lookahead=0。
- 网络发送与编码解耦：编码完成立即入队发送；不等待下一帧。
- 客户端 jitter buffer：游戏模式 0–1 帧；办公 2–4 帧；可配置。
- 帧时间统计：捕获、颜色转换、编码、打包、网络、解码、渲染各阶段；HUD 可显示。

## 8.8 采集失败处理矩阵

| 失败 | 处理 | 用户可见 |
|---|---|---|
| `DXGI_ERROR_ACCESS_LOST` | 重建 duplication；若安全桌面则暂停 | “显示切换中…” |
| `DXGI_ERROR_UNSUPPORTED` | 降级 WGC | “已切换采集方式” |
| WGC 不可用 | 降级 GDI | “兼容模式” |
| 编码器初始化失败 | 降级软件编码/换 codec | “已切换编码器” |
| GPU 设备移除 | 重建 D3D 设备 | “显卡变化，正在恢复” |
| 显示器热插拔 | 重建输出列表 | “显示器变化” |
| 无显示器（合盖/关屏） | 返回 `NO_DISPLAY`；不创建虚拟屏；不崩溃 | “设备没有屏幕，请接显示器或欺骗器” |
| 安全桌面未授权 | 占位帧 | “安全桌面未授权” |
| Helper 崩溃 | 重启/禁用 | “安全桌面控制暂不可用” |
| 全部失败 | 黑帧 + 诊断 | “采集失败，点击诊断” |

---

# 9. 编码与解码

## 9.1 编码策略

| 优先级 | 视频编码 | 许可/专利 | 使用场景 |
|---|---|---|---|
| 1 | AV1 | 免版税（AOMedia） | 默认首选；硬件支持时游戏/高画质 |
| 2 | H.264 | 专利池；OpenH264 二进制由 Cisco 承担 | **默认启用**；硬件/软件回退；老设备/浏览器 |
| 3 | VP9 | 免版税 | AV1/H.264 不可用时的兼容 |
| 可选 | HEVC | 专利池复杂 | **仅硬件编码**；默认关闭；用户显式启用并显示专利提示；不提供软件编码 |
| 音频 | Opus | 免版税 | 默认 |
| 图像 | PNG / JPEG | 宽松 | 剪贴板/截图 |

> 默认策略：能力允许时 AV1；否则 H.264；再否则 VP9。H.264 必须始终可用（OpenH264 软件回退），保证兼容。码率范围 1–300 Mbps；预设见 §28.4。

## 9.2 能力协商

会话开始时交换：

- 支持的 codec/profile/level；
- 最大分辨率/帧率；
- 4:4:4 / 4:2:2 / 4:2:0；
- 8-bit / 10-bit；
- HDR（PQ/HLG）与色调映射能力；
- 硬件解码器名称/类型；
- 最大码率；
- 是否支持低延迟模式；
- 浏览器/Android 特有能力。

选择算法：取双方能力的最高公共子集；若失败，逐级降级：

1. AV1 4:4:4 10-bit HDR
2. AV1 4:2:0 10-bit SDR
3. AV1 4:2:0 8-bit
4. VP9 4:2:0 8-bit
5. H.264 4:2:0 8-bit
6. 降低分辨率/帧率

任何降级都必须通知客户端与 HUD；不得静默降到不可接受的画质。

## 9.3 Windows 编码（Media Foundation）

- 使用 `MFTEnumEx` 枚举硬件编码器；优先 `MFT_ENUM_FLAG_HARDWARE`。
- D3D11 纹理输入：`MFCreateDXGISurfaceBuffer` / `IMFMediaBuffer`；避免 CPU 回读。
- 低延迟属性（实现时逐项探测支持）：
  - `CODECAPI_AVLowLatencyMode = TRUE`
  - `CODECAPI_AVEncCommonRealTime = TRUE`
  - `CODECAPI_AVEncMPVDefaultBPictureCount = 0`
  - `CODECAPI_AVEncCommonRateControlMode = CBR`（游戏）/ VBR（办公）
  - `CODECAPI_AVEncCommonMeanBitRate`
  - `CODECAPI_AVEncVideoMaxNumRefFrame = 1`（游戏）
  - `CODECAPI_AVEncVideoEncodeFrameTypeQP` / 强制 IDR（按需）
- 异步 MFT：使用事件驱动，避免阻塞采集线程。
- 失败回退：硬件 → 软件 SVT-AV1/libvpx/OpenH264；保持同一会话不中断（重新协商）。
- 编码器重启：分辨率/显示器/色度变化时重建；强制 IDR。
- 统计：编码耗时、队列深度、码率、丢帧、GPU 占用。

## 9.4 软件编码

| 编码器 | 组件 | 许可 | 说明 |
|---|---|---|---|
| AV1 | SVT-AV1 | BSD-3 + AOMedia | 首选软件 AV1；多线程；低延迟预设 |
| AV1 | libaom | BSD-2 | 备用/参考 |
| VP9 | libvpx | BSD-3 | 实时模式 |
| H.264 | OpenH264 | BSD-2 | 兼容；Cisco 二进制 |
| 解码 AV1 | dav1d | BSD-2 | Android/桌面软解 |
| 解码 H.264 | OpenH264 | BSD-2 | 兼容 |
| 音频 | Opus | BSD-3 | 全平台 |

- 软件编码仅在硬件不可用或用户强制时启用；默认 720p/60 或 1080p/30 上限，按 CPU 动态调整。
- 禁止使用 x264（GPL）等 copyleft 编码器。

## 9.5 Android 解码

- 使用 `MediaCodec` 异步模式 + `SurfaceView`/`TextureView` 输出 Surface。
- 优先硬件解码器；`KEY_LOW_LATENCY`（API 30+）、`KEY_PRIORITY`、`KEY_OPERATING_RATE`、`KEY_MAX_B_FRAMES=0`。
- 支持 AV1/H.264/VP9（以设备能力为准）；4:4:4/10-bit 支持有限，协商时降级。
- HDR：Android 10+ 支持 HDR Surface；PQ/HLG 能力探测；不支持则客户端色调映射。
- 软解回退：dav1d（arm64）；仅在硬解不可用时启用，限制分辨率/帧率。
- 渲染：SurfaceView 直接输出，避免额外拷贝；叠加 UI 使用独立 View 层。
- 生命周期：后台/锁屏暂停解码；恢复时请求 IDR。

## 9.6 Web 解码

- `WebCodecs` 的 `VideoDecoder`；优先硬件加速。
- 支持 AV1/H.264/VP9；以浏览器 `VideoDecoder.isConfigSupported` 为准。
- 渲染：`VideoFrame` → `canvas`/WebGL2；避免每帧 DOM 操作。
- 解码在 Web Worker；主线程只做输入与 UI。
- 回退：WebSocket + MSE（延迟更高）；或 H.264 baseline。
- 安全：CSP、SRI、无第三方脚本；`VideoFrame.close()` 及时释放。

## 9.7 质量与错误恢复

- 视频使用 QUIC datagram；每帧分片；接收端重组；丢帧请求 IDR。
- 关键帧可靠传输（QUIC 流）或 datagram + 冗余；按网络选择。
- 不做无限重传；视频过期帧直接丢弃。
- 输入/控制/文件使用可靠流；不与视频共享队头阻塞。
- 自适应：根据接收端反馈调整码率/帧率/分辨率；避免振荡（滞回）。
- 录制：本地编码可选 H.264/AV1；不经过网络。

---

# 10. 音频子系统

## 10.1 采集

- Windows：WASAPI loopback（Windows 10 2004+），事件驱动，48 kHz/16-bit/立体声（内部 float32）。
- 可选麦克风混合（P1）；P0 只回传系统声音。
- 采样格式统一为 float32 → Opus 编码；避免重采样失真。
- 音频线程优先级高于视频编码；缓冲区 10–20 ms。
- 静音本地：通过 WASAPI 会话/端点静音；需用户确认；失败则只传声音不禁音。

## 10.2 编码与传输

- Opus：48 kHz，立体声，64/96/128 kbps 可选；20 ms 帧；DTX 可选；FEC 可选。
- 音频走独立 QUIC datagram 流；不与视频共享拥塞窗口（QUIC 共享连接但独立流）。
- 时间戳：采样计数；客户端按时间戳播放；jitter buffer 40–80 ms；游戏模式 20–40 ms。
- 丢包隐藏（PLC）：Opus 内置；连续丢包超过 200 ms 淡出。
- 音画同步：以视频帧时间戳为主时钟；音频做微调；偏差 > 80 ms 时重置。

## 10.3 客户端播放

- Windows：WASAPI 共享模式；低延迟事件驱动；可选独占模式（P1）。
- Android：AudioTrack（低延迟）；音频焦点；蓝牙延迟提示。
- Web：AudioWorklet / Web Audio；浏览器自动播放策略需用户手势；提供“点击启用声音”。

## 10.4 隐私与安全

- 音频与视频同一 E2EE 会话；不单独降级。
- 被控端显示“音频回传中”指示；可一键关闭。
- 不采集麦克风（P0）；P1 开启时需单独授权与指示。
- 不录制音频到服务器；本地录制需用户选择。

---

# 11. 输入子系统

## 11.1 鼠标

- 绝对模式：归一化 0–65535，映射到目标显示器；多屏时按虚拟桌面坐标。
- 相对模式：游戏/指针锁定；使用原始输入；禁用系统加速；可调灵敏度。
- 按键：左/右/中/侧键；滚轮水平/垂直；高精度滚轮。
- 双击/拖拽/框选；拖拽时保持按键状态。
- 光标：客户端本地渲染；服务端光标形状/位置作为校正；可关闭本地预测。
- 多屏：光标跨屏切换；跟随鼠标所在显示器。

## 11.2 键盘

- 优先发送扫描码（`KEYEVENTF_SCANCODE`）；文本输入使用 Unicode（`KEYEVENTF_UNICODE`）。
- 键盘布局：客户端发送物理布局 + 字符；被控端按布局映射；不匹配时提示。
- IME：客户端组合输入，提交后发送文本；被控端不弹 IME（游戏模式）；办公模式可选远端 IME。
- 修饰键：Ctrl/Alt/Shift/Win；支持粘滞（避免卡键）。
- 快捷键：
  - Ctrl+Alt+Del：通过 `SendSAS`（需服务权限）。
  - Alt+Tab / Win / Esc / Ctrl+Shift+Esc：可配置透传或本地拦截。
  - 自定义热键：断开、全屏、统计、锁定输入。
- 防卡键：会话结束/断线时释放所有按键。

## 11.3 触控与手势（Android/Web）

- 单指点击=左键；长按=右键；双指滚动；双指捏合=缩放视图；三指=工具栏。
- 虚拟触控板：相对移动；点击/双指滚动；适合精确操作。
- 屏幕键盘：中文/英文；修饰键；组合键；可悬浮/收起。
- 游戏手势：虚拟摇杆、按钮、肩键；映射到键鼠；可自定义布局/透明度/大小。
- 防误触：边缘手势区；游戏中锁定系统手势（沉浸模式）。

## 11.4 手柄与游戏模式

**重要限制：由于“零内核驱动”，不提供虚拟手柄。** Windows 不会看到一个真实的 XInput 手柄。

提供三种回退：

1. **手柄 → 键鼠映射**：客户端读取手柄（XInput/Android Gamepad API），按用户配置映射为 WASD/鼠标/按键，经输入通道发送。适用于支持键鼠的游戏。
2. **虚拟摇杆 UI → 键鼠映射**：手机屏幕上的摇杆/按钮，映射为键鼠。
3. **原生手柄游戏**：如果游戏只认 XInput，则无法通过本产品注入手柄；用户需在主机本地接手柄，或使用其他方案。UI 必须明确说明。

不提供：ViGEmBus、虚拟 XInput、内核 HID 注入、驱动级手柄。

## 11.5 输入安全

- 只有已授权会话可注入输入；输入通道独立密钥/序列。
- 速率限制：游戏模式 1000 Hz 上报，但服务端合并/限流；防止恶意洪水。
- 安全桌面输入仅 SecureHelper；普通 Agent 不得注入 Winlogon。
- 被控端可“锁定输入”（只读观看）；可设置“仅查看”权限。
- 断线/超时自动释放按键/鼠标；防止卡键。
- 审计：不记录具体按键内容；只记录输入通道开启/关闭/锁定。

---

# 12. 网络与传输

## 12.1 拓扑

```mermaid
flowchart LR
  C["主控端"] -->|"1. HTTPS 注册/登录"| API["API / 信令"]
  C -->|"2. WebSocket 信令"| API
  C -->|"3. STUN Binding"| STUN["STUN/TURN"]
  C <-->|"4a. QUIC P2P（直连）"| H["被控端"]
  C <-->|"4b. QUIC / WebTransport（中继）"| R["Relay"]
  R <-->|"QUIC"| H
  API --> DB[("PostgreSQL")]
```

## 12.2 连接建立流程

1. 主控端通过 HTTPS 获取服务器配置、短期令牌、STUN/TURN 凭据。
2. 主控端输入 9 位设备码 + 验证码；向信令服务器发起会话请求。
3. 信令服务器通知被控端；被控端审批（或无人值守直接通过）。
4. 双方交换候选地址（LAN/公网/IPv6/中继），进行连通性探测。
5. 优先直连：UDP 打洞 + QUIC 握手；失败则走中继。
6. 建立应用层 E2EE；验证设备公钥指纹/SAS；开始会话。
7. 断线：QUIC 连接迁移/重连；中继切换；指数退避。

## 12.3 传输层

| 项 | 选择 |
|---|---|
| 协议 | QUIC v1（RFC 9000）+ TLS 1.3（RFC 8446） |
| ALPN | `nyandesk/1`（客户端-主机）、`nyandesk-relay/1`（中继） |
| Web | WebTransport over HTTP/3（draft-ietf-webtrans-http3-17，2026-11；以实际部署版本为准） |
| 回退 | WebSocket over TLS（TCP）；仅控制/低码率，不作为游戏首选 |
| 多路复用 | 控制/输入/视频/音频/文件/剪贴板独立流或 datagram |
| 不可靠数据 | QUIC datagram（RFC 9221）用于视频/音频/输入 |
| 可靠数据 | QUIC 双向流用于控制/文件/剪贴板/关键帧 |
| 拥塞控制 | CUBIC 默认；BBR 实验开关 |
| MTU | 1200 字节；路径 MTU 发现 |
| 0-RTT | 仅重连的幂等控制；视频不依赖 0-RTT |
| 连接迁移 | 支持 Wi-Fi/蜂窝切换；以连接 ID 迁移 |

## 12.4 端口与防火墙

| 端口 | 协议 | 用途 | 必需 |
|---|---|---|---|
| 443/TCP | HTTPS/WSS | API、信令、Web、下载 | 是 |
| 443/UDP | QUIC/HTTP3/WebTransport | 数据面、中继 | 是 |
| 3478/UDP | STUN/TURN | NAT 探测/中继 | 推荐 |
| 49152–65535/UDP | TURN 动态端口 | TURN 中继 | 可选 |
| 80/TCP | HTTP | ACME 跳转 | 可选 |

- 自托管单机：只需 443 TCP+UDP + 3478 UDP。
- 企业防火墙：可只开 443 TCP（WebSocket 回退），但游戏延迟不保证。
- IPv6：优先；双栈 happy eyeballs。

## 12.5 NAT 穿透

- **IPv6 优先**：检测到双方均有公网 IPv6 时，先尝试 IPv6 直连；失败再尝试 IPv6 打洞；再失败才回退 IPv4/中继。
- IPv4：STUN Binding（RFC 8489）获取公网映射；候选类型：host/srflx/relay。
- ICE-like 候选交换（参考 RFC 8445 思想，不强制完整 ICE）；候选按 IPv6 > IPv4 直连 > 打洞 > 中继排序。
- UDP 打洞：双方同时向对方候选发送探测包；成功后由一端发起 QUIC 握手。
- 对称 NAT/双重 NAT：自动切中继；UI 显示“已走中继”。
- 中继选择：按 RTT/带宽/负载选择最近节点；支持手动指定。
- 打洞超时：3 秒；失败不阻塞中继路径（并行尝试）。
- 安全：候选地址只发给已认证会话；防止 SSRF/扫描；限制候选数量；不把对端公网 IP 写入普通日志。

## 12.6 中继

- 中继终止 QUIC/WebTransport，但只转发**内层 E2EE 密文**。
- 中继可见：会话 ID、设备 ID（可 blinded）、字节数、时间、IP；不可见：画面、输入、文件、剪贴板。
- 中继鉴权：短期令牌（由 API 签发，绑定设备/会话/过期时间）；mTLS 用于中继节点间。
- 配额：每会话带宽/时长/连接数；防滥用。
- 公平性：按会话加权调度；防止单会话占满。
- 故障切换：客户端/主机同时保持直连与中继候选；直连失败 1.5 秒内切中继。
- 日志：只记录会话元数据；不记录内容；IP 可截断。

## 12.7 延迟预算（目标）

| 阶段 | LAN 目标 | WAN 目标 |
|---|---|---|
| 采集 | 1–3 ms | 1–3 ms |
| 颜色转换/色调映射 | 0.3–1 ms | 0.3–1 ms |
| 编码 | 2–6 ms | 2–6 ms |
| 打包/加密 | 0.2–0.5 ms | 0.2–0.5 ms |
| 网络单程 | 0.5–2 ms | 10–30 ms |
| 解码 | 1–4 ms | 1–4 ms |
| 渲染/显示 | 1–8 ms | 1–8 ms |
| **玻璃到玻璃** | **≤ 15 ms（p50）** | **≤ 40 ms（p50，RTT 20 ms）** |

> 游戏模式目标：1080p/1440p 120–144 fps，LAN p95 ≤ 25 ms；WAN p95 ≤ 60 ms（RTT 30 ms 内）。实际以 §19 验收表为准。

## 12.8 自适应与 QoS

- 接收端每 100 ms 上报：接收速率、丢包、RTT、jitter、解码耗时、渲染掉帧。
- 发送端：基于延迟梯度 + 丢包 + 接收速率调整码率；滞回 10–20%。
- 优先级：输入 > 音频 > 视频关键帧 > 视频 P 帧 > 文件/剪贴板。
- DSCP：可选 EF（音频）、AF41（视频）；不得依赖网络尊重。
- 省流模式：办公 2–8 Mbps；游戏 20–60 Mbps；4K 最高可到 300 Mbps。

---

# 13. 安全设计

## 13.1 密码学总原则

- 只使用标准算法与标准组合；禁止自创原语、禁止自制随机数、禁止 ECB、禁止静态 IV、禁止 MD5/SHA-1。
- 控制面“质量优先”：抗量子混合、双层加密、严格认证。
- 数据面“性能优先”：经典高性能 AEAD、低开销、低延迟。
- 所有密钥材料使用 OS CSPRNG；内存及时清零；不落盘明文。
- 所有协议消息使用 AEAD；头部作为 AAD；序列号防重放。
- 密码学实现优先使用 .NET BCL / libsodium / OpenSSL/BoringSSL；不自写 AES/SHA/曲线运算。

## 13.2 控制面密码套件（登录/审批/信令）

| 层 | 机制 |
|---|---|
| 传输层 | TLS 1.3；优先混合组 `X25519MLKEM768`；证书固定；HSTS；仅 TLS 1.3 |
| 应用层 E2EE | `ND-HS/1`：X25519 + ML-KEM-768 混合 KEM；Ed25519 + 可选 ML-DSA-65 签名；HKDF-SHA384；AES-256-GCM 与 ChaCha20-Poly1305 协商 |
| 密码登录 | OPAQUE（RFC 9807）aPAKE；可选 WebAuthn/passkey；TOTP（RFC 6238）作为第二因子 |
| 密码存储 | Argon2id（RFC 9106）；每用户独立 salt；参数按服务器校准 |
| 令牌 | Ed25519 签名 JWT（RFC 7519）或 PASETO v4.public；短有效期；绑定设备/会话 |
| 多层含义 | TLS 1.3 + 应用层 E2EE + 中继密文信封；中继无法解密 |

### ND-HS/1 握手（控制面）

1. ClientHello：版本、套件列表、客户端临时 X25519 公钥、ML-KEM-768 封装公钥、设备证书（Ed25519）、随机数、能力列表。
2. ServerHello：服务器临时 X25519 公钥、ML-KEM-768 密文、服务器证书、transcript hash、签名、随机数。
3. 双方计算 `shared = HKDF-Extract(salt, X25519 || ML-KEM || transcript)`；派生双向密钥。
4. Finished：双方发送 HMAC(transcript)；验证失败即终止。
5. 显示 6 位 SAS（可选）；用户确认；记录配对。
6. 会话密钥：AES-256-GCM 或 ChaCha20-Poly1305；每 2^32 包或 10 分钟重密钥。

> 说明：ML-KEM/ML-DSA 使用 FIPS 203/204 标准；.NET 10 若内置则优先使用，否则使用 BouncyCastle（MIT）或 liboqs（MIT）。TLS 混合组不可用时，应用层仍执行混合 KEM。

## 13.3 数据面密码套件（画面/输入/音频）

| 项 | 选择 |
|---|---|
| 密钥交换 | X25519（RFC 7748）临时密钥；Ed25519 身份签名 |
| KDF | HKDF-SHA256（RFC 5869） |
| AEAD | AES-256-GCM（AES-NI 优先）或 ChaCha20-Poly1305（无 AES-NI 时） |
| Nonce | 64-bit 序列 + 32-bit 会话 salt；每方向独立 |
| 重放窗口 | 1024 包滑动窗口 |
| 重密钥 | 2^32 包或 10 分钟；先建新密钥再切换 |
| 前向保密 | 每会话临时密钥；不复用 |
| 0-RTT/PSK | 仅重连；绑定上次会话；防重放 |

- 不在数据面使用 ML-KEM：避免每会话额外 CPU/带宽；控制面已完成抗量子认证，数据面依赖 X25519 + AEAD。
- 未来可增加“PQ 数据面”开关（P2），但不影响默认低延迟。

## 13.4 设备身份与配对

- 首次启动生成 Ed25519 密钥对；优先存入 TPM 2.0（CNG Platform Crypto Provider），否则 DPAPI 保护的文件。
- 设备码 = 公钥指纹的 9 位十进制派生；冲突重试。
- 公钥指纹：SHA-256；二维码包含指纹；首次配对显示 SAS（6 位）。
- 配对：QR/设备码 + 验证码 + 双方确认；TOFU 固定公钥；变更公钥需重新配对并告警。
- 设备撤销：服务端/本地删除公钥；撤销列表短期缓存；重启会话生效。
- 恢复：设备重置生成新密钥/新设备码；旧设备码失效。

## 13.5 认证与授权

- 验证码只是第二因子；真正的身份是设备密钥。
- 固定验证码 Argon2id 存储；临时验证码只存哈希；常数时间比较。
- 速率限制/锁定/指数退避；失败不泄露设备是否存在。
- 权限模型：

| 权限 | 说明 | 默认 |
|---|---|---|
| View | 只看画面 | 连接后默认 |
| Control | 键鼠/触控 | 需审批 |
| Peripheral | 外设：键盘/鼠标/手柄映射；USB 直通不做（零内核驱动） | 跟随 Control |
| Screen | 屏幕：查看/控制/多屏切换 | 跟随 View |
| Clipboard | 剪贴板同步 | 文本开，图片/文件关 |
| FileTransfer | 文件读写 | 需审批 |
| Audio | 音频回传；麦克风/摄像头 P1 | 开（仅系统声音） |
| SettingsLock | 远控期间锁定被控端软件设置，禁止修改任何设置 | 开 |
| UAC/SecureDesktop | 安全桌面 | 关（显式开启） |
| SystemPower | 关机/重启/注销 | 需二次确认 |
| Record | 本地录制 | 需被控端允许 |

- 权限可按会话/设备/时间窗配置；P1 权限模板。
- 操作者身份（账号名/设备名）显示在被控端 UI/水印/审计。
- 临时验证码支持多组并存：每组可设置字符组合（数字/大小写/符号）、长度、过期时间、使用次数；固定验证码可单独轮换。
- 远控期间 `SettingsLock` 为开时，被控端设置页只读；解除需本地确认或会话结束。

## 13.6 中转零知识

- 内层 E2EE 由客户端与主机完成；中继只看到密文。
- 中继不得终止内层 TLS（内层是应用层 AEAD，不是 TLS）。
- 中继不得修改帧头；AEAD AAD 覆盖会话 ID/序列/类型。
- 中继无法重放：序列窗口 + 会话密钥。
- 中继无法伪造：Ed25519 设备签名 + AEAD。
- 元数据最小化：设备 ID 可用 blinded ID；日志不含内容；IP 截断/保留期可配。

## 13.7 审计与不可否认

- 本地 SQLite 追加式哈希链：`H(n) = SHA-256(H(n-1) || event)`；定期锚定。
- 服务端 PostgreSQL 审计表；可选 RFC 3161 时间戳（P2）。
- 事件字段：时间、设备、会话、操作者、动作、结果、权限、IP 摘要；不含内容。
- 导出：JSON/CSV；可选签名；保留期/删除策略。
- 防篡改：哈希链 + 只追加权限；管理员删除需审计。

## 13.8 Windows 安全加固

- 服务最小特权（见 §5.3）；`sc privs` 限制；不加载驱动。
- 二进制：Authenticode 签名；`/guard:cf`、`/GS`、`/DYNAMICBASE`、`/HIGHENTROPYVA`；CFG；DEP；ASLR。
- Helper：ACG（如兼容）、CFG；只读代码段；不联网；固定协议。
- Agent：uiAccess 但中等完整性；不申请管理员；只访问用户文件。
- UI：不提权；不监听端口；不加载未签名插件。
- IPC：命名管道 `PIPE_REJECT_REMOTE_CLIENTS`；SDDL 限制 SYSTEM + 交互用户；消息 HMAC；长度校验；超时。
- 共享内存：ACL；固定大小；序号；不信任对端长度；防越界。
- 更新：Ed25519 签名清单 + Authenticode；版本单调；回滚保护；分阶段。
- 开发模式：允许无 uiAccess 运行；明确标记“开发构建”；禁止用于生产。

## 13.9 Web 安全

- CSP：`default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'`（按构建调整）；禁止第三方。
- Trusted Types；无内联事件；SRI（如外部资源）。
- WebAuthn；令牌存内存；不写 localStorage；刷新需重新认证。
- Origin 校验；WebSocket/WebTransport 鉴权；CSRF 防护；SameSite。
- WASM 加密：libsodium（ISC）；密钥只在内存；关闭页面即清除。
- 依赖审计；npm lockfile；无 postinstall 脚本。
- 不引入第三方分析/广告/字体 CDN。

## 13.10 隐私

- 默认无遥测；崩溃报告 opt-in；日志最小化。
- 服务器默认只存设备/会话元数据；不存画面/输入/文件。
- IP 保留期可配；支持截断（/24、/48）。
- 用户可导出/删除数据；账号可注销。
- 被控端始终有可见指示；不允许隐藏式远控。
- 合规：GDPR/PIPL 基线；正式发布前做隐私政策与数据处理协议。

## 13.11 安全测试要求

- 威胁建模评审（STRIDE）。
- 协议模糊测试：握手、帧解析、文件传输、剪贴板、WebTransport。
- 负向测试：错误签名、重放、降级、超大长度、路径穿越、IPC 冒充、令牌过期。
- 第三方渗透测试（发布前）。
- 依赖漏洞扫描；SBOM；许可证门禁。
- 供应链：签名密钥离线/HSM；构建环境隔离；可复现构建。

---

# 14. 服务器规格

## 14.1 技术栈

| 层 | 选择 | 许可 |
|---|---|---|
| 控制面 | ASP.NET Core 10（C#，Minimal APIs） | MIT |
| 实时信令 | WebSocket（原生）/ QUIC 流 | MIT |
| QUIC/WebTransport 边缘 | C++20 + ngtcp2 + nghttp3 | MIT |
| TLS | OpenSSL 或 BoringSSL | Apache-2.0 / ISC |
| 数据库 | PostgreSQL 17 | PostgreSQL |
| 反向代理 | Caddy 或 nginx | Apache-2.0 / BSD-2 |
| 管理台 | Blazor（C#）或静态 SPA | MIT |
| 指标 | OpenTelemetry + Prometheus | Apache-2.0 |
| 容器 | Docker/Podman（部署工具） | Apache-2.0 |
| 禁止 | Redis、MinIO、Grafana（默认栈） | 许可证不兼容 |

## 14.2 服务器角色

> 部署形态：`NyanDesk.Server` 是一个部署单元，包含 ASP.NET Core 控制面与 C++ Edge 数据面；对外表现为同一个域名与端口（443 TCP + UDP），Web 客户端、API、信令与中转共用。单机自托管时两者同机运行；大规模部署时 Edge 可独立水平扩展。

1. **API**：设备注册、设备码、配对、会话、令牌、审计、地址簿（可选）、管理。
2. **信令**：WebSocket/QUIC 信令、在线状态、候选交换、审批通知。
3. **边缘/中继**：QUIC/WebTransport 终止、密文转发、STUN/TURN 协调、限流。
4. **Web**：Web 客户端静态资源、下载页、文档、管理台。
5. **STUN/TURN**：NAT 探测与 TURN 中继（可用 coturn 外部组件）。
6. **管理**：管理员登录、节点、配额、审计、封禁。

## 14.3 “日志只显示一次”的服务器密码

按用户要求：

- 首次启动生成 **114 个字符**的随机密码（字面 114 位，不是 114-bit）。
- 字符集固定为四类：数字 `0-9`、大写字母 `A-Z`、小写字母 `a-z`、特殊符号（`@ * # $ % & ! ?` 等可打印 ASCII）；四类都必须至少出现一次，其余随机抽取，最后用 CSPRNG 洗牌打乱。
- 总长度严格 114 字符；不得截断、不得补位、不得使用有规律的模式；禁止使用可预测的随机源；总熵约 745 bits。
- 仅在首次启动日志/控制台输出一次；**不写入配置文件、不写入数据库明文、不写入任何后续日志**。
- 同时用强加密写入 `.xlkey`（默认 `/var/lib/nyandesk/secrets/relay.xlkey`，0600/root）；`.xlkey` 是密文，不是明文；详见 §26.7。
- 后续日志/文件日志中若必须出现，只显示前 4 位 + 后 4 位，中间全部用 `*` 掩码；**生成后不可再获取**。
- 服务器只保存 Argon2id 哈希 + salt；用于管理员登录/节点注册。
- 丢失只能轮换（生成新密钥，旧密钥失效）。
- 原生客户端不使用这 114 字符密钥；原生客户端使用 9 位设备码 + 临时/固定验证码 + 设备密钥。
- Web 端登录使用“已登录设备名 + 这 114 字符服务器密码（+可选 TOTP）”；见 §26.7。
- 长度固定 114 字符；不提供缩短、补位或“建议 ≥32”选项；仅测试构建可通过编译期宏覆盖，发布构建必须为 114。

> 说明：114 字符密钥主要用于管理员/节点注册，不用于日常用户输入；其长度不影响客户端体验。

## 14.4 设备注册与 9 位设备码

- 客户端生成密钥对，向 API 注册公钥；API 返回 9 位设备码（或客户端本地派生 + 服务端校验唯一性）。
- 设备码不包含个人信息；不可枚举（速率限制 + 随机化分配）。
- 设备可绑定可选账号；未登录也可使用设备码 + 验证码。
- 设备撤销：删除公钥/设备记录；通知在线会话断开。

## 14.5 API 草案（端点表）

| 方法 | 路径 | 用途 | 认证 |
|---|---|---|---|
| POST | `/api/v1/devices/register` | 注册设备公钥，返回设备码 | 设备签名 |
| GET | `/api/v1/devices/{code}` | 查询设备公开信息 | 无/限流 |
| POST | `/api/v1/pairing/request` | 请求配对，发送审批 | 设备签名 |
| POST | `/api/v1/pairing/approve` | 被控端批准/拒绝 | 设备签名 |
| POST | `/api/v1/sessions` | 创建会话 | 设备签名 + 验证码 |
| GET | `/api/v1/sessions/{id}` | 会话状态 | 会话令牌 |
| POST | `/api/v1/sessions/{id}/approve` | 审批 | 被控端令牌 |
| GET | `/api/v1/sessions/{id}/ice` | 候选/中继信息 | 会话令牌 |
| POST | `/api/v1/relay/token` | 获取中继短期令牌 | 会话令牌 |
| GET | `/api/v1/stun/credentials` | STUN/TURN 短期凭据 | 会话令牌 |
| WS | `/signal` | 信令通道 | 短期令牌 |
| GET | `/api/v1/health` | 服务器健康/版本，供 App 测试连接 | 无/限流 |
| GET | `/api/v1/admin/audit` | 审计查询（仅 Web 后台管理员） | 管理员 |
| GET | `/api/v1/admin/audit/export` | 审计导出 CSV/JSON | 管理员 |
| POST | `/api/v1/admin/login` | 管理员登录（OPAQUE） | 114 字符密钥/WebAuthn |
| POST | `/api/v1/auth/web-login` | Web 设备名+服务器密码登录 | 设备名 + 114 字符密码 + 可选 TOTP |
| POST | `/api/v1/one-time/exchange` | 一次性链接换会话 | 一次性 token |
| POST | `/api/v1/one-time-links` | Android 创建设备授权一次性链接（TTL ≤ 4 小时） | 设备签名 |
| POST | `/api/v1/admin/one-time-links` | Web 后台生成一次性链接（TTL ≤ 4 小时） | 管理员 |
| GET | `/api/v1/admin/one-time-links` | 列出一次性链接 | 管理员 |
| DELETE | `/api/v1/admin/one-time-links/{id}` | 撤销链接 | 管理员 |
| POST | `/api/v1/debug/logs` | 上传脱敏调试日志（gzip ≤10 MB） | 设备签名 |
| GET | `/api/v1/admin/debug/logs` | Web 后台查看调试日志 | 管理员 |
| GET | `/api/v1/admin/security/ip-ranking` | 失败 IP 排行榜 | 管理员 |
| GET | `/api/v1/admin/security/login-ips` | 成功登录 IP（180 天） | 管理员 |
| GET | `/api/v1/admin/sessions` | 在线会话 | 管理员 |
| POST | `/api/v1/admin/sessions/{id}/kick` | 强制下线 | 管理员 |
| GET | `/api/v1/admin/nodes` | 中继节点 | 管理员 |
| POST | `/api/v1/admin/rotate-secret` | 轮换安装密钥 | 管理员 |

- 所有 API 使用 HTTPS/TLS 1.3；请求体大小限制；速率限制；错误码统一。
- 令牌短有效期（5–15 分钟）；刷新令牌绑定设备；撤销列表。
- 不返回设备是否存在等可枚举信息（统一错误）。
- 一次性链接 API：Android 使用设备签名接口 `POST /api/v1/one-time-links`，Web 后台使用 `/api/v1/admin/one-time-links`；请求体 `{ttlSeconds ≤ 14400, scope, note}`，返回 `url/token/expiresAt`；token 只存哈希、单次使用、撤销即失效；创建/撤销/兑换均写审计。Web 后台提供列表、撤销与复制链接 UI；Android 不持有 token 列表。
- 调试日志 API：`POST /api/v1/debug/logs` 仅接受设备签名、TLS、gzip ≤10 MB；上传前脱敏；服务端保留 7 天；限流与审计；Web 后台管理员可查看/下载。禁止在日志中记录密码、验证码、token、Cookie、Authorization、密钥或屏幕内容。
- 审计 API：审计查询与导出仅对 Web 后台管理员开放；Android App 不再展示审计页面，也不接收审计数据。Windows 服务/信令/中转/Web 后台继续记录审计事件，由 Web 后台统一查询与导出。
- 服务器设置：Android 在「安全与设备 → 服务器设置」保存 host/port/key/证书指纹到系统密钥库（Android Keystore）或本地加密存储；测试连接调用 `/api/v1/health`；保存并启用后设备列表与远程连接才可用，未启用时展示「服务器未配置」。

## 14.6 数据模型

| 表 | 关键字段 | 说明 |
|---|---|---|
| `devices` | id, code, public_key, name, os, version, created_at, last_seen | 设备 |
| `device_keys` | device_id, key_type, public_key, revoked_at | 密钥轮换 |
| `users` | id, email, password_hash, totp_secret, created_at | 可选账号 |
| `pairings` | id, initiator, target, status, expires_at | 配对 |
| `sessions` | id, initiator, target, state, started_at, ended_at, relay | 会话 |
| `audit_events` | id, actor, device, session, action, result, ip_hash, created_at, prev_hash, hash | 审计 |
| `relay_nodes` | id, endpoint, region, capacity, public_key, status | 中继节点 |
| `verification_codes` | device_id, code_hash, expires_at, attempts, charset, max_uses | 多组临时码 |
| `address_book` | owner, entry, label, encrypted_blob | 可选同步 |
| `security_events` | id, event_type, ip, ip_hash, asn, country, path, reason, first_seen, last_seen, count | IP 风控/排行榜 |
| `login_sessions` | id, session_hash, device_name, ip, created_at, expires_at, revoked_at | Web 4 小时会话 |
| `one_time_links` | id, token_hash, created_by, expires_at, used_at, ip_bind, permission | 一次性免验证链接 |
| `web_credentials` | device_name, password_hash, salt, totp_secret, updated_at | Web 登录（附加模式） |

- 审计哈希链；不支持 UPDATE/DELETE 审计行（只追加）。
- `security_events`：失败事件永久保留；`login_success` 保留 180 天；原始 IP 加密/受限访问。
- 地址簿同步只存密文；服务器无法读取。
- 数据库备份加密；恢复演练。

## 14.7 中继协议

- 客户端/主机通过 QUIC 连接中继；ALPN `nyandesk-relay/1`。
- 中继鉴权：短期令牌（会话 ID + 设备 + 过期 + 签名）。
- 帧：`session_id`、`sender`、`seq`、`ciphertext`；中继不改写、不解析内层。
- 流/Datagram 映射：视频/音频/输入 datagram；文件/控制流。
- 配额：每会话最大带宽、并发、时长；超限断开。
- 公平调度：按会话权重；防止单流占满。
- 健康检查：UDP/QUIC 探活；故障节点摘除。
- 日志：只记录会话元数据/字节数；不记录内容。

## 14.8 部署

- 单机 Docker Compose：`api`、`edge`、`postgres`、`caddy`；可选 `coturn`。
- 单文件安装器提供 `--native` 与 `--docker` 两种模式；Docker 模板见 §28.1。
- 端口：443/TCP+UDP、3478/UDP；TLS 支持 `self-signed-ca`（默认，无域名场景）/ `acme` / `manual` 三种模式。
- 配置：环境变量/密钥文件；不把 114 字符密钥写入 compose。
- 反向代理：Caddy 终止 HTTPS/WSS；UDP 直接由 edge 监听 443（需 host 网络或端口映射）。
- 数据库：持久卷；每日备份；加密；保留期。
- 升级：滚动/停机窗口；数据库迁移向前兼容；回滚包。
- 高可用：API 无状态；边缘多节点；数据库主从；健康检查。
- 监控：OpenTelemetry → Prometheus；告警；日志 JSON；不打内容。
- 安全：非 root 容器、只读根文件系统、seccomp/AppArmor、最小镜像、依赖扫描。

## 14.9 滥用与合规

- 设备码/验证码暴力破解防护；IP/设备双维度限流。
- 新设备注册限流；可选邀请码/邮箱验证。
- 中继带宽滥用检测；封禁；申诉。
- 不提供隐藏远控；被控端始终可见；可一键拒绝。
- 数据保留/删除；隐私政策；出口合规评估（加密软件）。
- 不记录画面/输入/文件；不提供“客服偷看”能力。

---

# 15. Web 客户端

## 15.1 技术栈

| 项 | 选择 | 许可 |
|---|---|---|
| 语言 | TypeScript 5.x | Apache-2.0 |
| 框架 | React 19 + Vite | MIT |
| 解码 | WebCodecs | W3C |
| 传输 | WebTransport（HTTP/3）+ WebSocket 回退 | IETF/W3C |
| 渲染 | Canvas 2D / WebGL2 | 浏览器 |
| 加密 | WebCrypto + libsodium WASM | ISC |
| 样式 | 原生 CSS / CSS Modules | 自有 |
| 测试 | Playwright | Apache-2.0 |
| 禁止 | 第三方 CDN、统计 SDK、字体 CDN | — |

## 15.2 功能

- 设备列表（本地/账号同步可选）、9 位设备码连接、验证码、审批状态。
- 会话：全屏视频、键鼠、指针锁定、剪贴板、文件上传/下载、音频、统计 HUD、断开/重连。
- 多显示器切换；画质/码率/帧率设置；游戏模式（浏览器支持时）。
- 安全：WebAuthn、E2EE、CSP、无第三方脚本。
- PWA（可选）：安装到桌面；离线壳；不缓存敏感内容。

## 15.3 浏览器支持

| 浏览器 | WebTransport | WebCodecs | 建议 |
|---|---|---|---|
| Chrome/Edge 97+ | 支持 | 支持 | 首选 |
| Firefox 114+ | 支持 | 部分（解码为主） | 支持 |
| Safari 26.4+ | 支持（2026-03 Baseline） | Safari 26 支持 | 支持，注意编解码器 |
| 旧浏览器 | 不支持 | 不支持 | WebSocket + MSE 回退/提示升级 |

- WebTransport over HTTP/3 目前仍是 IETF Internet-Draft（draft-17，2026-11），不是 RFC；实现必须带版本协商与回退。
- WebCodecs 编解码器以 `isConfigSupported` 为准；H.264 兼容性最好，AV1 视浏览器/硬件。

## 15.4 安全

- CSP、Trusted Types、SRI、无内联脚本（构建时 hash/nonce）。
- Origin 校验；WebTransport/WS 鉴权；CSRF；SameSite。
- WebAuthn；令牌内存；不写 localStorage；关闭即清除密钥。
- WASM 加密边界；不把密钥交给第三方 iframe。
- 文件上传/下载使用 File System Access API（支持时）或标准下载；路径不可控，需提示。
- 不允许 Web 端发起“隐藏连接”；被控端始终可见并审批。
- Web 远程登录：先输入“任一已登录设备名 + 服务器登录密码（114 字符）”，可选 TOTP；进入主界面后再用设备码/验证码连接，或直接连接已登录设备；会话 4 小时绝对过期。
- 服务器首次启动的 114 字符密码强加密保存为 `.xlkey`（0600/root），日志星号掩码；可在服务器 shell 执行 `nyandesk-server secret reset` 重新生成。
- 管理后台可生成一次性免验证链接：token 放 URL fragment、单次使用、可绑 IP/权限、登录后 4 小时强制下线；详见 §26.7。

## 15.5 性能

- 解码在 Worker；`VideoFrame` 直接进 canvas/WebGL；避免拷贝。
- 音频 AudioWorklet；用户手势后启动。
- 全屏 + 指针锁定；`requestAnimationFrame` 渲染；掉帧统计。
- 延迟目标：浏览器到主机 p50 ≤ 45 ms（同区域），不作为电竞首选。
- 低功耗模式：降帧/降分辨率；后台标签暂停。

## 15.6 限制

- 浏览器不能作为被控端（不能采集桌面/注入输入）。
- 不能安装服务/驱动；不能绕过浏览器权限。
- 文件系统访问受限；剪贴板需权限。
- Safari/移动浏览器后台限制；游戏体验不如原生。
- 不提供 4:4:4/10-bit 保证；以浏览器解码能力为准。

---

# 16. Android 客户端

## 16.1 技术栈

| 项 | 选择 | 说明 |
|---|---|---|
| 框架 | .NET MAUI（.NET 10） | 与 Windows 共享 `NyanDesk.Core`（C#） |
| UI | XAML + C#；最终视觉按选定的 HTML 方案实现 | 原生控件、手势、无障碍 |
| 视频 | Android `MediaCodec` + `SurfaceView` | 通过 C# 绑定/JNI 调用 |
| 渲染 | Surface 直出；UI 叠加层 | 避免额外拷贝 |
| 网络 | 共享 Core + msquic 绑定 | QUIC；WebTransport 不需要 |
| 加密 | .NET BCL / libsodium | 与桌面同套件 |
| 最低版本 | Android 12（API 31） | 目标/编译 API 36；验证机 Android 16；无需 Android 12 真机 |
| ABI | arm64-v8a 为主；x86_64 模拟器 | 包体积优化 |
| 分发 | **仅 GitHub Releases APK** | 不进 Google Play/国内商店；自建 keystore 签名；提供 SHA-256 |

## 16.2 与 Windows 共用内核

共享 `NyanDesk.Core`：

- 协议编解码、握手、E2EE、会话状态机、设备模型、错误码。
- 网络抽象：QUIC 传输接口；平台实现不同。
- 文件传输、剪贴板协议、统计模型。
- 平台抽象：`IVideoDecoder`、`IRenderer`、`IInputSource`、`ISecureStorage`、`INetworkMonitor`。

不共享：

- Windows 采集/编码/输入注入（Android 不做被控）。
- WinUI 3 控件。
- 服务/助手/IPC。

## 16.3 功能

- 设备列表、9 位设备码、验证码、审批、二维码扫描。
- 会话：视频、触控、虚拟触控板、屏幕键盘、游戏摇杆/按钮、多屏切换、全屏/沉浸。
- 画质：分辨率/帧率/码率/编码器偏好；自适应；统计 HUD。
- 音频：回传播放；静音；音量。
- 文件：上传/下载、断点续传、SAF 目录选择。
- 剪贴板：文本/图片（受 Android 权限限制）。
- 安全：设备密钥（Android Keystore）、生物识别解锁、服务器配置与启用状态。
- P1：外接键盘/鼠标、手柄映射、多窗口/平板布局。

## 16.4 触控与游戏

- 单指/双指/三指手势；长按右键；双指滚动；捏合缩放。
- 虚拟触控板；悬浮键盘；修饰键。
- 游戏模式：横屏、沉浸、虚拟摇杆/按钮、映射编辑、透明度/大小、防误触。
- **不提供虚拟手柄**：手柄输入映射为键鼠；游戏若只认 XInput 则无法使用。
- 外接手柄：Android Gamepad API/`InputDevice` 读取，映射为键鼠或直接发送手柄状态（主机侧仍只能映射键鼠）。
- **连接信息悬浮窗**（必须）：当前延迟、中转服务器延迟、设备编码延迟、丢包率、网络类型（Wi-Fi/移动数据/有线）、连接类型（P2P/中继）、画质档位/自定义 Mbps；带遥测开关。详见 §28.9。
- 电池/温度提示；帧率/分辨率可在展开统计中查看。

## 16.5 权限与隐私

| 权限 | 用途 | 必需 |
|---|---|---|
| INTERNET | 连接 | 是 |
| ACCESS_NETWORK_STATE | 网络类型/计费提示 | 是 |
| CAMERA | 扫描二维码 | 可选 |
| POST_NOTIFICATIONS | 连接状态通知 | 可选 |
| READ/WRITE via SAF | 文件传输 | 用户选择 |
| RECORD_AUDIO | 不做（P0） | 否 |
| MediaProjection | **不使用**（不做被控） | 否 |
| AccessibilityService | **不使用**（不做被控） | 否 |

- 不申请“悬浮窗”除非游戏 HUD 需要（P1，需明确说明）。
- 不收集 IMEI/位置/通讯录；不上传通讯录；不默认遥测。
- 设备密钥存 Android Keystore；生物识别解锁可选。

## 16.6 性能

- 硬件解码优先；4K/120fps 以设备能力为准；不支持时协商降级。
- 120 Hz 屏幕：渲染与解码对齐；避免 UI 线程阻塞。
- 热/电：长时间游戏降帧/降亮；提示；不强制。
- 包体积：裁剪 ABI/资源；P0 目标 < 80 MB（含 .NET 运行时，尽量裁剪）。
- 启动：冷启动 ≤ 2.5 s（中端机）。

## 16.7 UI 方案（桃红主题 + 完整交互原型 v4）

用户要求：参考 UU 远程、向日葵、ToDesk 移动端的信息结构，重做为极简原创 HTML 方案，再实现 XAML。UI 配色确认为桃红；浅色与深色模式的图标均为桃红。

交付文件：

- `NyanDesk-Android-UI-Mockups.html`：4 套布局与「我的」页样式对照。
- `NyanDesk-Android-Prototype.html`：单机可点的完整交互原型，覆盖设备、远程、发现、我的、设置、安全、关于、会话、会话设置、文件传输与横屏。

4 套布局（全部桃红）：

| 方案 | 名称 | 风格 | 适合 |
|---|---|---|---|
| A | 纸白 / Paper | 纯白底、发丝分隔线、无卡片 | 默认 / 安静 |
| B | 雾灰 / Mist | 浅灰画布 + 白色圆角卡片 | 设备较多 |
| C | 暖砂 / Sand | 暖白纸感 + 桃红提示 | 家庭 / 陪伴 |
| D | 墨夜 / Ink | 石墨深色 + 桃红强调、描边卡片 | 夜间 / 游戏 |

- 主题色：浅色 `#D93B6F`，深色 `#FF7C9C`；应用图标在两种模式下均为桃红，非激活态用透明度区分。
- 「设置」含「深色模式开关」，切换后整套界面即时换肤。
- 会话页远程画面固定 16:10 居中；顶部旋转按钮打开 844×390 横屏预览。
- 会话性能浮窗：不再使用胶囊按钮；半透明、无边框、常驻显示；逐行两列排列（当前延迟、中转延迟、编码延迟、丢包率、网络类型、连接类型、画质档位）；不含任何开关。
- 快捷操作移到「会话设置」标题下方：旋转、声音、仅观看、更多（打开连接信息二级页）。
- 横屏性能浮窗：左上角、同款半透明无边框卡片，整卡可拖动；拖离左边缘收成设置图标，点按或拖回左边缘重新展开。
- 连接信息二级页（更多）：性能 7 项 + 被控端/主控端 IP + 传输/编解码/分辨率/帧率/码率 + 会话设备码/会话 ID/连接时长/流量；P2P 直连不显示中转 IP，使用中转时才显示中转 IP。
- 服务器设置：安全与设备 → 服务器设置，包含 IP/域名、端口、服务器密钥、证书指纹（可选）；保存并启用后应用可用；未启用时设备页显示「服务器未配置」并阻止发起连接。
- 一次性链接由服务器 Web 后台 API 生成；审计从客户端 UI 移除，只在服务器 Web 后台查询与导出。
- 会话设置按控制、显示、声音、安全、外设、更多分组；文件传输为独立浮层。
- 竖屏会话使用底部工具栏；横屏使用右侧竖向工具栏，减少对 16:10 画面的遮挡。
- 底部鼠标按钮可快速切换「屏幕触控 / 鼠标指针」，与会话设置的分段控件双向同步；显示设置增加「锁定画面缩放」。
- 设备搜索无结果时展示空状态与「手动连接」入口；关键图标按钮热区扩大到约 44–48dp，浅色模式次要文字对比度提高。
- UI 参考仅用于交互模式研究（TeamViewer、RustDesk、Guacamole、Moonlight/Sunshine、Microsoft RDP、Material Accessibility 等），不复制素材或代码；来源见原型侧栏与 README。
- 连接面板不显示画质档位；画质档位仅保留在会话连接信息中。网络类型统一标注 `WiFi`，不标注代际。
- 「我的」页移除设备信息区（头像/名称/在线），只保留连接、安全、通用分组；多语言禁用，仅 zh-CN，语言入口保留为 HTML 注释。
- 「关于」为二级页，包含构建时间、构建编号、证书时间、提交、分发渠道、签名、平台与加密信息。
- 所有图形用 CSS/SVG 原创绘制；参考仅用于信息结构，不复用布局、图标、配色。
- 方案选定后，按该方案的布局/色彩/组件落地为 MAUI XAML；HTML 仅作为设计稿，不作为运行时 UI。
- 允许混合：例如 B 的布局 + D 的会话配色。

## 16.8 隐藏调试设置（Android）

入口与认证：
- 关于 → 构建信息 → 「平台 Android 16 · arm64-v8a」在 1.8 秒间隔内连点 5 次 → 开发者验证弹层。
- 默认调试密码 `114514`；客户端只保存加盐哈希（原型用 FNV-1a 演示；生产用 PBKDF2-HMAC-SHA256 或 Argon2id），禁止明文。
- 连续 3 次失败锁定 60 秒；进入调试页 30 分钟后自动锁定；调试页不进入底部导航，不出现在页面地图。
- 调试页显示 `DEBUG` 标识与警告：仅开发/支持，日志回传需显式开启并脱敏。

| 设置项 | 默认 | 说明 |
|---|---|---|
| 日志回传 | 关 | 上传到 `POST /api/v1/debug/logs`；TLS；设备签名；单次 ≤10 MB gzip；保留 7 天 |
| 日志等级 | `Info` | `Off`/`Error`/`Warn`/`Info`/`Debug`/`Verbose` |
| 远程 debug 端口 | `9229` | 1024–65535；仅绑定 `127.0.0.1`；通过 adb forward 或已认证调试通道访问；不得暴露公网 |
| 调试 ID | 自动 | `ndbg-…`；用于支持定位，不包含密钥 |
| 立即上传一次日志 | — | 脱敏后上传一次 |
| 导出诊断包 | — | zip：构建信息、日志、脱敏配置；不含密钥/令牌 |
| 日志保留 | 7 天 | 本地与服务端一致 |

安全要求：
- 日志上传默认关闭；开启需明确确认；上传前脱敏密码、验证码、token、Cookie、Authorization、密钥；不记录屏幕内容。
- 调试端口不得监听 `0.0.0.0`；不得绕过鉴权；生产构建应移除或关闭该入口，调试密码必须由构建注入或重置，禁止沿用 `114514`。
- 审计调试解锁、设置变更、日志上传/导出；审计不记录日志正文。
- Android 原型已实现该流程：关于 → 平台字样连点 5 次 → 密码 → 调试页。

---

# 17. 协议规格

## 17.1 版本与标识

| 项 | 值 |
|---|---|
| 协议名 | NyanDesk Protocol |
| 版本 | `1`（`nd/1`） |
| ALPN（客户端-主机） | `nyandesk/1` |
| ALPN（中继） | `nyandesk-relay/1` |
| Web ALPN | `h3`（WebTransport over HTTP/3） |
| 字节序 | 网络字节序（大端） |
| 字符串 | UTF-8，长度前缀 |
| 最大控制消息 | 1 MiB（超过拒绝） |
| 最大视频帧 | 16 MiB（超过拒绝/强制 IDR） |
| 最大文件块 | 1 MiB |
| 最大剪贴板块 | 1 MiB |
| 默认空闲超时 | 30 s（控制）；60 s（会话） |
| 默认心跳 | 5 s |

## 17.2 传输映射

| 数据 | 传输 | 可靠性 | 优先级 |
|---|---|---|---|
| 握手/认证/审批 | QUIC 双向流 | 可靠 | 最高 |
| 会话控制 | QUIC 双向流 | 可靠 | 高 |
| 输入事件 | QUIC datagram | 不可靠 | 最高 |
| 视频帧 | QUIC datagram（可回退流） | 不可靠 | 高 |
| 音频帧 | QUIC datagram | 不可靠 | 高 |
| 光标形状/位置 | QUIC datagram | 不可靠 | 高 |
| 剪贴板 | QUIC 双向流 | 可靠 | 中 |
| 文件 | QUIC 双向流 | 可靠 | 中低 |
| 统计/心跳 | QUIC datagram/流 | 可不可靠 | 低 |
| WebTransport | HTTP/3 datagram + 双向流 | 按类型 | 按类型 |

## 17.3 帧格式（通用头）

所有应用层帧（加密前）使用固定头；AEAD 加密后附加 16 字节 tag。头部作为 AAD。

| 字段 | 长度 | 说明 |
|---|---|---|
| Magic | 2 B | `0x4E 0x44`（"ND"） |
| Version | 1 B | `1` |
| Type | 1 B | 帧类型 |
| Flags | 2 B | 关键帧/IDR/色度/HDR/分片等 |
| HeaderLen | 1 B | 头长度 |
| PayloadLen | 3 B | 负载长度（≤16 MiB） |
| SessionID | 8 B | 会话标识 |
| Sequence | 8 B | 每方向单调递增 |
| TimestampUS | 8 B | 单调时钟微秒 |
| StreamID | 4 B | 逻辑流 |
| Reserved | 4 B | 必须为 0 |

> 实现时以最终协议表为准；所有多字节字段大端；未识别 Flags 必须忽略而非崩溃；未识别 Type 必须返回 `ERROR_UNSUPPORTED` 而非断开（除非安全相关）。

## 17.4 帧类型

| Type | 名称 | 传输 | 说明 |
|---|---|---|---|
| `0x01` | HELLO | 流 | 版本/能力/随机数 |
| `0x02` | AUTH | 流 | 设备证书/签名/验证码证明 |
| `0x03` | AUTH_OK | 流 | 认证结果/会话参数 |
| `0x04` | AUTH_FAIL | 流 | 统一错误，不泄露细节 |
| `0x05` | CAPS | 流 | 能力列表 |
| `0x06` | MONITORS | 流 | 显示器列表 |
| `0x07` | SELECT_MONITOR | 流 | 选择显示器 |
| `0x08` | QUALITY | 流 | 画质/码率/帧率 |
| `0x09` | KEYFRAME_REQ | 流/datagram | 请求 IDR |
| `0x10` | VIDEO | datagram | 视频帧分片 |
| `0x11` | AUDIO | datagram | 音频帧 |
| `0x12` | CURSOR | datagram | 光标形状/位置 |
| `0x13` | INPUT | datagram | 键鼠/触控/手柄映射 |
| `0x20` | CLIPBOARD_OFFER | 流 | 剪贴板元数据 |
| `0x21` | CLIPBOARD_DATA | 流 | 剪贴板内容 |
| `0x22` | CLIPBOARD_ACK | 流 | 确认 |
| `0x30` | FILE_OFFER | 流 | 文件名/大小/哈希 |
| `0x31` | FILE_ACCEPT | 流 | 接受/拒绝/偏移 |
| `0x32` | FILE_CHUNK | 流 | 文件块 |
| `0x33` | FILE_DONE | 流 | 完成/校验 |
| `0x34` | FILE_CANCEL | 流 | 取消 |
| `0x40` | PERMISSION_REQ | 流 | 请求权限 |
| `0x41` | PERMISSION_RESULT | 流 | 批准/拒绝 |
| `0x50` | STATS | datagram/流 | 接收统计 |
| `0x51` | PING | datagram | 心跳 |
| `0x52` | PONG | datagram | 心跳响应 |
| `0x60` | DISCONNECT | 流 | 正常断开 |
| `0x7F` | ERROR | 流 | 错误码/原因 |

## 17.5 握手与认证

```mermaid
sequenceDiagram
  participant C as 主控端
  participant S as 信令/中继
  participant H as 被控端

  C->>S: HTTPS 获取配置/令牌
  C->>S: 创建会话（设备码+验证码）
  S->>H: 审批请求（设备名/IP/权限）
  H-->>S: 批准/拒绝
  S-->>C: 会话令牌/候选
  C->>H: QUIC 连接（P2P 或中继）
  C->>H: ND-HS/2 握手（X25519+Ed25519）
  H-->>C: 握手响应 + 证书 + SAS
  C->>H: Finished
  C->>H: HELLO/CAPS
  H-->>C: CAPS/MONITORS
  C->>H: SELECT_MONITOR/QUALITY
  H-->>C: VIDEO/AUDIO/CURSOR
  C->>H: INPUT
```

### 认证证明

- 主控端证明持有设备私钥：对 `transcript || session_nonce || role` 签名。
- 验证码作为附加因子：`HMAC(code_key, transcript)`；被控端用 Argon2id 校验固定码/哈希校验临时码。
- 被控端证明持有设备私钥：签名服务器/客户端随机数。
- 双方显示 6 位 SAS（首次配对）；用户确认后固定公钥。
- 失败统一返回 `AUTH_FAIL`；不区分“设备不存在/验证码错误/已锁定”。

## 17.6 视频帧

### 分片

- 一帧可拆为 N 个 datagram；每片含 `frame_id`、`frag_index`、`frag_count`、`frame_size`。
- 分片大小 ≤ 1100 B（含头/加密开销）；避免 IP 分片。
- 接收端 200 ms 内未收齐则丢弃；请求 IDR。
- 关键帧可走可靠流（按配置），避免大帧丢失导致长时间花屏。

### 帧头标志

| 位 | 含义 |
|---|---|
| 0 | Keyframe / IDR |
| 1 | 4:4:4 |
| 2 | 4:2:2 |
| 3 | 10-bit |
| 4 | HDR (PQ/HLG) |
| 5 | 分片开始 |
| 6 | 分片结束 |
| 7 | 光标已烧入 |
| 8 | 重复帧/无变化 |
| 9 | 编码器重置 |

### 编解码器描述

- AV1：序列头 OBU + 帧 OBU；WebCodecs 需要 `av1C` 描述；在会话开始时发送。
- VP9：无需额外描述；分辨率变化时重协商。
- H.264：SPS/PPS + `avcC` 描述；OpenH264/浏览器兼容。
- 关键帧前发送解码器配置；配置变更必须带新 sequence。

## 17.7 音频帧

- 头：`codec`、`sample_rate`、`channels`、`frame_samples`、`seq`、`timestamp`。
- Opus 20 ms 帧；每 datagram 1–3 帧；FEC 可选。
- 丢包：PLC；连续丢失 > 200 ms 淡出。
- 音频时间戳以采样计数；客户端对齐视频主时钟。

## 17.8 输入事件

| 字段 | 说明 |
|---|---|
| event_type | mouse_move / mouse_button / wheel / key / text / touch / gamepad_map |
| flags | absolute/relative、pressed、repeat |
| seq | 每会话单调 |
| timestamp_us | 客户端单调时钟 |
| x/y | 0–65535（绝对）或相对增量 |
| buttons | 位掩码 |
| wheel | 水平/垂直 |
| key_code | 扫描码/虚拟键 |
| text | UTF-8（Unicode 注入） |
| modifiers | Ctrl/Alt/Shift/Win |
| gamepad | 轴/按钮（仅用于映射为键鼠） |

- 每 datagram 最多 64 个事件；游戏模式不合并鼠标移动。
- 服务端限速；超出丢弃并计数。
- 断线/会话结束发送“释放所有按键”。

## 17.9 光标

- 形状：`shape_id`、宽高、热点、BGRA 位图（≤256×256）；缓存，避免重复发送。
- 位置：`x/y`、可见、形状 ID；客户端本地渲染。
- 游戏模式可关闭客户端光标，改用烧入光标。

## 17.10 文件传输

- `FILE_OFFER`：文件名、大小、SHA-256/BLAKE3、MIME、相对路径（可选）。
- `FILE_ACCEPT`：接受/拒绝、起始偏移（断点续传）、目标路径 ID。
- `FILE_CHUNK`：块序号、偏移、长度、数据、块哈希（可选）。
- `FILE_DONE`：总哈希、成功/失败。
- 目标路径由被控端用户选择；默认沙箱目录；禁止路径穿越/符号链接逃逸。
- 并发 4 流；每流独立窗口；总带宽可限。
- 失败可续传；取消要清理临时文件。

## 17.11 剪贴板

- `CLIPBOARD_OFFER`：类型（text/image/file-list）、大小、哈希、方向。
- `CLIPBOARD_DATA`：分块；文本 UTF-8；图片 PNG；文件列表仅路径。
- 需用户授权；可分别开关；大内容限 1 MiB 文本/16 MiB 图片。
- 不接受可执行文件自动写入；不自动打开链接。

## 17.12 统计与自适应

- 接收端每 100 ms 发送 `STATS`：
  - 接收码率、丢包率、RTT、jitter、解码耗时、渲染掉帧、jitter buffer。
- 发送端据此调整：
  - 码率（主）、帧率（次）、分辨率（再次）、色度/位深（最后）。
- 滞回：连续 3 个周期恶化才降；连续 10 个周期良好才升。
- 统计同时用于 HUD 和审计（不含内容）。

## 17.13 状态机

```mermaid
stateDiagram-v2
  [*] --> Idle
  Idle --> Signaling: 输入设备码
  Signaling --> Connecting: 审批通过
  Connecting --> Handshaking: QUIC 建立
  Handshaking --> Active: E2EE 完成
  Active --> Degraded: 丢包/降级
  Degraded --> Active: 恢复
  Active --> Reconnecting: 断线
  Degraded --> Reconnecting: 断线
  Reconnecting --> Handshaking: 重连
  Reconnecting --> Closed: 超时/拒绝
  Active --> Closed: 断开
  Closed --> [*]
```

- 任何状态都必须可取消；取消后释放资源。
- 重连最多 10 次指数退避（1s→30s）；可手动重试。
- 版本不兼容直接 `Closed` 并提示升级。

## 17.14 错误码

| 码 | 名称 | 说明 | 客户端行为 |
|---|---|---|---|
| 1001 | `INVALID_CODE` | 设备码/验证码错误 | 提示重试，不泄露细节 |
| 1002 | `CODE_EXPIRED` | 临时码过期 | 提示刷新 |
| 1003 | `RATE_LIMITED` | 尝试过多 | 显示倒计时 |
| 1004 | `DEVICE_OFFLINE` | 设备不在线 | 提示稍后/唤醒 |
| 1005 | `PERMISSION_DENIED` | 审批拒绝/权限不足 | 显示所需权限 |
| 1006 | `UNSUPPORTED_CODEC` | 无公共编解码器 | 提示升级/换设备 |
| 1007 | `CAPTURE_FAILED` | 采集失败 | 显示降级/诊断 |
| 1008 | `SECURE_DESKTOP_DENIED` | 安全桌面未授权 | 占位，不崩溃 |
| 1009 | `RELAY_FULL` | 中继满载 | 切换节点/稍后 |
| 1010 | `VERSION_MISMATCH` | 协议不兼容 | 提示升级 |
| 1011 | `REPLAY_DETECTED` | 重放/序列异常 | 断开并告警 |
| 1012 | `AUTH_FAILED` | 认证失败 | 重新配对 |
| 1013 | `SESSION_TIMEOUT` | 会话超时 | 重连 |
| 1014 | `FILE_REJECTED` | 文件被拒绝 | 显示原因 |
| 1015 | `CLIPBOARD_TOO_LARGE` | 剪贴板超限 | 提示 |
| 1016 | `INTERNAL` | 内部错误 | 诊断 ID |
| 1017 | `NO_DISPLAY` | 被控端无可用显示器（合盖/关屏） | 提示接显示器或 HDMI/DP 欺骗器 |

## 17.15 局域网发现

- mDNS/DNS-SD（RFC 6762/6763）广播 `_nyandesk._udp.local`。
- TXT：设备码、协议版本、公钥指纹、能力摘要；不包含敏感信息。
- 发现后可直连；仍需 E2EE 与审批。
- 可关闭广播；企业环境默认关闭。

---

# 18. 数据模型与配置规范

## 18.1 实体关系

```mermaid
erDiagram
  DEVICE ||--o{ DEVICE_KEY : has
  DEVICE ||--o{ SESSION : initiates
  DEVICE ||--o{ SESSION : hosts
  DEVICE ||--o{ AUDIT_EVENT : produces
  USER ||--o{ DEVICE : owns
  SESSION ||--o{ AUDIT_EVENT : logs
  RELAY_NODE ||--o{ SESSION : carries
```

## 18.2 配置项（服务器）

| 键 | 默认 | 说明 |
|---|---|---|
| `server.listen` | `0.0.0.0:443` | HTTPS/QUIC |
| `server.publicUrl` | 必填 | 对外 URL |
| `tls.mode` | `self-signed-ca` | `self-signed-ca`/`acme`/`manual` |
| `tls.caCert` | 自动生成 | 自签名 CA 证书路径 |
| `tls.leafCert` | 自动签发 | 叶子证书路径 |
| `tls.requirePinning` | `true` | 原生客户端证书固定 |
| `db.connection` | 必填 | PostgreSQL |
| `relay.installSecretLength` | `114`（固定） | 首次启动生成，仅显示一次；发布构建不允许其他值 |
| `relay.installSecretClasses` | `digit,upper,lower,symbol` | 四类字符均至少 1 个 |
| `relay.installSecretCharset` | 94 个可打印 ASCII | 生成后 CSPRNG 洗牌 |
| `relay.secretFile` | `/var/lib/nyandesk/secrets/relay.xlkey` | 强加密保存的 114 字符密码 |
| `relay.masterKeyMode` | `auto` | `auto`（TPM 优先）/`file` |
| `relay.masterKeyFile` | `/etc/nyandesk/master.key` | 无 TPM 时的 master key，0600/root |
| `relay.secretResetCommand` | `nyandesk-server secret reset` | shell 重置密码 |
| `web.bootstrapDeviceName` | `xiaoluo114514QAQ` | 无设备登录时的兜底设备名 |
| `relay.maxSessions` | `1000` | 中继并发 |
| `relay.perSessionMbps` | `100` | 单会话上限 |
| `auth.tempCodeTtl` | `600` | 秒 |
| `auth.maxAttempts` | `5` | 每设备/窗口 |
| `auth.lockout` | `300` | 秒 |
| `audit.retentionDays` | `30` | 天 |
| `telemetry.export` | `false` | 默认关闭 |
| `turn.enabled` | `true` | STUN/TURN |
| `turn.realm` | `nyandesk` | TURN realm |
| `log.level` | `info` | 不记录内容 |
| `log.ipMode` | `truncate` | `full`/`truncate`/`hash` |

## 18.3 配置项（客户端）

| 键 | 默认 | 说明 |
|---|---|---|
| `server.url` | 空 | 自托管地址 |
| `device.name` | 主机名 | 显示名 |
| `device.code` | 自动 | 9 位 |
| `security.requireApproval` | `always` | `always`/`allowlist`/`unattended` |
| `security.allowSecureDesktop` | `false` | UAC/锁屏 |
| `security.fixedPassword` | 空 | 可选 |
| `security.tempCodes` | 空 | 多组临时码：字符集/长度/过期/次数 |
| `security.settingsLock` | `true` | 远控期间锁定本机设置 |
| `network.relayUrl` | 空 | 指定中转 IP/域名 |
| `network.preferIpv6` | `true` | IPv6 优先直连/打洞 |
| `capture.priority` | `dxgi,wgc,gdi` | 采集顺序 |
| `capture.hdr` | `tonemap` | `tonemap`/`off` |
| `encode.codec` | `auto` | `auto`/`av1`/`vp9`/`h264` |
| `encode.bitrateMbps` | `auto` | 1–300 |
| `encode.fps` | `auto` | 30–240 |
| `encode.chroma` | `auto` | `auto`/`444`/`422`/`420` |
| `audio.enabled` | `true` | 回传 |
| `audio.muteLocal` | `false` | 本地静音 |
| `input.gameMode` | `auto` | `auto`/`on`/`off` |
| `privacy.dimDisplay` | `false` | 防窥辅助 |
| `ui.theme` | `system` | `dark`/`light`/`system` |
| `ui.reduceMotion` | `system` | 减少动画 |
| `log.level` | `info` | 本地日志 |
| `debug.enabled` | `false` | 仅 `--debug`/Debug 构建 |
| `debug.logUpload` | `false` | 脱敏后上传 |
| `debug.logLevel` | `info` | 调试日志等级 |
| `debug.remotePort` | `9229` | 仅 localhost |
| `debug.mobileLogRelay` | `false` | PC 中转 Android 调试日志 |
| `debug.retentionDays` | `7` | 本地与服务端保留 |
| `debug.passwordHash` | 空 | Android 调试密码哈希，禁止明文 |

## 18.4 密钥与机密管理

- 设备私钥：TPM/DPAPI/Keystore；不导出。
- 服务器 TLS 私钥：文件权限 0600 / 密钥管理服务。
- 114 字符安装密钥：仅首次日志；Argon2id 哈希落盘；不写入环境变量示例。
- JWT 签名密钥：启动生成/外部注入；轮换；不写日志。
- 数据库密码：环境/密钥文件；不写仓库。
- 中继节点：mTLS 证书；短期令牌；可撤销。
- 备份：加密；密钥分离；恢复演练。

## 18.5 数据库迁移

- 向前兼容；先加列/表，后删旧列；禁止破坏性迁移在同一版本。
- 迁移脚本版本化；启动时自动迁移可配置。
- 回滚：保留上一版本备份；迁移失败不启动。
- 审计表只追加；删除通过归档/分区。

---

# 19. 性能预算与 SLO

## 19.1 场景 SLO

| 场景 | 分辨率/帧率 | 编码 | 网络 | 目标 p50 | 目标 p95 | 码率 |
|---|---|---|---|---|---|---|
| 办公 LAN | 1080p60 | AV1/H.264 | 1 Gbps, RTT<2ms | ≤ 10 ms | ≤ 18 ms | 6–12 Mbps |
| 办公 WAN | 1080p60 | AV1/H.264 | RTT 20ms, 0.5% 丢包 | ≤ 30 ms | ≤ 50 ms | 6–12 Mbps |
| 游戏 LAN | 1440p120 | AV1/H.264 | 2.5 Gbps, RTT<2ms | ≤ 15 ms | ≤ 25 ms | 25–50 Mbps |
| 游戏 WAN | 1080p120 | AV1/H.264 | RTT 20ms, 1% 丢包 | ≤ 40 ms | ≤ 65 ms | 15–35 Mbps |
| 4K 办公 | 4K60 | AV1/H.264 | LAN | ≤ 25 ms | ≤ 40 ms | 40–80 Mbps |
| Web 办公 | 1080p60 | H.264/VP9/AV1 | RTT 20ms | ≤ 45 ms | ≤ 80 ms | 5–12 Mbps |
| Android 游戏 | 1080p120 | H.264/AV1 | Wi-Fi 6, RTT<5ms | ≤ 25 ms | ≤ 45 ms | 15–35 Mbps |

> 4K/120/240 为 P1/P2 目标；P0 保证 1440p120（硬件允许）与 1080p144。

## 19.2 资源预算

| 组件 | 预算 |
|---|---|
| UI 冷启动 | ≤ 1.5 s（SSD，中端 CPU） |
| 服务启动 | ≤ 2 s |
| 连接建立（LAN） | ≤ 2 s |
| 连接建立（WAN） | ≤ 5 s |
| 中继切换 | ≤ 1.5 s |
| 采集线程 CPU | ≤ 3% 单核（1080p60） |
| 硬件编码 GPU | ≤ 25%（1080p60） |
| 软件编码 CPU | ≤ 1.5 核（720p60） |
| 内存（UI） | ≤ 300 MB |
| 内存（服务+Agent） | ≤ 250 MB |
| Android 解码 | 硬件；≤ 15% 电量/小时增量（1080p60） |
| 空闲 CPU | ≤ 1% |

## 19.3 稳定性

- 8 小时连续会话：内存增长 ≤ 5%；无句柄泄漏；无崩溃。
- 100 次连接/断开：无泄漏；设备码稳定；密钥不重复。
- 100 次 UAC 切换：不崩溃；恢复 ≤ 500 ms。
- 显示器热插拔 50 次：自动恢复。
- 网络切换（Wi-Fi↔5G）20 次：QUIC 迁移或 1.5 s 内重连。
- 中继节点故障：1.5 s 内切换；画面中断 ≤ 2 s。

## 19.4 测量方法

- 端到端延迟：240/1000 fps 高速相机拍摄“主机动作→客户端显示”，取 p50/p95；同时记录软件时间戳。
- 输入延迟：光电/高速相机；鼠标点击→画面变化。
- 帧率/掉帧：客户端统计 + GPU 捕获；避免只信编码器计数。
- 网络：`tc netem` / 网络模拟器；RTT 0/20/60/120 ms；丢包 0/0.5/1/3/5%；抖动。
- CPU/GPU：ETW/GPUView/PresentMon（如许可证允许）；Windows 性能计数器。
- Android：`dumpsys gfxinfo`、`adb shell dumpsys SurfaceFlinger`、电池统计。
- Web：Chrome tracing、`PerformanceObserver`、WebCodecs 统计。
- 每次发布生成基准报告；回归超过 10% 必须解释。

---

# 20. 跨端设计系统与 UI 验收

## 20.1 设计原则

- **一眼看懂连接状态**：在线/离线/直连/中继/延迟/画质。
- **安全可见**：被控指示、权限、审计入口、断开按钮始终可达。
- **游戏不挡画面**：HUD 可隐藏；工具栏自动淡出；误触防护。
- **办公不花哨**：信息密度适中；键盘可达；不强制动画。
- **移动端单手可用**：主要操作在拇指区；危险操作二次确认。

## 20.2 设计 Token（跨端）

| Token | Windows | Android | Web |
|---|---|---|---|
| 主色 | `#35D6C8` | 同 | 同 |
| 次色 | `#7C5CFF` | 同 | 同 |
| 强调 | `#FF8FB1` | 同 | 同 |
| 背景深 | `#0E1116` | 同 | 同 |
| 背景浅 | `#F7F8FB` | 同 | 同 |
| 圆角 | 8/12 | 12/20 | 8/12 |
| 间距 | 4/8/12/16/24/32 | 4/8/12/16/24 | 4/8/12/16/24/32 |
| 字体 | Segoe UI Variable | 系统 | 系统栈 |
| 图标 | Fluent | Material/Fluent | Fluent SVG |

## 20.3 关键界面验收

| 界面 | 验收 |
|---|---|
| 首页 | 设备码 3 秒内可复制；验证码可刷新；状态可解释 |
| 连接审批 | 显示请求者、权限、时限；默认拒绝；键盘可达 |
| 会话 | 延迟/帧率/码率可见；工具栏可隐藏；全屏可退出 |
| 游戏 | 虚拟摇杆不遮挡关键 UI；HUD 可关；误触防护 |
| 文件 | 进度/速度/剩余时间；失败可续传；路径可见 |
| 设置 | 安全项有解释；危险项二次确认；可恢复默认 |
| 错误 | 人类可读 + 诊断 ID；不泄露敏感信息 |
| 无障碍 | 屏幕阅读器可读；高对比度；200% 缩放 |

## 20.4 文案规范

- 不使用恐吓式文案；不使用“绝对安全”等绝对化承诺。
- 安全提示必须说明“能防什么/不能防什么”。
- 游戏限制必须提前说明（无虚拟手柄、反作弊可能拦截）。
- 错误文案：发生了什么 → 为什么 → 怎么办 → 诊断 ID。

---

# 21. 仓库结构、构建与工程规范

## 21.1 Monorepo 结构

```text
nyandesk/
├─ src/
│  ├─ NyanDesk.Core/              # C# 共享：模型、协议状态机、错误码
│  ├─ NyanDesk.Crypto/            # C# 共享：套件、握手、密钥管理抽象
│  ├─ NyanDesk.Transport/         # C#：QUIC 客户端/服务端封装、信令
│  ├─ NyanDesk.Desktop/           # WinUI 3 主控/被控 UI
│  ├─ NyanDesk.Service/           # Windows Service（LocalSystem）
│  ├─ NyanDesk.Agent/             # C# 用户会话代理（编排）
│  ├─ NyanDesk.Agent.Native/      # C++20：采集、编码、音频、输入
│  ├─ NyanDesk.SecureHelper/      # C++20：安全桌面采集/输入（uiAccess）
│  ├─ NyanDesk.Capture/           # C++20：DXGI/WGC/GDI 抽象
│  ├─ NyanDesk.Codec/             # C++20：MF + 软件编码器
│  ├─ NyanDesk.Audio/             # C++20：WASAPI + Opus
│  ├─ NyanDesk.Android/           # .NET MAUI 主控端
│  ├─ NyanDesk.Web/               # TypeScript + React Web 主控
│  ├─ NyanDesk.Server/            # ASP.NET Core 10 控制面
│  ├─ NyanDesk.Edge/              # C++20：ngtcp2/nghttp3 QUIC/WebTransport
│  ├─ NyanDesk.Admin/             # Blazor 管理台
│  └─ NyanDesk.Shared/            # 跨语言协议常量（生成）
├─ tests/
│  ├─ unit/
│  ├─ integration/
│  ├─ security/
│  ├─ perf/
│  └─ e2e/
├─ docs/
│  ├─ NyanDesk-SPEC.md
│  ├─ PROTOCOL.md
│  ├─ THREAT-MODEL.md
│  ├─ THIRD_PARTY_NOTICES.md
│  └─ adr/                        # 架构决策记录
├─ build/
│  ├─ cmake/
│  ├─ msix/                       # 可选
│  └─ installer/
├─ tools/
│  ├─ license-gate/
│  ├─ protocol-gen/
│  └─ perf-harness/
├─ third_party/
└─ .github/workflows/
```

## 21.2 技术栈与版本

| 项 | 版本/说明 |
|---|---|
| .NET | 10 LTS |
| Windows App SDK | 2.x（当前稳定） |
| WinUI | 3 |
| MSVC | VS 2022/2026 最新 v143/v144 工具集 |
| C++ | C++20 |
| CMake | 3.30+ |
| vcpkg | manifest 模式 |
| Android | .NET MAUI；Android SDK 35/36；NDK r27+ |
| Node | 22 LTS |
| TypeScript | 5.x |
| React | 19 |
| Vite | 6+ |
| PostgreSQL | 17 |
| ngtcp2/nghttp3 | 最新稳定 |
| msquic | 最新稳定（MIT） |
| OpenSSL/BoringSSL | 最新安全版本 |

## 21.3 依赖管理

- .NET：Central Package Management；锁定版本；NuGet 源映射；禁止浮动版本。
- C++：vcpkg manifest + baseline；二进制缓存可选；禁止无 license 字段的 port。
- Web：`package.json` + lockfile；`npm ci`；禁止 postinstall 脚本；依赖最小化。
- 容器：固定 digest；非 root；只读根；最小镜像。
- 所有依赖必须记录：名称、版本、SPDX、URL、用途、是否可替换。

## 21.4 代码规范

- C#：`nullable enable`；TreatWarningsAsErrors；StyleCop/Analyzers；`async` 全链路；禁止 `.Result`/`.Wait()`；取消令牌。
- C++：C++20；RAII；禁用裸 `new/delete`；`wil`/`ComPtr`；`/W4 /WX`；clang-format；clang-tidy；禁止异常跨 COM 边界。
- TypeScript：strict；ESLint；Prettier；禁止 `any`（除边界）；Zod 校验外部数据。
- 协议：所有字段长度/边界校验；fuzz 目标；错误码统一。
- 日志：结构化；级别；关联 ID；脱敏；不记录内容。
- 注释：解释“为什么”，不解释“是什么”；公共 API 必须文档注释。
- 提交：Conventional Commits；PR 模板；每个 PR 一个主题。

## 21.5 CI/CD

| 阶段 | 内容 |
|---|---|
| Lint | 格式、静态分析、许可证头 |
| Build | Windows x64/ARM64、Linux x64、Android、Web |
| Test | 单元、集成、E2E、协议 fuzz 冒烟 |
| License | allowlist 门禁；SBOM 生成 |
| Security | 依赖漏洞、 secrets 扫描、SAST |
| Perf | 基准回归（可选 nightly） |
| Package | 安装包、APK、容器镜像 |
| Sign | Authenticode、APK 签名、容器签名 |
| Release | 校验和、SBOM、发布说明 |

- 受保护分支；必须 PR + review；禁止直推 main。
- 构建产物不可变；每次发布可追溯到 commit。
- 签名密钥在 HSM/离线；CI 只拿短期凭据。
- 发布通道：stable / beta / nightly；更新清单签名。

## 21.6 版本与兼容

- 产品 SemVer；协议版本独立（`nd/1`）。
- 客户端/服务器至少兼容最近 2 个 minor。
- 协议新增字段必须可选；删除字段需 major。
- 服务器先升级；客户端向后兼容；功能开关。
- 设备码格式稳定；密钥轮换不影响设备码（除非重置）。

---

# 22. 里程碑与交付计划（无时间估算）

## 22.1 M0 规格与合规冻结

**交付：**

- Spec v1.0 评审通过。
- 依赖 allowlist、SBOM 模板、THIRD_PARTY_NOTICES 模板。
- 威胁模型评审记录。
- Android UI 方案选定（见 HTML 原型）。
- 代码签名证书/域名/服务器环境确认。

**退出：** 人类签字；所有开放问题有结论或明确延后。

## 22.2 M1 骨架与 WinUI 3 壳

**交付：**

- Monorepo、CMake/解决方案、CI。
- WinUI 3 壳：自定义标题栏、Mica、NavigationView、首页/设备/设置空页。
- 服务安装/卸载；Agent/Helper 占位进程；命名管道 IPC。
- 设备密钥生成、9 位设备码、二维码。
- 托盘、单实例、协议激活。

**退出：**

- 干净 Windows 11 安装后可启动、可卸载。
- 无 Win32 标题栏；Snap/双击/右键菜单正常。
- 设备码稳定；密钥存 TPM/DPAPI。
- 服务最小特权；IPC 有 ACL。

## 22.3 M2 采集与编码

**交付：**

- DXGI/WGC/GDI 采集抽象；多显示器；光标元数据。
- Media Foundation 硬件编码；软件 AV1/VP9/H.264 回退。
- 本地预览窗口；性能 HUD；采集/编码统计。
- 采集失败矩阵；ACCESS_LOST 恢复；热插拔。

**退出：**

- 1080p60 本地预览稳定 30 分钟。
- 1440p120（硬件允许）可运行。
- 100 次分辨率切换/热插拔不崩溃。
- 性能达到 §19 预算的 80%。

## 22.4 M3 传输与会话

**交付：**

- QUIC 传输（msquic）；信令；P2P 打洞；中继。
- ND-HS/2 数据面握手；E2EE；重放防护；重密钥。
- 输入通道；键鼠；光标本地预测。
- 两台机器跨 NAT 连接；断线重连；中继切换。

**退出：**

- 跨 NAT 直连/中继均可；切换 ≤ 1.5 s。
- 重放/篡改测试失败即断开。
- 中转抓包无法解密。
- 输入延迟在 LAN ≤ 8 ms 附加。

## 22.5 M4 Android 与 Web 主控

**交付：**

- Android MAUI 共享 Core；MediaCodec/SurfaceView；触控/虚拟鼠标/键盘；设备列表；统计。
- Web React；WebCodecs；WebTransport；WebSocket 回退；键鼠/全屏/文件。
- 两端连接 Windows 被控；断线重连。

**退出：**

- Android 1080p60 稳定；触控可用。
- Web Chrome/Edge 可用；Safari 26.4+ 基本可用。
- 两端均可完成“连接→操作→断开”。

## 22.6 M5 安全桌面、文件、剪贴板、音频

**交付：**

- SecureHelper；UAC/登录/锁屏采集/输入；可选开关。
- 文件传输（断点续传/哈希/路径策略）。
- 剪贴板文本/图片（可选文件列表）。
- WASAPI loopback + Opus；音画同步。
- 审计日志哈希链。

**退出：**

- UAC 界面可见可控；管理员程序启动不崩溃。
- 关闭安全桌面控制时占位、不崩溃。
- 文件/剪贴板/音频通过安全与功能测试。
- 审计可导出/校验。

## 22.7 M6 游戏模式与画质

**交付：**

- 游戏模式自动检测；高刷；4:4:4（能力允许）；HDR 色调映射。
- 指针锁定；原始输入；虚拟摇杆/按钮映射；HUD。
- 自适应码率/帧率/分辨率；统计解释。
- 游戏兼容测试（DX11/DX12/Vulkan/OpenGL；全屏/无边框）。

**退出：**

- 1440p120 LAN p95 ≤ 25 ms（硬件允许）。
- 全屏游戏可采集；受保护内容黑屏可解释。
- 4:4:4 能力探测与回退正确。
- 反作弊限制有明确提示。

## 22.8 M7 安全与发布

**交付：**

- 威胁模型复核；渗透测试修复；协议 fuzz。
- 依赖漏洞清零/豁免记录；SBOM；许可证审计。
- 安装包/APK/容器签名；更新签名；回滚。
- 文档：安装、排障、安全白皮书、隐私政策。

**退出：**

- 无高危/严重漏洞。
- 干净机器安装/卸载/升级通过。
- 发布产物可验证签名与 SBOM。
- 安全评审签字。

## 22.9 M8 P1/P2

按功能表逐项交付；每项独立验收、独立开关、独立审计。

---

# 23. 测试与验收

## 23.1 功能测试矩阵

| 维度 | 覆盖 |
|---|---|
| Windows | Windows 10 22H2、Windows 11 22H2/23H2/24H2/25H2 |
| GPU | NVIDIA GTX/RTX、AMD RX、Intel 核显/Arc、混合显卡 |
| 显示器 | 单屏/双屏/三屏、竖屏、4K、HDR、不同 DPI、热插拔 |
| 游戏 | DX11/DX12/Vulkan/OpenGL、全屏/无边框、反作弊样本 |
| 网络 | LAN、Wi-Fi 5/6、5G、4G、对称 NAT、双重 NAT、IPv6 |
| 安全桌面 | UAC、登录、锁屏、Ctrl+Alt+Del、管理员程序 |
| 客户端 | Windows、Android 12–16、Chrome/Edge/Firefox/Safari |
| 异常 | 断网、断电、睡眠/唤醒、显示器拔出、GPU 重置 |

## 23.2 安全测试

- 握手：错误签名、错误证书、重放、降级、截断、超大字段。
- 验证码：暴力、枚举、时序、锁定绕过。
- IPC：低权限进程冒充 UI/Agent；命名管道劫持；共享内存越界。
- 助手：未签名/错误路径/错误 token；安全桌面越权。
- 中转：恶意中转篡改/重放/丢弃；零知识验证。
- Web：XSS、CSRF、CSP 绕过、WebTransport 鉴权、WASM 内存。
- Android：Intent 重定向、Keystore 提取、剪贴板泄漏、WebView（如有）。
- 文件：路径穿越、符号链接、覆盖系统文件、压缩炸弹。
- 更新：签名替换、降级、镜像劫持。
- 隐私：日志/崩溃转储不含内容/密钥。
- API：IDOR、BOLA、BFLA、SQLi、SSRF、命令注入、超长/畸形 JSON、慢速攻击、限流绕过。
- Web 登录/一次性链接：暴力破解、用户枚举、token 重放、过期、IP 绑定、4 小时强制下线、撤销。
- 证书：CA 安装/卸载、指纹校验、叶子轮换、过期、错误 SAN、固定证书绕过。
- IP 风控：伪造 X-Forwarded-For、日志注入、排行榜准确性、失败永久/成功 180 天保留。
- 供应链：依赖漏洞、SBOM、provenance、测试证书残留、签名替换。
- 按 OWASP ASVS 5.0 Level 2/3 逐项核验；管理台/中继按 Level 3。

## 23.3 性能测试

- 按 §19 场景逐项测量；记录 p50/p95/p99。
- 网络模拟：`tc netem`；分片/乱序/重复。
- 8 小时 soak；内存/句柄/GPU 内存。
- 100 次连接/断开；100 次 UAC；50 次热插拔。
- Android 热/电/后台/锁屏；Web 后台标签。
- 回归阈值：p95 延迟 +10% 或码率 +20% 需解释。

## 23.4 UAC/安全桌面测试

| 用例 | 期望 |
|---|---|
| 开启安全桌面控制，触发 UAC | 500 ms 内可见，可点击/输入 |
| 关闭安全桌面控制，触发 UAC | 占位帧 + 提示，会话不断，不崩溃 |
| 登录界面 | 可选可见/可控；失败降级 |
| Ctrl+Alt+Del | SendSAS 生效（策略允许时） |
| Helper 被终止 | 自动重启/禁用，不崩溃 |
| 连续 100 次 UAC | 无泄漏/崩溃 |
| 安全桌面切换回普通桌面 | DXGI 恢复，IDR，无花屏 |
| 非管理员用户 | 普通桌面可控；UAC 依赖 Helper |
| 管理员程序启动 | 不卡死；输入可注入 elevated 窗口 |

## 23.5 验收清单（P0）

- [ ] Windows 11 安装/卸载干净。
- [ ] 无 Win32 标题栏；Snap/DPI/多屏正常。
- [ ] 9 位设备码 + 临时/固定验证码。
- [ ] 连接审批/无人值守。
- [ ] 多屏切换/全屏。
- [ ] 键鼠/触控/游戏模式。
- [ ] DXGI/WGC/GDI 采集与降级。
- [ ] UAC/锁屏可选控制；不崩溃。
- [ ] AV1/VP9/H.264 协商与回退。
- [ ] 4:4:4/HDR 色调映射（能力允许）。
- [ ] 文件传输/剪贴板/音频。
- [ ] P2P/中继/切换。
- [ ] E2EE/零知识中转/重放防护。
- [ ] Android/Web 主控可用。
- [ ] 审计/日志脱敏。
- [ ] 许可证/SBOM/签名。
- [ ] 性能达标。
- [ ] 无内核驱动/无专有 SDK。

---

# 24. 风险与开放问题

## 24.1 风险

| 风险 | 影响 | 缓解 |
|---|---|---|
| uiAccess 助手签名/部署复杂 | UAC/管理员程序控制不可用 | 签名流水线；Program Files；TokenUIAccess；失败降级不崩溃 |
| WebTransport 仍是 I-D | 服务器/浏览器兼容波动 | 版本协商；WebSocket 回退；集成测试 |
| Android MAUI 视频性能 | 高帧率/低延迟不达标 | SurfaceView + MediaCodec 原生；共享 Core；必要时原生绑定 |
| 4:4:4/10-bit 硬解支持有限 | 画质承诺落空 | 能力协商；4:2:0 回退；HUD 明示 |
| AV1 硬编覆盖不全 | 老 GPU 只能 H.264 | 能力探测；VP9/H.264 回退；软件 AV1 限制分辨率 |
| H.264 专利 | 分发合规 | H.264 默认启用（OpenH264/OS MFT）；HEVC 默认关闭；NOTICE；法律复核 |
| 反作弊拦截合成输入 | 游戏不可控 | 明确提示；不绕过；键鼠映射；建议本地手柄 |
| NAT 穿透失败 | 只能中继/延迟高 | 多候选；中继自动切换；IPv6；TURN |
| 中继滥用 | 带宽/合规风险 | 令牌/配额/限流/封禁/审计 |
| 114 位密码可用性 | 管理员保存困难 | 固定 114 字符；仅首次显示；可轮换；`.xlkey` 加密备份 |
| 无虚拟显示/虚拟手柄 | 功能缺口 | 明确非目标；HDMI 假负载；键鼠映射；P1 评估外设方案 |
| Windows 10 兼容 | WinUI3/图形差异 | 主要支持 Win11；Win10 尽力；功能降级 |
| 供应链攻击 | 后门/漏洞 | 锁定/签名/SBOM/可复现/审计 |
| 法律/出口合规 | 分发受限 | 法律评估；加密通知；区域限制 |

## 24.2 开放问题（需要人类确认）

1. Android UI 方案延后（A/B/C/D 暂不选）；不阻塞 P0 协议/服务端开发。
2. 服务器操作系统与公网 IP/端口是否已确定？无域名时默认 `self-signed-ca`。
3. Windows 10 是否必须支持，还是仅 Windows 11？
4. 是否接受默认“无遥测”，崩溃报告需手动导出？
5. 是否需要 P0 就支持 4K/120 或 1440p/240？当前 P0 以 1440p120 为上限。
6. 是否需要语音通话进入 P0？（当前 P1）
7. Linux 单文件安装器是否允许联网安装依赖，还是必须完全离线自带依赖？

## 24.3 已冻结的决策（不再讨论）

- 产品名：NyanDesk / 喵桌；协议 Scheme：`nyandesk://` + `xlrd://`。
- 代码签名：自签名私有 CA + 代码签名叶子证书；内置根 SPKI/Ed25519 更新公钥；根证书需手动安装到 Trusted Root 才能启用 uiAccess；不申请公共 CA。
- 114 字符服务器密码为**字面 114 字符**：数字+大写+小写+特殊符号，四类均至少 1 个，CSPRNG 生成后洗牌。
- `.xlkey` 的 master key：`auto` 模式，TPM 2.0 可用则 TPM seal；否则 `/etc/nyandesk/master.key`（0600/root）+ machine-id + Argon2id；不依赖 TPM，兼容阿里云 ECS（vTPM 需实例支持/启用）。
- 严格宽松协议；不复用 Sunshine（GPL-3.0）；无 NVFBC/专有 Capture SDK（已确认 DXGI/WGC/GDI）。
- 零内核驱动；无虚拟屏/隐私屏驱动/虚拟手柄。
- Android 仅主控；不做 MediaProjection/Accessibility；最低 Android 12（API 31）；仅 GitHub Releases 分发。
- Windows 用 WinUI 3；禁用 Win32 标题栏。
- 服务器自托管单租户；9 位设备码 + 验证码；114 字符安装密钥；默认自签名 CA。
- Web 登录：已登录设备名 + 114 位服务器密码 + 可选 TOTP；`.xlkey` 强加密保存，shell 可重置；无设备时兜底 `xiaoluo114514QAQ`；明确不做仅密码。
- Linux 产物：单文件自解压安装器 + Docker 模板；安装依赖后删除自身；彩色提示 + `-h/--help` 示例。
- 代码签名：开发/自用自签名（根证书只装自己机器）；公开 GitHub 首选 SignPath Foundation（免费 OSS），备选 Certum/Azure/OV。
- 构建脚本定名：`win_build.ps1`、`wsl_auto_sh.ps1`、`linux_build.sh`、`adb_build.ps1`。
- 编码支持 H.264/AV1/VP9；HEVC 硬件可选；码率 1–300 Mbps；预设 3/8/16/30 Mbps。
- 连接悬浮窗必须显示 7 项连接信息与遥测开关；画质显示档位名。
- 无第三方中继；不做商标检索；Windows/Android 连接信息悬浮窗必须实现。
- 登录/控制面强加密；数据面性能优先；Web 一次性链接 4 小时；失败 IP 永久榜、成功 IP 180 天。
- P0 远控 + 游戏优先。

---

# 25. AI Agent 执行提示词包

## 25.1 通用任务模板

```text
任务：<里程碑/切片>
仓库：/workspace/nyandesk
必读：/workspace/NyanDesk-SPEC.md 的 §<相关章节>
目标：<一句话>
输入：<已有代码/接口/测试>
输出：
1. 实现计划（文件、接口、测试、风险）
2. 代码（只改必要文件）
3. 测试（单元 + 集成 + 负向）
4. 验证命令与结果
5. 变更说明（含假设/未决问题）
约束：
- 遵守 Spec 的硬性约束与许可证 allowlist
- 不引入新依赖，除非先给出许可证/替代方案
- 不生成内核驱动/专有 SDK/Win32 标题栏
- 不伪造测试结果；失败要如实报告
验收：<可执行断言>
```

## 25.2 M1 提示词

```text
实现 M1：WinUI 3 壳 + 服务骨架 + 设备码。

必须：
- 创建 monorepo 结构与解决方案/CMake。
- WinUI 3 主窗口：ExtendsContentIntoTitleBar + AppWindowTitleBar 自定义；Mica；NavigationView；首页/设备/设置。
- 托盘、单实例、`nyandesk://` / `xlrd://` 协议激活。
- Windows Service 骨架：LocalSystem、最小特权、安装/卸载脚本；命名管道 IPC（ACL）。
- 设备密钥：优先 TPM，否则 DPAPI；9 位设备码；二维码。
- 不实现采集/网络；用接口占位，但接口要有单元测试。
验收：
- 干净 Windows 11 可构建、安装、启动、卸载。
- 无可见 Win32 标题栏；Snap/双击/右键菜单正常。
- 设备码稳定；密钥不落盘明文。
- 服务不以管理员身份运行 UI。
```

## 25.3 M2 提示词

```text
实现 M2：采集 + 编码 + 本地预览。

必须：
- Capture 抽象：DXGI Desktop Duplication / WGC / GDI 兜底；多显示器；光标元数据。
- Media Foundation 硬件编码：AV1/VP9/H.264 能力探测；低延迟属性；软件回退。
- 本地预览：D3D11 SwapChainPanel；FPS/延迟/码率 HUD。
- 失败矩阵：ACCESS_LOST、UNSUPPORTED、热插拔、GPU 重置；不崩溃。
验收：
- 1080p60 预览 30 分钟稳定；1440p120（硬件允许）可运行。
- 100 次分辨率切换/热插拔无崩溃。
- 采集/编码统计可解释；无 CPU 回读（用 GPUView/ETW 证明）。
```

## 25.4 M3 提示词

```text
实现 M3：QUIC 传输 + 信令 + P2P/中继 + E2EE + 输入。

必须：
- msquic 传输封装；ALPN nyandesk/1；datagram + 流。
- 信令 API/WebSocket；候选交换；审批。
- ND-HS/2：X25519 + Ed25519 + HKDF-SHA256 + AES-256-GCM/ChaCha20-Poly1305；重放窗口；重密钥。
- 输入通道：键鼠/触控；本地光标预测；释放按键。
- 中继：只转发密文；令牌；配额。
验收：
- 两台机器跨 NAT 直连/中继；切换 ≤1.5s。
- 抓包无法解密；篡改/重放被拒绝。
- 输入 LAN 附加延迟 ≤8ms。
```

## 25.5 M4 提示词

```text
实现 M4：Android + Web 主控。

Android：
- .NET MAUI 共享 NyanDesk.Core；MediaCodec + SurfaceView；触控/虚拟鼠标/键盘；设备列表；统计。
- 不申请 MediaProjection/Accessibility；仅主控。
Web：
- React + TypeScript；WebCodecs；WebTransport；WebSocket 回退；键鼠/全屏/文件；CSP。
验收：
- Android 1080p60 稳定；触控可用；断线重连。
- Web Chrome/Edge 可用；Safari 26.4+ 基本可用。
- 两端都能连接 Windows 被控并操作。
```

## 25.6 M5 提示词

```text
实现 M5：UAC/安全桌面 + 文件 + 剪贴板 + 音频。

必须：
- Service 启动 SecureHelper（SYSTEM + uiAccess，Program Files，签名校验）。
- OpenInputDesktop/SetThreadDesktop(Winlogon)；BitBlt + 光标；SendInput；SendSAS。
- 关闭安全桌面控制时占位、不崩溃；DXGI 恢复 + IDR。
- 文件传输：分块/哈希/续传/路径沙箱；剪贴板文本/图片；WASAPI loopback + Opus。
- 审计哈希链。
验收：
- UAC 可见可控；管理员程序不卡死；100 次 UAC 无崩溃。
- 关闭开关时占位且会话不断。
- 文件/剪贴板/音频/审计通过安全测试。
```

## 25.7 M6 提示词

```text
实现 M6：游戏模式 + 画质。

必须：
- 游戏检测（全屏 D3D）；高刷；无 B 帧；队列深度 1；指针锁定；原始输入。
- 4:4:4/10-bit/HDR 色调映射；能力协商；回退。
- 虚拟摇杆/按钮 → 键鼠映射；HUD；自适应码率/帧率/分辨率。
验收：
- 1440p120 LAN p95 ≤25ms（硬件允许）。
- 全屏 DX11/DX12/Vulkan/OpenGL 可采集。
- 受保护内容黑屏可解释；无反作弊绕过。
- 4:4:4 不支持时正确回退并提示。
```

## 25.8 审查提示词

```text
审查本次变更是否违反 NyanDesk Spec：
1. 是否引入 GPL/AGPL/LGPL/SSPL/专有 SDK？
2. 是否引入内核驱动/虚拟显示/虚拟手柄？
3. 是否出现 Win32 标题栏或绕过 WinUI 3 自定义标题栏？
4. 是否自创密码学/使用弱算法/明文密钥/日志泄密？
5. 是否破坏 E2EE/零知识中转/重放防护？
6. 是否让 UI 提权/服务监听不必要端口/助手权限过大？
7. 是否有未处理的失败路径（ACCESS_LOST/UAC/断网/热插拔）？
8. 是否有测试？负向测试？性能回归？
9. 是否有未登记许可证/未锁定版本？
10. 是否违反“不做 Android 被控/不做隐藏远控/不绕过反作弊”？
输出：阻断项、建议项、已通过项；不要泛泛而谈，给出文件/行为证据。
```

## 25.9 依赖审查提示词

```text
评估依赖 <name> <version>：
- SPDX 许可证是否在 allowlist？
- 是否传递引入 copyleft？
- 是否有已知高危漏洞？
- 是否可被现有代码替代？
- 是否增加攻击面/二进制体积？
- 是否有维护/供应链风险？
结论：允许/拒绝/需替代；附证据链接。
```

## 25.10 UI 实现提示词（选定方案后）

```text
按选定的 Android UI 方案 <A/B/C/D> 实现 MAUI XAML：
- 保持 NyanDesk 设计 Token 与文案规范。
- 首页/设备/会话/设置/统计；触控/游戏 HUD。
- 无障碍/深色/浅色/横屏/平板。
- 不使用第三方图片/字体；图标用 Fluent/Material SVG。
- 不改变协议/安全边界。
验收：1080p 手机与平板截图对比设计稿；主要操作单手可达；无遮挡/溢出。
```

---

# 附录 A：许可证矩阵（运行时）

| 组件 | SPDX | 允许 | 备注 |
|---|---|---|---|
| .NET / ASP.NET Core | MIT | 是 | 平台 |
| Windows App SDK / WinUI 3 | Microsoft | 是（平台例外） | 非开源，但为平台 SDK |
| msquic | MIT | 是 | QUIC |
| ngtcp2 | MIT | 是 | QUIC 服务端 |
| nghttp3 | MIT | 是 | HTTP/3/WebTransport |
| OpenSSL | Apache-2.0 | 是 | TLS |
| BoringSSL | ISC | 是 | TLS 备选 |
| libsodium | ISC | 是 | 密码学 |
| OpenH264 | BSD-2-Clause | 是 | H.264 兼容；注意 Cisco 二进制条款 |
| SVT-AV1 | BSD-3-Clause | 是 | AV1 |
| libaom | BSD-2-Clause | 是 | AV1 |
| dav1d | BSD-2-Clause | 是 | AV1 解码 |
| libvpx | BSD-3-Clause | 是 | VP9 |
| Opus | BSD-3-Clause | 是 | 音频 |
| libyuv | BSD-3-Clause | 是 | 颜色转换 |
| Zstandard | BSD-3-Clause | 是 | 压缩 |
| LZ4 | BSD-2-Clause | 是 | 压缩 |
| BLAKE3 | CC0-1.0/Apache-2.0 | 是 | 哈希 |
| Argon2 | CC0-1.0/Apache-2.0 | 是 | 密码哈希 |
| PostgreSQL | PostgreSQL | 是 | 数据库 |
| Caddy | Apache-2.0 | 是 | 反代 |
| nginx | BSD-2-Clause | 是 | 反代 |
| coturn | BSD-3-Clause | 是 | STUN/TURN（可选） |
| OpenTelemetry | Apache-2.0 | 是 | 观测 |
| Prometheus | Apache-2.0 | 是 | 指标 |
| Fluent System Icons | MIT | 是 | 图标 |
| CommunityToolkit.Mvvm | MIT | 是 | MVVM |
| H.NotifyIcon | MIT | 是 | 托盘 |
| Playwright | Apache-2.0 | 是 | 测试 |
| xUnit | Apache-2.0 | 是 | 测试 |
| GoogleTest | BSD-3-Clause | 是 | 测试 |
| CMake | BSD-3-Clause | 是 | 构建 |
| vcpkg | MIT | 是 | 构建 |
| RustDesk | AGPL-3.0 | 否 | 禁止复制代码 |
| Sunshine/Moonlight | GPL-3.0 | 否 | 禁止复制代码 |
| TigerVNC | GPL-2.0 | 否 | 禁止 |
| noVNC | MPL-2.0 | 否 | 禁止进入默认包 |
| libdatachannel | MPL-2.0 | 否 | 禁止进入默认包 |
| Redis | RSALv2/SSPL | 否 | 禁止默认依赖 |
| MinIO | AGPL-3.0 | 否 | 禁止默认依赖 |
| Grafana | AGPL-3.0 | 否 | 禁止打包 |
| NVFBC / NVIDIA Capture SDK | 专有 | 否 | 禁止 |
| ViGEmBus | BSD-3-Clause | 否（内核驱动） | 零内核驱动 |
| IddCx 示例驱动 | MS-PL | 否（内核驱动） | 零内核驱动 |

# 附录 B：参考源

> 以下仅作为功能、协议、平台文档参考；代码实现必须 clean-room，且遵守 §3 的许可证规则。

## B.1 商业产品功能参考

- 贝锐向日葵功能页：https://sunlogin.oray.com/product/feat
- 向日葵个人产品页：https://sunlogin.oray.com/product/personal-products
- ToDesk 功能特性：https://www.todesk.com/mobile/#/special
- ToDesk 性能页：https://www.todesk.com/mobile/#/special/special_superperformance
- 网易 UU 远程：https://uuyc.163.com/
- Parsec 功能矩阵：https://support.parsec.app/hc/en-us/articles/32381463419924-Feature-Matrix
- Parsec 定价/功能：https://parsec.app/pricing
- RustDesk 官网：https://rustdesk.com/
- RustDesk 自托管文档：https://rustdesk.com/docs/en/self-host/

## B.2 安全桌面 / UAC

- Capturing the Windows Secure Desktop and UAC Prompts with a Signed Helper and a SYSTEM Process：https://etducky.com/blog/windows-uac-secure-desktop-capture
- Microsoft UAC 工作原理：https://learn.microsoft.com/zh-cn/windows/security/application-security/application-control/user-account-control/how-it-works
- Microsoft UAC 设置与配置：https://learn.microsoft.com/zh-cn/windows/security/application-security/application-control/user-account-control/settings-and-configuration
- Windows Desktops（WinSta0/Winlogon）：https://learn.microsoft.com/zh-tw/windows/win32/winstation/desktops
- Why Most Remote Desktop Apps Break on Windows Lock Screen & UAC：https://dev.to/ayon_jodder_17efb1181fb16/why-most-remote-desktop-apps-break-on-windows-lock-screen-uac-and-how-localsystem-fixes-it-54on

## B.3 WinUI 3 / Windows App SDK

- Title bar customization：https://learn.microsoft.com/en-us/windows/apps/develop/title-bar
- Windows App SDK 2.0 release notes：https://learn.microsoft.com/en-gb/windows/apps/windows-app-sdk/release-notes/windows-app-sdk-2-0
- Structure a modern WinUI 3 desktop app：https://learn.microsoft.com/en-us/windows/apps/develop/ui/windows-app-sdk-app-structure
- Windows App SDK GitHub：https://github.com/microsoft/WindowsAppSDK

## B.4 采集 / 编码

- Desktop Duplication API（Win32）：https://learn.microsoft.com/en-us/windows/win32/direct3ddxgi/desktop-dup-api
- Desktop Duplication（驱动文档）：https://learn.microsoft.com/en-us/windows-hardware/drivers/display/desktop-duplication-api
- Windows Graphics Capture（WinRT）：https://learn.microsoft.com/en-us/uwp/api/windows.graphics.capture
- Media Foundation：https://learn.microsoft.com/en-us/windows/win32/medfound/microsoft-media-foundation-sdk
- NVIDIA Capture SDK（仅许可证参考，禁止使用）：https://developer.nvidia.com/capture-sdk
- NVIDIA Capture SDK License：https://developer.nvidia.com/capture-sdk-software-license-agreement
- AMD AMF（MIT）：https://gpuopen.com/learn/building_better_applications_together_open_source_amd_advanced_interactive_streaming
- Intel oneVPL：https://www.intel.com/content/www/us/en/developer/tools/oneapi/onevpl.html
- OpenH264 License：https://www.openh264.org/BINARY_LICENSE.txt
- Opus License：https://opus-codec.org/license/
- SVT-AV1：https://github.com/AOMediaCodec/SVT-AV1
- libvpx：https://github.com/webmproject/libvpx
- dav1d：https://github.com/videolan/dav1d

## B.5 网络 / 协议

- QUIC RFC 9000：https://www.rfc-editor.org/rfc/rfc9000.html
- QUIC Datagrams RFC 9221：https://www.rfc-editor.org/rfc/rfc9221.html
- HTTP/3 RFC 9114：https://www.rfc-editor.org/rfc/rfc9114.html
- HTTP Datagrams RFC 9297：https://datatracker.ietf.org/doc/rfc9297/
- WebTransport over HTTP/3（I-D，2026-11）：https://datatracker.ietf.org/doc/html/draft-ietf-webtrans-http3/
- MDN WebTransport：https://developer.mozilla.org/en-US/docs/Web/API/WebTransport
- WebCodecs / WebTransport 2026 现状：https://www.digitalsamba.com/blog/webcodecs-api-explained
- msquic（MIT）：https://github.com/microsoft/msquic
- ngtcp2：https://github.com/ngtcp2/ngtcp2
- nghttp3：https://github.com/ngtcp2/nghttp3
- STUN RFC 8489：https://www.rfc-editor.org/rfc/rfc8489.html
- TURN RFC 8656：https://www.rfc-editor.org/rfc/rfc8656.html
- ICE RFC 8445：https://www.rfc-editor.org/rfc/rfc8445.html

## B.6 密码学

- TLS 1.3 RFC 8446：https://www.rfc-editor.org/rfc/rfc8446.html
- X25519 RFC 7748：https://www.rfc-editor.org/rfc/rfc7748.html
- Ed25519 RFC 8032：https://www.rfc-editor.org/rfc/rfc8032.html
- HKDF RFC 5869：https://www.rfc-editor.org/rfc/rfc5869.html
- ChaCha20-Poly1305 RFC 8439：https://www.rfc-editor.org/rfc/rfc8439.html
- OPAQUE RFC 9807：https://datatracker.ietf.org/doc/rfc9807/
- Argon2 RFC 9106：https://www.rfc-editor.org/rfc/rfc9106.html
- TOTP RFC 6238：https://www.rfc-editor.org/rfc/rfc6238.html
- ML-KEM FIPS 203：https://csrc.nist.gov/pubs/fips/203/final
- ML-DSA FIPS 204：https://csrc.nist.gov/pubs/fips/204/final
- libsodium：https://github.com/jedisct1/libsodium

## B.7 Android

- Android 14 行为变更（MediaProjection 每次授权）：https://developer.android.google.cn/about/versions/14/behavior-changes-14
- MediaCodec：https://developer.android.com/reference/android/media/MediaCodec
- MediaProjection（本产品不使用）：https://developer.android.com/media/grow/media-projection
- .NET MAUI：https://learn.microsoft.com/en-us/dotnet/maui/

## B.8 内核驱动（仅说明“为什么不做”）

- Indirect Display Driver Model：https://learn.microsoft.com/en-us/windows-hardware/drivers/display/indirect-display-driver-model-overview
- Windows Driver Samples（IddCx 示例）：https://github.com/microsoft/Windows-driver-samples
- ViGEmBus（BSD-3，但内核驱动）：https://github.com/nefarius/ViGEmBus

## B.9 许可证/合规

- SPDX License List：https://spdx.org/licenses/
- Apache-2.0：https://www.apache.org/licenses/LICENSE-2.0
- PostgreSQL License：https://www.postgresql.org/about/licence/
- coturn：https://github.com/coturn/coturn
- Caddy：https://caddyserver.com/
- OpenTelemetry：https://opentelemetry.io/
- Prometheus：https://prometheus.io/

# 附录 C：术语表

| 术语 | 解释 |
|---|---|
| QUIC | 基于 UDP 的加密传输协议（RFC 9000），支持多路复用、连接迁移、datagram |
| WebTransport | 浏览器侧的 QUIC/HTTP3 双向传输 API；2026 已跨浏览器 Baseline |
| WebCodecs | 浏览器底层音视频编解码 API，可绕过 MSE 的低延迟路径 |
| AEAD | 带关联数据的认证加密；本产品用 AES-256-GCM / ChaCha20-Poly1305 |
| KEM | 密钥封装机制；本产品控制面用 X25519 + ML-KEM-768 |
| PAKE | 口令认证密钥交换；本产品用 OPAQUE 保护登录口令 |
| SAS | 短认证字符串；首次配对时人工比对，防 MITM |
| TOFU | 首次使用即信任；后续公钥变化告警 |
| DXGI DD | DXGI Desktop Duplication，GPU 桌面复制 |
| WGC | Windows Graphics Capture，系统窗口/显示器采集 |
| GDI BitBlt | 传统 GDI 屏幕拷贝；用于安全桌面/兜底 |
| UAC | 用户账户控制；提权提示通常显示在安全桌面 |
| Secure Desktop | Winlogon/安全桌面；普通进程不可读写 |
| uiAccess | manifest 标志；允许签名进程绕过 UIPI 向高完整性窗口注入输入 |
| UIPI | 用户界面特权隔离；阻止低完整性进程向高完整性窗口发送输入 |
| MFT | Media Foundation Transform；硬件/软件编解码器 |
| WASAPI | Windows 音频会话 API；loopback 可采集系统声音 |
| IddCx | 间接显示驱动框架；本产品不使用 |
| ViGEmBus | 虚拟手柄内核驱动；本产品不使用 |
| AV1 | AOMedia 免版税视频编码 |
| VP9 | Google 免版税视频编码 |
| Opus | 免版税低延迟音频编码 |
| 4:4:4 | 色度不抽样；文字/游戏画质更好，带宽更高 |
| HDR | 高动态范围；PQ/HLG；本产品默认色调映射到 SDR |
| P2P | 点对点直连；本产品用 UDP 打洞 + QUIC |
| Relay | 中继；只转发 E2EE 密文 |
| STUN/TURN | NAT 探测/TURN 中继标准 |
| SLO | 服务等级目标；本产品的延迟/稳定性预算 |
| SBOM | 软件物料清单；供应链透明度 |
| SLSA | 供应链完整性框架；目标 Build L3 |

# 附录 D：端口、快捷键、错误码速查

## D.1 端口

| 端口 | 协议 | 用途 |
|---|---|---|
| 443 | TCP | HTTPS/WSS/Web |
| 443 | UDP | QUIC/WebTransport/Relay |
| 3478 | UDP | STUN/TURN |
| 80 | TCP | ACME 跳转（可选） |

## D.2 默认快捷键（Windows 主控）

| 快捷键 | 功能 |
|---|---|
| Ctrl+Alt+Shift+N | 显示/隐藏 NyanDesk |
| Ctrl+Alt+Shift+D | 断开当前会话 |
| Ctrl+Alt+Shift+F | 全屏切换 |
| Ctrl+Alt+Shift+S | 统计 HUD |
| Ctrl+Alt+Shift+L | 锁定远端输入（仅查看） |
| Ctrl+Alt+Del | 发送 SAS（需权限） |
| Esc | 退出指针锁定/全屏（可配置） |

## D.3 错误码

见 §17.14。所有错误必须带：码、人类可读消息、诊断 ID、可复制详情。

# 附录 E：P0 验收清单（可打印）

- [ ] 干净 Windows 11 安装/卸载/升级
- [ ] 无 Win32 标题栏；Mica；Snap；多 DPI
- [ ] 9 位设备码；临时/固定验证码；审批
- [ ] DXGI/WGC/GDI 采集；多屏；热插拔
- [ ] UAC/锁屏可选控制；不崩溃
- [ ] 键鼠/触控/游戏模式/指针锁定
- [ ] AV1/VP9/H.264 协商；4:4:4/HDR 回退
- [ ] 文件/剪贴板/音频
- [ ] P2P/中继/1.5s 切换
- [ ] E2EE/零知识/重放防护
- [ ] Android/Web 主控
- [ ] 审计/日志脱敏
- [ ] 许可证/SBOM/签名
- [ ] 性能 SLO
- [ ] 无内核驱动/无专有 SDK/无 copyleft
- [ ] 安全评审/渗透测试/模糊测试
- [ ] 文档/隐私政策/安全白皮书

---

# 26. 安全加固与旧需求补充（Normative Addendum）

> 本附录自 Spec v1.1 起生效。它补充正文，不推翻已冻结的架构；与正文同主题冲突时，以本附录 §27 的“冲突决议”为准。未决议项仍保持当前提案（严格宽松、零内核驱动、Android 仅主控）。

## 26.1 安全标准与目标

| 标准/来源 | 用途 | 本项目目标 |
|---|---|---|
| OWASP ASVS 5.0.0（2025-05） | Web/API/服务端安全验证 | 全项目 Level 2；认证、管理台、中继 Level 3 |
| OWASP Top 10:2025 | 风险分类 | 逐项映射到 §26.3 |
| OWASP API Security Top 10:2023 | API 专项 | 所有暴露 API 逐项覆盖 |
| OWASP WebSocket Security Cheat Sheet | WebSocket/WebTransport 鉴权 | Origin allowlist + 每消息授权 |
| NIST SP 800-63B | 认证/口令/限流 | 口令≥16 字符；Argon2id/OPAQUE；限流/锁定 |
| RFC 9000 §21 | QUIC 安全考虑 | 抗放大、握手 DoS、请求伪造防护 |
| Android Network Security Config | 证书固定/明文禁用 | 原生 App 固定 CA/叶子证书 |
| CIS Benchmark（Linux/PostgreSQL） | 主机/数据库基线 | Level 1 作为最低基线 |

**总原则：** 默认拒绝、失败关闭、最小暴露面、每消息授权、密钥不共享、日志不含机密、所有外部输入都不可信。

## 26.2 公开漏洞案例与强制教训

> 以下均为历史公开漏洞/缺陷，不代表相关产品当前版本仍存在；仅作为设计反例。

| 案例 | 编号 | 公开问题 | 本项目必须做的控制 |
|---|---|---|---|
| 向日葵 RCE | CNVD-2022-10270 / CNVD-2022-03672 | 远程控制软件被披露远程代码执行漏洞，公开报道曾被用于投放 PlugX 等恶意软件 | 禁止未认证的命令执行面；自定义协议不得直接映射到系统命令；所有输入长度/类型/边界校验；最小权限；WAF/限流；异常不泄露堆栈 |
| TeamViewer 共享密钥 | CVE-2019-18988 | 旧版 Desktop 使用跨客户共享 AES 密钥，泄露后可解密配置/无人值守密码 | 禁止全局共享密钥；每设备/每安装独立密钥；密码不可逆存储；DPAPI/TPM；轮换；密钥不写日志 |
| RustDesk 测试证书 | CVE-2024-25140 | 默认安装把 WDKTestCert 放入 Trusted Root（代码签名 EKU） | 生产安装包绝不安装测试证书；构建/发布分离；安装后校验信任库；签名链审计 |
| RustDesk 弱认证证明 | CVE-2026-30789 | 认证证明计算成本不足、缺少足够尝试限制，可被暴力破解 | 登录/验证码使用 Argon2id/OPAQUE；每 IP/设备限流与锁定；服务端计算成本；常数时间比较 |
| RustDesk 会话越权 | CVE-2026-57850 | 服务端未强制会话授权范围，受限会话可发送越界控制消息 | 每消息服务端授权；能力令牌；会话类型白名单；默认拒绝；越权即断开并审计 |
| AnyDesk 远程 DoS | CVE-2025-27917 / 27918 | 反序列化/内存分配失败导致 NULL 解引用或崩溃 | 有界反序列化；长度/数量上限；超时；模糊测试；崩溃隔离；不因单连接崩溃 |
| AnyDesk IP 泄露 | CVE-2024-52940 | 直连模式在流量中暴露公网 IP | P2P 仅在用户知情下启用；不在日志/UI 公开对端 IP；中继模式隐藏 IP；隐私开关 |
| ToDesk SQL 注入 | CVE-2024-44542 | 报道指向 todesk v1.1 的 `/todesk.com/news.html` 参数 SQL 注入；组件范围需注意，不等同于当前客户端 | 全部 SQL 参数化；ORM 禁止字符串拼接；WAF；输入校验；最小数据库权限 |
| WebTransport 自签名证书 | Firefox Bug 1955877 | WebTransport 拒绝自签名证书 | 浏览器必须信任本地 CA 或使用真证书；不得依赖“点击继续”；自签叶子证书不作为 WebTransport 方案 |
| 供应链攻击 | CVE-2021-44228（Log4Shell，示例） | 依赖漏洞可导致远程代码执行 | 锁定依赖；SBOM；漏洞扫描；无 postinstall；签名发布；可复现构建 |

## 26.3 OWASP Top 10:2025 映射

| 类别 | 本项目控制 |
|---|---|
| A01 Broken Access Control | 每个 API/WS/WebTransport 消息检查会话、设备、权限、资源归属；禁止 IDOR；CSRF/Origin/SSRF/路径穿越防护；服务端授权，绝不信任客户端 |
| A02 Security Misconfiguration | 无默认口令；管理台仅 localhost/VPN/IP allowlist；CORS/CSP/HSTS；关闭调试与目录列表；TLS 1.3 only；删除示例应用 |
| A03 Software Supply Chain Failures | 锁文件、哈希、SBOM、provenance、签名发布；禁止 postinstall；依赖 allowlist；漏洞扫描 |
| A04 Cryptographic Failures | TLS 1.3；AEAD；Argon2id/OPAQUE；无共享密钥；证书固定；密钥轮换；CSPRNG；日志脱敏 |
| A05 Injection | 参数化 SQL；JSON Schema；输出编码；禁止 shell 拼接；路径规范化；SSRF allowlist；Header 注入防护 |
| A06 Insecure Design | 威胁建模；滥用场景；限流/配额；安全默认；会话范围；一次性链接 |
| A07 Authentication Failures | 强口令哈希；MFA/TOTP；限流/锁定；4 小时绝对会话；一次性链接；用户枚举防护；安全重置 |
| A08 Software or Data Integrity Failures | 更新签名；SRI/CSP；禁止未签名插件；构建 provenance；发布校验和 |
| A09 Security Logging and Alerting Failures | 安全事件、IP 风控榜、阈值告警、哈希链、日志脱敏；保留/删除策略 |
| A10 Mishandling of Exceptional Conditions | 失败关闭；有界分配；超时；通用错误页；熔断；模糊测试；崩溃隔离 |

## 26.4 API / 接口安全矩阵

| 接口/面 | 认证 | 限流 | 请求体上限 | 校验 | 审计 |
|---|---|---|---|---|---|
| `GET /health` | 无（可选 IP allowlist） | 60/min/IP | 1 KB | 固定响应 | 否 |
| `POST /api/v1/devices/register` | 设备签名 + 邀请/开关 | 5/min/IP | 16 KB | Schema + 公钥格式 | 是 |
| `POST /api/v1/auth/web-login` | 设备名 + 114 位服务器密码（+TOTP 可选） | 5/min/IP + 锁定 | 8 KB | Schema + 常数时间 | 是 |
| `POST /api/v1/one-time/exchange` | 一次性 token | 10/min/IP | 4 KB | token 哈希/过期/单次 | 是 |
| `POST /api/v1/sessions` | 设备签名 + 验证码 | 10/min/IP | 16 KB | Schema + 权限 | 是 |
| `GET /api/v1/sessions/{id}/ice` | 会话令牌 | 60/min | 8 KB | 会话归属 | 是 |
| `POST /api/v1/relay/token` | 会话令牌 | 30/min | 8 KB | 会话/配额 | 是 |
| `WS/WT /signal` | 首消息令牌 | 10 连接/min/IP | 控制帧 1 MB | Origin allowlist + 每消息授权 | 是 |
| `ADMIN /admin/*` | WebAuthn/TOTP + IP allowlist | 30/min | 64 KB | Schema + CSRF | 是 |
| 文件传输 | 会话 + 文件权限 | 配额 | 1 MB/块 | 路径沙箱/哈希/MIME | 是 |
| 剪贴板 | 会话 + 剪贴板权限 | 配额 | 1 MB | 类型 allowlist | 是 |
| 中继 | 短期令牌 | 每会话配额 | 帧上限 | 只转发密文；不解析内层 | 是 |

**所有接口共同要求：**

- 仅 TLS 1.3；HSTS；CORS/Origin 显式 allowlist。
- Content-Type 校验；JSON Schema/二进制长度校验；未知字段拒绝或忽略策略明确。
- 请求超时、最大并发、最大连接数；慢速攻击防护。
- 错误统一码；不返回堆栈、SQL、路径、内部 IP。
- 审计关联 ID；敏感字段脱敏。

## 26.5 服务器主机加固

- 只暴露 443/TCP、443/UDP、3478/UDP；管理台绑定 `127.0.0.1` 或 VPN/独立端口 + IP allowlist。
- 不以 root 运行；只读根文件系统；drop capabilities；seccomp/AppArmor；最小镜像。
- 禁止在服务端执行 shell；禁止把用户输入传给 `system()`/`popen()`。
- PostgreSQL：独立低权限账号；参数化查询；行级安全；不公开 5432；备份加密；恢复演练。
- 反向代理：Caddy/nginx；TLS 1.3；请求体/头/连接数限制；可选 ModSecurity + OWASP CRS（Apache-2.0，外部组件）。
- 密钥：TLS 私钥 0600/密钥管理；114 位安装密钥 Argon2id；JWT 签名密钥轮换；不写日志。
- 日志：结构化；不记录画面/输入/文件/验证码/密钥；IP 脱敏/访问控制；日志注入防护。
- 监控：认证失败、限流、WAF、TLS 失败、异常增长告警；不采集内容。
- 异常：失败关闭；无堆栈泄露；单连接异常不影响全局；熔断与恢复。

## 26.6 IP 风控、排行榜与保留策略

### 事件模型

| 字段 | 说明 |
|---|---|
| `event_type` | `auth_fail`、`invalid_token`、`csrf_fail`、`origin_fail`、`rate_limit`、`waf_block`、`tls_fail`、`replay`、`malformed`、`forbidden`、`login_success` |
| `ip` | 原始 IP（加密/访问受限）；用于防火墙拉黑 |
| `ip_hash` | SHA-256（带服务器 pepper），用于统计/去重 |
| `asn/country` | 可选，用于识别云厂商/代理 |
| `path/method` | 请求路径/方法（脱敏） |
| `device_id/session_id` | 可选关联 |
| `reason` | 具体原因码 |
| `first_seen/last_seen/count` | 聚合 |
| `user_agent` | 截断/转义，防日志注入 |

### 保留

- **失败/未通过安全校验的 IP：永久保留**（按用户要求）；支持手动归档/删除；按 `ip_hash` 聚合，原始 IP 加密存储。
- **登录成功 IP：保留 180 天**；到期聚合为匿名统计或删除。
- 隐私：IP 属于个人信息；仅管理员可见原始 IP；非管理员只看脱敏；提供隐私政策与保留说明；遵守 GDPR/PIPL；支持导出/删除请求。
- 防误封：NAT/CGNAT 共享 IP 不自动永久封禁；自动封禁仅短时（如 15 分钟），永久拉黑需管理员确认。

### 管理台“IP 风控榜”

- 维度：24h / 7d / 30d / 全部；按失败次数排序；显示原因分布、最后时间、ASN/国家、关联设备。
- 操作：复制 IP、导出 CSV（供服务商防火墙）、加入 allowlist/denylist、查看事件详情。
- 告警：同一 IP 1 分钟 >20 次失败或 1 小时 >100 次；管理台/邮件/Webhook（可选）。
- 登录成功 IP 列表：180 天，支持按设备/账号/时间查询；仅管理员。

## 26.7 Web 远程登录、一次性链接与管理后台

### Web 登录模式（选项 1 + 2，明确不做“仅密码”）

- Web 入口先输入：**当前已登录服务器的任意一个设备的设备名** + **中转服务器登录密码**（首次启动生成的 114 字符密码，或管理员重置后的新密码）。
- 若服务器**从未有任何设备注册/登录**，设备名字段接受硬编码兜底 **`xiaoluo114514QAQ`**（作者游戏名）；第一台设备注册后兜底失效；详见 §28.3。
- 设备名不是秘密，只作为“服务器身份/设备选择”校验；真正的秘密是服务器登录密码。禁止只凭设备名进入。
- 登录成功后进入 Web 主界面，可：
  - 输入 9 位设备码 + 临时/固定验证码连接远端设备；
  - 直接连接已登录该服务器的在线设备（仍需设备侧权限/审批）。
- 存储：服务器密码 Argon2id + 独立 salt；不可逆；不写日志；前端不硬编码。
- 登录：5 次/分钟/IP + 指数退避 + 锁定；常数时间比较；失败不区分“设备名不存在/密码错误”。
- 建议开启 TOTP；管理台/IP allowlist；公网暴露时强制 TOTP。
- 会话：`Secure; HttpOnly; SameSite=Strict` Cookie；**4 小时绝对过期，不滑动续期**；服务端会话表；到期强制踢下线；支持管理员撤销。
- 明确拒绝：仅设备名+密码、无 TOTP/无限流的“仅密码”模式不作为可用配置。

### 服务器密码 `.xlkey` 文件与 shell 重置

- 首次启动生成 114 位密码后：
  - 仅在首次日志/控制台打印一次；
  - 同时用强加密写入 **`/var/lib/nyandesk/secrets/relay.xlkey`**（Linux；目录 0700、文件 0600、root only）；
  - 数据库只存 Argon2id 哈希；`.xlkey` 内是密文，不是明文。
- `.xlkey` 格式：版本、KDF salt、XChaCha20-Poly1305 nonce、密文、MAC、创建时间、密钥指纹。
- 加密密钥：自动检测 TPM 2.0；可用则用 TPM seal；不可用/未启用时使用 `/etc/nyandesk/master.key`（0600，root only）+ machine-id + Argon2id 派生。阿里云 ECS 部分实例支持 vTPM（需在控制台启用/确认），但**不依赖 TPM**；master key 不与 `.xlkey` 放在同一目录。
- 日志/文件日志：只显示前 4 位 + 后 4 位，中间 `*`；**生成后不可再通过 API/日志获取明文**。
- 忘记密码时，在服务器 shell 执行：
  - `sudo nyandesk-server secret reset`（推荐；自动作废旧哈希、生成新密码、重建 `.xlkey`、踢掉所有 Web 会话）；或
  - 停止服务，删除 `/var/lib/nyandesk/secrets/relay.xlkey` 与数据库中的密码哈希记录，启动服务重新生成。
  - 重置后旧密码立即失效；新密码只显示一次；需重新登录所有 Web 会话。
- `.xlkey` 丢失但 master key 仍在：可重置；master key 也丢失：必须重置并重新初始化服务器身份。
- 备份：`.xlkey` 与 master key 分开备份；不得提交到 Git；不得发到聊天/截图。

### 一次性免验证链接

- 管理员在后台生成：`/grant#<token>`（token 放在 URL fragment，避免 Referer 泄露）。
- token：256-bit CSPRNG；服务端只存 SHA-256；TTL 5–60 分钟；**一次性使用**；可绑定 IP/设备/权限模板。
- 浏览器 JS 读取 fragment，POST 到交换端点；成功后设置 HttpOnly Cookie；token 立即作废。
- 会话 4 小时绝对有效；到期/撤销/踢下线；所有操作审计。
- 禁止把 token 写入访问日志、Referer、截图、聊天记录；管理台仅显示一次。

### 管理后台（`/admin`）

- 独立认证：设备名 + 服务器登录密码 + TOTP/WebAuthn；IP allowlist/VPN；CSRF。
- 功能：生成/撤销一次性链接；查看在线会话并踢下线；IP 风控榜；登录成功 IP；审计查询；封禁/允许列表；系统状态。
- 审计：管理员操作全部记录；不记录密码/token 明文。

## 26.8 自签名 CA 与证书安装

- 采用**自签名本地 CA**：CA 私钥离线/受保护；服务器叶子证书由 CA 签发；SAN 包含访问用的 DNS/IP；叶子有效期 90 天；CA 10 年；支持轮换与 CRL。
- 原生客户端（Windows/Android）：固定 CA 或叶子 SPKI；不依赖系统全局信任；Android 用 Network Security Config 只信任内置 CA。
- Windows 浏览器/WebTransport：需要把 CA 安装到系统信任库；提供“一键安装助手”：
  - 明确展示 SHA-256 指纹与用途；
  - 需要管理员/UAC；
  - 必须用户显式确认，**禁止静默安装**；
  - 提供卸载；
  - 安装/卸载写审计。
- Android 浏览器：无法由 App 静默安装系统 CA；提供下载与设置向导；或使用原生 App（App 内固定证书，不需要系统 CA）。
- WebTransport 必须使用浏览器信任的证书；自签名叶子证书会被拒绝。若 CA 未安装，Web 端应显示明确错误与安装指引，不得建议用户忽略证书警告；可降级 WebSocket，但仍需可信 TLS。
- 关于页显示：证书主题、签发者、NotBefore/NotAfter、SHA-256 指纹、序列号。

## 26.9 安全验收测试

- 按 OWASP ASVS 5.0 Level 2/3 逐项自测；管理台/中继按 Level 3。
- 认证：暴力破解、用户枚举、锁定绕过、时序、验证码重放、TOTP 重放、会话固定。
- 授权：IDOR、越权消息、会话范围、跨设备、跨租户、管理台越权。
- Web：XSS、CSRF、CSP 绕过、Origin 校验、WebSocket/WebTransport 握手、点击劫持、开放重定向。
- API：SQLi、NoSQLi、命令注入、路径穿越、SSRF、反序列化、超大/超长/畸形 JSON、慢速攻击。
- 传输：TLS 降级、证书固定、QUIC 放大、握手 DoS、重放、连接迁移滥用。
- 文件/剪贴板：路径逃逸、符号链接、压缩炸弹、恶意 MIME、大小限制。
- 证书：CA 安装/卸载、指纹校验、叶子轮换、过期、错误 SAN。
- Web 登录/一次性链接：token 重放、过期、IP 绑定、4 小时强制下线、撤销、日志泄露。
- IP 风控：伪造 X-Forwarded-For、日志注入、排行榜准确性、保留/删除。
- 供应链：依赖漏洞、SBOM、签名、构建 provenance、测试证书残留。

## 26.10 安全参考源

- OWASP ASVS 5.0：https://asvs.owasp.org/
- OWASP Top 10:2025：https://owasp.org/Top10/2025/
- OWASP API Security Top 10:2023：https://owasp.org/API-Security/editions/2023/en/0x00-header/
- OWASP WebSocket Security Cheat Sheet：https://cheatsheetseries.owasp.org/cheatsheets/WebSocket_Security_Cheat_Sheet.html
- NIST SP 800-63B：https://pages.nist.gov/800-63-4/sp800-63b.html
- RFC 9000 §21：https://www.rfc-editor.org/rfc/rfc9000#section-21
- Android Network Security Config：https://developer.android.com/privacy-and-security/security-config
- 阿里云 ECS 可信计算/vTPM：https://help.aliyun.com/zh/ecs/user-guide/overview-of-trusted-computing-capabilities
- Firefox WebTransport 自签名证书 Bug：https://bugzilla.mozilla.org/show_bug.cgi?id=1955877
- 向日葵漏洞通告：https://cloud.tencent.com/announce/detail/1789
- TeamViewer CVE-2019-18988：https://nvd.nist.gov/vuln/detail/CVE-2019-18988
- RustDesk CVE-2024-25140：https://nvd.nist.gov/vuln/detail/CVE-2024-25140
- RustDesk CVE-2026-30789：https://nvd.nist.gov/vuln/detail/CVE-2026-30789
- RustDesk CVE-2026-57850：https://www.cve.org/CVERecord?id=CVE-2026-57850
- AnyDesk CVE-2025-27917：https://nvd.nist.gov/vuln/detail/CVE-2025-27917
- AnyDesk CVE-2024-52940：https://nvd.nist.gov/vuln/detail/CVE-2024-52940
- ToDesk CVE-2024-44542：https://nvd.nist.gov/vuln/detail/CVE-2024-44542

---

# 27. 旧需求对照、构建流与构建溯源

## 27.1 冲突决议表

| 旧需求 | 当前决议 | 状态 |
|---|---|---|
| 复用 Sunshine | 严格宽松 clean-room，不复用 GPL 代码 | 已确认 |
| 厂商驱动采集（NVFBC 等） | 保持 DXGI/WGC/GDI；不接 NVFBC；全宽松 | 已确认 |
| 自签名证书 | 自签名本地 CA；软件一键安装助手 + 显式同意；原生 App 固定证书 | 已确认 |
| 协议前缀 `xiaoluord://` | 注册 `nyandesk://` + `xlrd://`（作者标记）两个 Scheme | 已确认 |
| IPv6 优先直连/打洞 | 合并进 §12.5 | 已接受 |
| 权限开关（外设/屏幕/软件设置锁/系统控制） | 合并进 §13.5 | 已接受 |
| 多组临时验证码 + 过期 | 合并进 F-002/F-003 | 已接受 |
| 中转 IP 设置 + 114 位密钥 + 日志星号 | 合并进 §14.3/§18.3 | 已接受 |
| 关于页版本/构建时间/证书时间/加密方式/6 位 commit | 合并进 §7.3/§27.4 | 已接受 |
| Android 最低 12 | minSdk 31；构建/验证在 Android 16，不需要 Android 12 真机 | 已接受 |
| 三构建流（win/wsl/adb） | `win_build.ps1` + `wsl_auto_sh.ps1` + `linux_build.sh` + `adb_build.ps1`；WSL 用 .NET+GCC/Clang | 已确认 |
| Web 设备名+服务器密码登录 | 选项 1+2：默认设备密钥/WebAuthn，Web 用“已登录设备名+114 位服务器密码+TOTP”；明确不做仅密码 | 已确认 |
| 一次性免验证链接 4 小时 | 合并进 §26.7 | 已接受 |
| 失败 IP 永久榜 + 成功 IP 180 天 | 合并进 §26.6 | 已接受 |
| 安全策略/公开漏洞写入文档 | §26.2–26.9 | 已完成 |
| Linux 打包产物 | 单文件自解压安装器；安装依赖后删除自身；彩色成功提示 + `-h/--help` 示例 | 已确认 |

## 27.2 构建流文件

| 文件 | 运行环境 | 职责 |
|---|---|---|
| `win_build.ps1` | Windows PowerShell 7+ | 管理员按需提权；校验 git；生成构建号/provenance；构建 Windows 客户端；签名；调用 WSL |
| `wsl_auto_sh.ps1` | Windows → WSL | 检查/安装 WSL 工具链（.NET 10 + GCC/Clang + CMake + zstd）；把 provenance JSON 传入；调用 `linux_build.sh`；**不复验 git** |
| `linux_build.sh` | WSL/Linux | 读取 Windows 生成的 JSON；构建 ASP.NET Core 服务端 + C++ Edge；打包为**单文件自解压二进制**；校验和 |
| `adb_build.ps1` | Windows | 网络 ADB 配对/连接 Android 16；构建 arm64 APK；可选安装；断开 |

### Windows 构建（`win_build.ps1`）

1. 检查是否管理员；只在需要签名/安装依赖时请求提权。
2. `git status --porcelain`：忽略 `logs/`、`*.log`、`build/`、`bin/`、`obj/`、`.vs/`、`node_modules/` 等；有任何未提交源码变更则**拒绝构建**。
3. 取 6 位 commit：`git rev-parse --short=6 HEAD`；取构建号（时间戳 + commit 或仓库计数）。
4. 生成 `build/provenance.json`：版本、构建号、commit、分支、dirty=false、构建时间、工具链版本、证书信息、artifact 哈希。
5. 构建 Windows 客户端（MSVC + .NET 10 + Windows App SDK 2.x）；用私有 CA 的代码签名叶子证书签名；把根证书/指纹/Ed25519 更新公钥嵌入安装器与更新器；生成安装包。
6. 调用 `wsl_auto_sh.ps1`，传入 provenance JSON；失败则整体失败。

### Linux 构建（`wsl_auto_sh.ps1` + `linux_build.sh`）

- 检查 WSL 发行版；缺 .NET 10 SDK、CMake、GCC/Clang、zstd 则自动安装（**不安装 MSVC**；MSVC 是 Windows 工具链，不能在 WSL 原生运行）。
- 读取 Windows 已校验的 `provenance.json`；**不复验 git**；若 JSON 缺失/commit 不匹配/标记 dirty，则拒绝。
- 构建 ASP.NET Core 服务端（self-contained）+ C++20 Edge（静态链接）；产出**单文件自解压安装器** `nyandesk-server-linux-<arch>`；生成 SHA-256；写入 provenance。
- 单文件安装器要求：
  - C++ 启动 stub + zstd 压缩 payload（服务端、Edge、配置模板、systemd unit、CA 脚本、卸载脚本）。
  - 以 root 运行；先校验内嵌签名/哈希；再检测包管理器（apt/dnf/yum/zypper/pacman/apk），只安装缺失的 `ca-certificates`、`tzdata`、`libssl`/`openssl`、`libicu` 等运行依赖；优先 self-contained/静态链接以减少依赖。
  - 包管理器没有的依赖：安装包内自带对应共享库/离线包，解压到 `/opt/nyandesk/lib` 并设置 rpath/`LD_LIBRARY_PATH`；支持 `--offline` 完全离线安装。
  - `--docker` 模式：解压 §28.1 的 Docker 模板与镜像 tar，不自动安装 Docker；打印 `docker compose up -d` 示例。
  - 安装到 `/opt/nyandesk`；创建 `nyandesk` 系统用户；安装 systemd unit；启用但按需启动。
  - 安装完成后**删除安装器自身**；打印 ANSI 彩色成功提示与启动命令示例：
    - `sudo systemctl start nyandesk`
    - `nyandesk-server --help`
    - `nyandesk-server --port 443 --relay`
  - 支持 `--extract-only`（审计/离线）、`--yes`（非交互）、`--uninstall`；`-h/--help` 列出高级参数。
  - 绝不使用 `curl | sh`；不下载未签名包；不在日志打印密码/`.xlkey` 内容。
- 不在 Linux 端重新计算构建号/commit；以 Windows JSON 为唯一真相。

### Android 构建（`adb_build.ps1`）

- 参数：`-PairAddress host:port`、`-PairCode 6位`、`-ConnectAddress host:port`。
- 使用 Android 11+ 无线调试配对：`adb pair` → `adb connect`；验证设备为 Android 16（`ro.build.version.release`）、ABI arm64-v8a。
- 构建 `minSdk 31`（Android 12）、`targetSdk 36`、`compileSdk 36`；只构建/验证 arm64-v8a；**不要求 Android 12 真机**；可选 API 31 模拟器做兼容冒烟。
- 配对码不写日志/不写入脚本历史；构建后 `adb disconnect`；建议关闭无线调试；不使用持久 `adb tcpip 5555`。
- 产物 APK 签名；可选 `adb install`；记录 provenance。

## 27.3 构建 provenance（JSON 字段）

| 字段 | 说明 |
|---|---|
| `schemaVersion` | 1 |
| `product` | NyanDesk |
| `version` | SemVer |
| `buildNumber` | 单调递增/时间戳 |
| `gitCommit` | 6 位短哈希（强制） |
| `gitBranch` | 分支 |
| `gitDirty` | 必须为 false |
| `builtAt` | UTC 时间 |
| `builder` | 机器/用户 |
| `toolchain` | MSVC/.NET/CMake/GCC/Clang/Android SDK 版本 |
| `certificate` | Subject/Issuer/Thumbprint/NotBefore/NotAfter |
| `crypto` | TLS/应用层套件摘要 |
| `artifacts` | 文件名 + SHA-256 |

## 27.4 关于页构建信息

关于页必须显示：

- 产品版本号、构建号、构建时间（UTC+本地）。
- 6 位 git commit；分支；`gitDirty=false` 标记。
- TLS 证书：主题/签发者/有效期/SHA-256 指纹。
- 代码签名证书：主题/签发者/有效期/指纹（若已签名）。
- 当前加密方式：TLS 版本、密钥交换、AEAD、签名算法。
- “复制诊断信息”按钮；不包含密钥/验证码。

## 27.5 驱动采集的许可证说明（已选 A：DXGI/WGC/GDI）

**结论：** 已确认保持严格宽松，不接 NVFBC/厂商专有 Capture SDK。以下解释保留，供未来评审参考。

**“读许可文本后在配置文件里加 `true`”不是法律意义上的接受许可，也不足以让包含厂商 SDK 的代码继续以 Apache-2.0 发布。**

- **接受方式**：NVIDIA Capture SDK 需要加入 NVIDIA Developer Program、下载时点击接受 Capture SDK License Agreement；许可是专有的，不是 OSI 开源许可。配置文件开关只是产品功能开关，不是法律接受。
- **GeForce 限制**：公开许可文本将使用范围限制在 GRID/Tesla/Quadro 2000+；GeForce 消费卡不在授权范围。即使软件能在 GeForce 上调用，也不等于许可允许。
- **对 GitHub/宽松开源的影响**：
  - 核心代码可以继续 Apache-2.0；但一旦仓库包含 NVIDIA 头文件/运行库/示例代码，或链接 NVFBC，整体分发就受 NVIDIA 许可约束，不能对外宣称“全部宽松”。
  - Apache-2.0 不能覆盖 NVIDIA 的专有代码；标注“参考来源”只是署名，不是授权。
  - 若要公开，建议把厂商插件放在独立仓库/独立二进制，默认不构建、不分发，核心仅保留接口；但法律上仍需逐案评审。
- **AMD/Intel**：AMF、oneVPL 是 MIT，但主要覆盖编解码，不是与 NVFBC 对等的桌面采集 SDK；截至调研，没有三家统一、宽松许可的厂商级桌面采集 API。
- **DXGI/WGC 的定位**：DXGI Desktop Duplication 通过 WDDM 显示驱动取桌面纹理，本身就是“驱动路径”，且三家通用；WGC 走 DWM。它们不是厂商私有 SDK，能满足“驱动路径优先”的大部分诉求，UAC 由 SecureHelper 单独处理。

**可选方案：**

| 方案 | 许可证 | 开源 | GeForce | 推荐 |
|---|---|---|---|---|
| A. DXGI/WGC/GDI | 平台 API + 宽松 | 全宽松 | 支持 | 推荐 |
| B. 可选 NVFBC 插件（独立仓库/二进制，默认不构建） | 专有 | 核心宽松；插件不宽松 | 许可受限 | 仅在你接受混合许可时 |
| C. NVFBC 进入主构建 | 专有 | 不再是全宽松 | 许可受限 | 不推荐 |

## 27.6 已接受的补充清单

- 驱动采集：DXGI/WGC/GDI，不接 NVFBC；全宽松。
- 编码：H.264/AV1/VP9 必须；HEVC 硬件可选；码率 1–300 Mbps；画质 3/8/16/30 Mbps 预设。
- 连接悬浮窗：7 项连接信息 + 遥测开关；Windows/Android 必须。
- Linux：原生 + Docker 模板；依赖 apt/dnf/yum/zypper/pacman/apk，缺失则内置。
- 代码签名：开发自签名；公开 GitHub 首选 SignPath Foundation。
- Web 登录：已登录设备名 + 114 位服务器密码（+TOTP）；无设备兜底 `xiaoluo114514QAQ`；`.xlkey` 强加密保存；shell 可重置。
- Linux 产物：单文件自解压安装器，安装依赖后删除自身，彩色提示 + `-h/--help` 示例。
- 构建脚本：`win_build.ps1`（无空格）。
- IPv6 优先、P2P 打洞、失败中继（§12.5）。
- 权限：外设/屏幕/软件设置锁/系统控制（§13.5）。
- 固定码 + 多组临时码（字符组合/过期时间）。
- 中转 IP 设置；114 位密钥仅首次显示、不可再取、日志星号。
- About：版本/构建时间/证书时间/加密方式/6 位 commit。
- Android minSdk 31；Android 16 真机验证；不需要 Android 12 真机。
- 构建流脚本与 provenance JSON。
- 自签名 CA + 一键安装助手（显式同意）。
- 一次性链接 4 小时；管理后台。
- 失败 IP 永久榜；成功 IP 180 天。
- OWASP/漏洞案例/安全验收（§26）。

---

## 27.7 PC 调试参数与 `--debugcli`

`NyanDesk.Desktop.exe` 支持两种本地调试入口：

- `--debug`：显示「Debug」设置页（无密码）；仅本机；不改变安全策略；发布构建可用 feature flag 剔除。
- `--debugcli --<command> [options]`：给 Agent/Service 调试用的本地 CLI；无 GUI、执行后退出。仅 Debug 构建或带 `--debug` 时可用；通过本机命名管道/ALPC 与服务通信，不开放入站端口。

| 命令 | 说明 |
|---|---|
| `--debugcli --help` | 列出命令与示例 |
| `--debugcli --status` | 服务、Agent、当前会话状态 |
| `--debugcli --logs [--follow] [--level <level>] [--out <file>]` | 本机 Agent 日志；`--follow` 持续输出 |
| `--debugcli --set-log-level <level>` | 设置 Agent 日志等级 |
| `--debugcli --debug-port <port>` | 设置本机 debug 端口（1024–65535，仅 localhost） |
| `--debugcli --agent-status` | Agent 进程/采集/编码状态 |
| `--debugcli --agent-restart` | 重启 Agent（需确认） |
| `--debugcli --mobile-logs --code <9位设备码> [--follow] [--out <file>]` | 通过 PC 客户端中转 Android 调试日志 |
| `--debugcli --mobile-log-upload <on|off> --code <9位设备码>` | 切换 Android 日志回传 |
| `--debugcli --upload` | 上传本机脱敏调试日志 |
| `--debugcli --bundle` | 导出诊断 zip（构建信息、脱敏配置、日志） |
| `--debugcli --dump-config` | 输出脱敏后的有效配置 |

示例：

```text
NyanDesk.Desktop.exe --debug
NyanDesk.Desktop.exe --debugcli --status
NyanDesk.Desktop.exe --debugcli --mobile-logs --code 482913775 --follow
```

约束：

- 手机日志中转仅在有活动移动会话或用户批准调试通道时可用；日志经现有 E2EE 会话通道传输，不新建入站端口。
- 输出为 JSON Lines（时间、等级、模块、requestId、message）；禁止输出密码、验证码、token、Cookie、Authorization、密钥、屏幕内容。
- 每次 CLI 调用写审计（命令、用户、结果；不记录日志正文）；`--agent-restart` 与大日志导出需显式确认。
- 生产构建可移除 `--debugcli`；若保留，必须要求 `--debug` 且仅本机可用。

---

# 28. v1.3 补充：安装、签名、分发、悬浮窗与画质

## 28.1 Linux 安装方式：原生 + Docker 模板

单文件安装器必须支持两种模式：

| 模式 | 命令 | 行为 |
|---|---|---|
| 原生安装 | `sudo ./nyandesk-server-linux-x86_64 --native` | 解压到 `/opt/nyandesk`；安装缺失依赖；创建 systemd 服务；删除安装器；打印彩色成功提示 |
| Docker 模板 | `sudo ./nyandesk-server-linux-x86_64 --docker` | 解压 Docker 模板与镜像 tar 到 `/opt/nyandesk/docker`；不自动安装 Docker；打印 `docker compose up -d` 示例 |
| 仅解压 | `--extract-only` | 只解压，不安装、不删除自身，供审计/离线部署 |
| 卸载 | `--uninstall` | 停止服务、删除 `/opt/nyandesk`、保留数据/密钥目录需显式 `--purge` |

**Docker 模板必须包含：**

- `docker-compose.yml`：`api`、`edge`、`postgres`、`caddy`（可选 coturn）。
- `.env.example`：端口、数据目录、日志级别；**不包含 114 位密码**。
- `Caddyfile`：TLS 1.3、HSTS、反代；自签名 CA 模式时挂载证书目录。
- `secrets/README.md`：`.xlkey`、master key 的挂载与权限说明。
- 镜像 tar：`nyandesk-server-linux-<arch>.tar`（由 `linux_build.sh` 产出）。
- 卷：`nyandesk-data`、`nyandesk-certs`、`nyandesk-secrets`、`postgres-data`。
- 端口：443/TCP、443/UDP、3478/UDP；Docker 端口映射即可，不需要 `privileged`。
- 安全：`read_only: true`（除数据卷）、`cap_drop: [ALL]`、`security_opt: [no-new-privileges:true]`、非 root 用户、健康检查、`restart: unless-stopped`。
- 不引入 Redis/MinIO/Grafana；数据库用 PostgreSQL；不把密码写入 compose/env。

## 28.2 代码签名：已选自签名（私有 CA + 叶子证书）

**决定：** 采用**自签名私有 CA + 代码签名叶子证书**，不申请公共 CA。内置公钥用于应用层验签/更新校验；Windows `uiAccess` 仍需要把私有根证书安装到本机 `Trusted Root`，否则安全桌面助手无法以 uiAccess 启动。

| 层 | 机制 | 作用 |
|---|---|---|
| Authenticode | 私有根 CA → 代码签名叶子证书 → 签名 EXE/MSI/Helper | Windows 识别签名；根证书已安装的机器上可满足 uiAccess 信任链 |
| 应用层验签 | Ed25519 更新清单公钥内置客户端/安装器 | 更新包/配置完整性；不依赖 OS 信任 |
| TLS | 独立的自签名 CA/叶子证书 | 传输加密；**不得与代码签名证书复用** |

- **证书规格**：根 CA RSA 4096/SHA-256、有效期 10 年、私钥离线/HSM；叶子 RSA 3072/SHA-256、EKU Code Signing、有效期 3 年、带 RFC 3161 时间戳。
- **根证书安装**：`certutil -addstore -f Root nyandesk-root.cer`（需管理员）；安装器提供勾选项，展示 SHA-256 指纹，必须显式确认；支持卸载；写审计。**禁止静默安装**。
- **内置公钥**：安装器/更新器内置根证书 SPKI SHA-256 + Ed25519 更新公钥；用于校验发布包与更新清单。它**不能替代** Windows Authenticode 信任链。
- **未安装根证书时**：Windows 显示“未知发布者”；uiAccess 助手启动失败（典型 `ERROR_ELEVATION_REQUIRED`/740）；应用进入**降级模式**：普通桌面可控，UAC/安全桌面不可控；界面明确提示，不崩溃。
- **分发**：GitHub Release 附带 `nyandesk-root.cer`、SHA-256、安装/卸载说明；用户需理解“安装自签名根证书 = 信任该根签发的所有证书”。只建议装在自己控制的机器上。
- **安全边界**：根私钥离线保管；泄露后可签发任意受信证书；叶子证书轮换；根证书卸载后 uiAccess 失效；不要用于 TLS。
- **公共产品可选**：未来若想要公共信任，可再申请 SignPath Foundation；当前不阻塞。

| 方案 | 费用 | 公共信任 | 当前选择 |
|---|---|---|---|
| 自签名私有 CA + 叶子 | 免费 | 否（需手动装根证书） | **已选** |
| SignPath Foundation（OSS） | 免费 | 是（发布者显示 SignPath Foundation） | 未来可选 |
| Certum Open Source | 约 €69 起 | 是 | 备选 |
| Azure Trusted Signing | 约 $9.99/月 | 是 | 备选 |
| 传统 OV/EV | 约 $100–600/年 | 是 | 商业发行再考虑 |

**推荐落地：**

1. 生成私有根 CA 和代码签名叶子证书；根私钥离线，叶子用于构建签名。
2. 安装器提供“安装信任根证书（启用 UAC/安全桌面控制）”勾选项；默认不勾选，展示指纹与风险。
3. 未装根证书时发布“降级版”说明：普通远控可用，UAC/管理员窗口不可控。
4. 更新包用内置 Ed25519 公钥验签；安装包用 Authenticode 签名；两者都失败则拒绝更新。
5. 不把根私钥、叶子私钥、PFX 密码提交到 Git/CI 明文；签名在受控构建机/HSM 完成。

## 28.3 Web 登录无设备兜底

- 当服务器**从未有任何设备注册/登录**时，Web 登录允许使用硬编码设备名 **`xiaoluo114514QAQ`**（作者游戏名）作为“设备名”字段。
- 密码仍是首次启动生成的 114 字符服务器密码（数字+大写+小写+特殊符号，四类至少各 1 个）；设备名不是秘密。
- 一旦有第一台设备注册成功，该兜底设备名立即失效；管理员可重置设备表后重新启用。
- 兜底登录同样受 5 次/分钟/IP、锁定、审计、可选 TOTP 约束。
- 配置项：`web.bootstrapDeviceName`，默认 `xiaoluo114514QAQ`；可改但不得为空。
- 目的：首次部署、没有任何客户端在线时，仍能进入 Web 主界面完成初始化；不提供“仅设备名无密码”入口。

## 28.4 编码与码率：支持所有可硬编码格式，含 H.264

- **必须支持**：H.264（硬件 MFT + OpenH264 软件回退）、AV1、VP9；HEVC 在硬件/OS 支持时提供，但因专利默认关闭，用户显式启用并显示提示。
- 能力探测枚举所有 `MFTEnumEx` 编码器；硬件优先；H.264 始终有软件回退，保证兼容。
- 色度/位深：4:4:4 / 4:2:2 / 4:2:0；8/10-bit；按能力协商。
- **码率范围：1–300 Mbps**（自定义），不再限制 100 Mbps。
- **悬浮窗画质预设**（显示档位名，不显示 Mbps）：

| 档位 | 目标码率 | 显示 |
|---|---|---|
| 流畅 | 3 Mbps | “流畅” |
| 高清 | 8 Mbps | “高清” |
| 超清 | 16 Mbps | “超清” |
| 原画 | 30 Mbps | “原画” |
| 自定义 | 1–300 Mbps | “自定义 · 45 Mbps” |

- 预设档位下，悬浮窗只显示档位名；自定义才显示设置码率。实际瞬时码率可在展开的“详细统计”里出现，但主悬浮条不显示。
- 自适应可以在预设目标附近调整实际码率，但 UI 仍显示所选档位；用户锁定档位时不自动改档。

## 28.5 分辨率与“无屏幕”提示

- 采集分辨率以**被控设备当前屏幕支持的最大分辨率**为上限；多屏按所选显示器分别取值；客户端可降分辨率，不得无脑超采样到 4K。
- 显示器关闭/笔记本合盖/台式机无显示器导致没有 DXGI 输出时：
  - 返回错误码 `NO_DISPLAY`（1017）；
  - 主控端提示：“设备没有屏幕，请至少连接一个屏幕，或自行购买 HDMI/DP 欺骗器插在设备上。”
  - 被控端 UI/日志同样提示；
  - **不得**创建虚拟显示器（零内核驱动），不得崩溃/卡死。
- 支持 HDMI/DP dummy plug 作为硬件方案；文档提供购买关键词。
- 显示器热插拔/合盖/开盖要重新枚举；恢复后强制 IDR。

## 28.6 Android 分发：GitHub only

- 不进入 Google Play/国内商店；仅 GitHub Releases 分发 APK。
- 包名 `app.nyandesk.client`；`minSdk 31`（Android 12）、`targetSdk 36`、`compileSdk 36`；arm64-v8a。
- 自建 keystore 签名；发布 SHA-256；提供“未知来源安装”说明。
- 不做 MediaProjection/Accessibility；不做安卓被控；不申请商店敏感权限。
- Android UI 方案（A/B/C/D）**延后决定**；Spec 保留 4 套 HTML 原型，不阻塞 P0 协议/服务端开发。

## 28.7 第三方中继：不存在

- 所有中继服务器均由项目所有者自建/自运营；不接入任何第三方中继、不做联邦、不做第三方节点托管。
- 中继节点之间用 mTLS；节点注册用一次性令牌/证书；不接受匿名节点。
- 文档与 UI 不出现“第三方中继”选项。

## 28.8 商标与图标

- 不做商标检索；使用自绘头像/统一图标；不得使用现有动漫/游戏角色。
- 如果未来商业化，再评估商标；开源/个人分发阶段不阻塞。
- 图标/吉祥物必须为原创 SVG，保留源文件与授权说明。

## 28.9 连接信息悬浮窗（Windows / Android 必须）

连接界面必须有可拖动/可折叠的悬浮窗，包含以下信息，并提供“遥测”开关：

| 字段 | 说明 | 示例 |
|---|---|---|
| 当前延迟 | 端到端估算（网络 RTT/2 + 编码 + 解码 + 渲染 + 抖动缓冲），p50 平滑 | `18 ms` |
| 中转服务器延迟 | 到中继节点的 RTT；P2P 时显示“未使用中继”，但仍可显示探测值 | `12 ms` |
| 设备编码延迟 | 被控端编码耗时 | `3.2 ms` |
| 丢包率 | QUIC 接收丢包率 | `0.2%` |
| 网络类型 | Wi-Fi / 移动数据 / 有线 | `Wi-Fi 6` |
| 连接类型 | P2P / 中继 | `P2P` |
| 画质 | 预设档位名；自定义显示设置的 Mbps | `高清` / `自定义 · 45 Mbps` |

- **遥测开关**：显示/隐藏悬浮窗与统计；默认开；设置持久化；仅本地计算，不上传服务器。
- 布局：默认右上角半透明胶囊；可拖动、折叠为小条；全屏游戏可热键隐藏/显示；不遮挡键鼠/触控关键区域。
- 刷新：文本 2 Hz；颜色阈值：延迟 <20ms 绿、20–50ms 黄、>50ms 红；丢包 <0.5% 绿、0.5–2% 黄、>2% 红。
- 展开后可看 p95、帧率、码率、编码器、分辨率；主条只显示上表字段。
- Windows：WinUI 3 会话窗口内浮动层；可选“分离为置顶小窗”（无 Win32 标题栏，使用 AppWindow + 自定义 chrome）。
- Android：会话 View 内浮动层；不申请 SYSTEM_ALERT_WINDOW；横屏游戏时自动靠边/半透明。
- Web 可选实现同样字段；不作为 P0 强制。

## 28.10 验收补充

- Linux：`--native` / `--docker` 两种安装均能在干净 Ubuntu/Debian 与 RHEL 系验证；Docker 模板可 `docker compose up -d` 启动；依赖缺失时安装或使用内置库。
- 签名：SignPath/自签名两条路径都验证；自签名仅在测试机；uiAccess 助手签名链有效。
- 悬浮窗：Windows/Android 均显示 7 个字段；遥测开关生效；画质档位显示正确；自定义显示 Mbps。
- 码率：1–300 Mbps 可设置；4 档预设映射正确。
- 无屏幕：合盖/拔显示器触发 `NO_DISPLAY` 提示，不崩溃。
- Android：GitHub APK 可安装；Android 16 验证；minSdk 31。
- 中继：无第三方中继入口；节点 mTLS。

---

# 29. 变更记录

| 版本 | 日期 | 变更 |
|---|---|---|
| v1.0 | 2026-12-06 | 初始规格 |
| v1.1 | 2026-12-06 | 增加 §26 安全加固与旧需求补充；加入 OWASP/公开漏洞案例、IP 风控、Web 登录/一次性链接、自签名 CA、构建流与 provenance；确认 Sunshine clean-room、双协议 Scheme、Android 12 最低支持 |
| v1.2 | 2026-12-06 | 确认驱动采集保持 DXGI/WGC；Web 登录改为“已登录设备名 + 114 位服务器密码 + TOTP”，增加 `.xlkey` 与 shell 重置；Linux 改为单文件自解压安装器；构建脚本定名 `win_build.ps1` |
| v1.3 | 2026-12-06 | 增加 Docker 模板安装；代码签名免费方案（SignPath/自签名）；Web 无设备兜底 `xiaoluo114514QAQ`；支持 H.264 等硬编码、1–300 Mbps；无屏幕提示；Android 仅 GitHub 分发；无第三方中继；悬浮窗连接信息/遥测开关/画质档位 |
| v1.4 | 2026-12-06 | 确认 114 位密码为字面 114 字符：数字+大写+小写+特殊符号四类均至少 1 个，CSPRNG 生成后随机洗牌 |
| v1.5 | 2026-12-06 | `.xlkey` 采用 TPM 可选/文件 master key 回退（兼容阿里云 ECS vTPM）；补充 SignPath Foundation 申请链接与条件 |
| v1.6 | 2026-12-06 | 确认自签名代码签名方案：私有 CA + 叶子证书；内置根 SPKI/Ed25519 更新公钥；根证书需手动安装到 Trusted Root 才能启用 uiAccess；未安装则降级运行 |
| v1.7 | 2026-12-06 | 同步 Android 极简 UI v2：4 套方案改为纸白/雾灰/暖砂/墨夜；会话画面 16:10 居中、连接信息浮层重排；新增「我的」与「安全与设备」原型；连接页移除画质档位；网络类型仅标注 WiFi |
| v1.8 | 2026-12-06 | 确认桃红主题（浅色 #D93B6F / 深色 #FF7C9C，图标两种模式均为桃红）；新增完整交互原型：设置与「深色模式开关」、发现、远程、关于构建信息、会话设置、文件传输、横屏预览；我的页删除设备描述；多语言禁用仅 zh-CN，语言入口注释保留 |
| v1.9 | 2026-12-06 | 会话连接信息改为逐行排版并默认展开、不可收起；快捷操作移到会话设置标题下；横屏性能浮窗置于左上角、可拖动，离开左边缘收成设置图标；我的页移除整个设备信息区 |
| v2.0 | 2026-12-07 | 性能浮窗改为半透明无边框常驻卡片、逐行、无开关，移除胶囊；安全与设备增加服务器设置（IP/端口/密钥/指纹）与启用状态；新增连接信息二级页（性能、被控/主控 IP、传输、会话，P2P 不显示中转 IP）；一次性链接增加 Web 后台 API；审计从客户端移除，只在 Web 后台查询/导出 |
| v2.1 | 2026-12-07 | 基于外部 UI 调研优化：横屏右侧竖向工具栏、鼠标/触控模式快捷切换、锁定画面缩放、搜索空状态、触控热区与对比度；README 增加 CC 文字引用声明模板 |
| v2.2 | 2026-12-08 | 增加仓库地址与 Apache-2.0 许可；Android 隐藏调试设置（平台字样连点 5 次 + 默认密码 114514 哈希校验，日志回传/等级/端口）；PC `--debug` 调试页与 `--debugcli`（含 PC 中转手机日志）；新增调试日志 API 与安全约束 |

---

**文档结束。**

> 备注：本规格书是“可执行的意图”，不是最终代码。任何实现偏离必须在 ADR（架构决策记录）中说明理由、影响与回滚方案。安全相关偏离必须由人类评审签字。



