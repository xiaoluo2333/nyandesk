# NyanDesk 喵桌

仓库：<https://github.com/xiaoluo2333/nyandesk>

自托管、端到端加密、低延迟的远程桌面与游戏串流系统。当前阶段为规格书与 Android UI 原型，尚不包含产品实现代码。

## 交付物

- [NyanDesk-SPEC.md](NyanDesk-SPEC.md)：Spec v2.2，含协议、安全、构建、调试与 UI 规格。
- [NyanDesk-Android-Prototype.html](NyanDesk-Android-Prototype.html)：Android 完整交互原型（桃红浅/深色）。
- [NyanDesk-Android-UI-Mockups.html](NyanDesk-Android-UI-Mockups.html)：4 套布局对照与「我的」页样式。
- [LICENSE](LICENSE)：Apache License 2.0 全文。

## 许可

- 代码：Apache-2.0（已选定，见 [LICENSE](LICENSE)）。
- 规格书、README、文档：CC BY 4.0。
- 版权：Copyright 2026 xiaoluo2333。
- 原型图形：原创 CSS/SVG；未复制第三方界面素材或代码。
- 第三方依赖：仅允许 MIT / BSD-2 / BSD-3 / Apache-2.0 / ISC / CC0 / Unlicense / MS-PL / Zlib / 公有领域；详见 SPEC §3。

## 第三方文字引用与 CC 声明

本仓库为纯代码/规格项目，默认不包含第三方教程或文章正文。外部资料以链接引用为主，不复制原文。

如果 README 或文档引用/改编带 CC 协议的文字（例如用文字写的开发教程），必须：

1. 仅引入 CC BY 4.0、CC0 等可兼容内容；CC BY-SA 4.0 文本若引入，其改编段落按 CC BY-SA 4.0 单独共享；CC BY-NC、CC BY-ND 不引入正文，只链接。
2. 标注作者、标题、来源 URL、许可证与版本、是否修改。
3. 在下方 Third-party text notices 表登记；CC BY-SA 的改编段落按相同许可证共享。
4. 无明确许可证的文字只链接或短引用，不整段复制。
5. 商业软件名称、截图、图标仅用于研究交互模式；版权归各自所有者，不复制素材或代码。

### Third-party text notices

| 来源 | 作者 | 许可证 | 使用方式 | 修改说明 |
|---|---|---|---|---|
| 暂无 | — | — | — | — |

## UI 设计参考（仅链接，未复制）

- [TeamViewer · Improved Android Apps](https://www.teamviewer.com/tr/global/support/knowledge-base/teamviewer-classic/mobile/android/improved-android-apps/)：更少标签、设备列表细节、Material 规范。
- [RustDesk Android 文档](https://rustdesk.com/docs/en/client/android/)：触控/鼠标模式、底部工具栏、显示设置。
- [RustDesk 1.5.0](https://ubuntuhandbook.org/index.php/2026/09/rustdesk-1-5-0-is-out-with-screen-zoom-and-pan-lock-for-mobile/)：锁定画面缩放、移动端画布手势。
- [Apache Guacamole 界面文档](https://guacamole.apache.org/doc/gug/using-guacamole.html)：搜索、最近连接与空状态思路。
- [Sunshine client](https://docs.lizardbyte.dev/projects/sunshine-client/latest/) / [Moonlight](https://moonlight-stream.com/)：PC 卡片、焦点态、运行中标记。
- [Microsoft RDP Android](https://learn.microsoft.com/en-us/windows-server/remote/remote-desktop-services/clients/remote-desktop-android) / [iOS](https://learn.microsoft.com/en-us/windows-server/remote/remote-desktop-services/clients/remote-desktop-ios)：连接条常驻/可收起、横竖屏切换、捏合缩放。
- [Material Accessibility](https://m2.material.io/design/usability/accessibility.html)：对比度与触控目标。
- [IT之家 2026 远控对比](https://www.ithome.com/1/035/833.htm) / [InfoQ 移动端远控](https://xie.infoq.cn/article/345bf6bb26a33b994b6e2a7c5)：横屏侧边工具栏、底栏一致性、减少画面遮挡。

> 以上页面仅作为交互模式与信息结构研究；未复制其文字、截图、图标或代码。各页面版权与许可归原作者，使用其内容前请自行核对。

## 调试

- Android：关于 → 平台字样 `Android 16 · arm64-v8a` 1.8 秒内连点 5 次 → 默认密码 `114514` → 调试设置。客户端只保存加盐哈希；连续 3 次失败锁定 60 秒；30 分钟自动锁定。
- PC：`NyanDesk.Desktop.exe --debug` 打开 Debug 设置；`--debugcli --help` 查看命令；`--debugcli --mobile-logs --code <9位设备码> --follow` 通过 PC 客户端中转手机调试日志。
- 调试日志默认不回传；上传前脱敏；远程 debug 端口仅绑定 localhost。
- 警告：`114514` 仅为开发默认值；生产构建必须改密或移除入口，禁止将 debug 端口暴露到公网。

## 说明

- 本项目不使用 GPL/AGPL 代码；参考的商业/开源软件仅做 clean-room 功能研究。
- 详细协议、安全、构建与 UI 规格见 [NyanDesk-SPEC.md](NyanDesk-SPEC.md)。
