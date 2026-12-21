import type { App } from "../app";
import { uiVersion } from "../app";
import { webKernelVersion } from "../kernel/webKernel";
import { badge, button, card, kv, notice } from "../ui/components";
import { bullets } from "../ui/common";
import { el } from "../ui/dom";

const REPO = "https://github.com/xiaoluo2333/nyandesk";
const SPEC = `${REPO}/blob/main/spec_agent/NyanDesk-SPEC.md`;
const ISSUES = `${REPO}/issues`;

export function renderAbout(app: App): HTMLElement {
  const wrap = el("div", { class: "stack" });
  const version = app.isHost
    ? app.state.hostStatus?.app.version ?? "—"
    : app.state.health?.version ?? app.state.session?.serverVersion ?? "—";
  const kernelLabel = app.isHost
    ? ".NET 内核（本地桥接）"
    : webKernelVersion()
      ? `Web 内核 ${webKernelVersion()}`
      : "Web 内核未加载";

  const hero = card({
    className: "card-hero",
    badges: [badge("Apache-2.0", "success"), badge("E2EE", "success")],
  });

  const brand = el("div", { class: "row", attrs: { style: "gap:14px" } });
  const mark = el("div", { class: "brand-mark" });
  const markHolder = el("span");
  markHolder.innerHTML =
    '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round"><path d="M5.5 10.5c0-3 2.7-5.5 6.5-5.5s6.5 2.5 6.5 5.5c0 1.2-.5 2.2-1.3 3.1"/><path d="M8.2 14.6c-1.2.9-2 2.2-2 3.6 0 .7.5 1.3 1.2 1.3h9.2c.7 0 1.2-.6 1.2-1.3 0-1.4-.8-2.7-2-3.6"/><path d="M9.8 11.4h.01M14.2 11.4h.01"/><path d="M10.6 13.6c.8.5 2 .5 2.8 0"/></svg>';
  const svg = markHolder.firstElementChild;
  if (svg) {
    mark.appendChild(svg);
  }
  brand.appendChild(mark);
  const titles = el("div", {});
  titles.appendChild(el("div", { class: "card-title", attrs: { style: "font-size:19px" }, text: "NyanDesk 喵桌" }));
  titles.appendChild(el("div", { class: "small muted", text: "自托管、端到端加密、低延迟、零内核驱动的远程桌面" }));
  brand.appendChild(titles);
  hero.appendChild(brand);

  hero.appendChild(
    el("p", {
      class: "small muted",
      attrs: { style: "margin:0" },
      text: "Linux 桌面端改用 Web 技术栈：同一套 TypeScript 前端既内嵌在 .NET 原生窗口的 WebView 中，也由服务器托管为浏览器远程界面；Windows 端继续使用 WinUI 3，双方共用 Core / IPC / Protocol / Client。",
    }),
  );

  hero.appendChild(
    kv([
      ["宿主版本", version],
      ["界面版本", uiVersion()],
      ["运行模式", app.isHost ? "WebView · 本地宿主" : "浏览器 · 远程控制台"],
      ["内核", kernelLabel],
      ["许可", "Apache-2.0（代码）/ CC BY 4.0（文档与规格）"],
    ]),
  );
  wrap.appendChild(hero);

  const stack = card({
    title: "技术栈",
    subtitle: "业务逻辑只有一套；解码等性能敏感路径在 .NET / C++ 中完成",
  });
  stack.appendChild(
    kv([
      ["前端", "TypeScript + Vite；无运行时框架依赖，无 CDN"],
      ["连接路径", "优先 P2P 直连；仅直连失败时回落零知识中继（只转发密文）"],
      ["Linux 宿主", ".NET 10 + Gtk3/WebKitGTK WebView（P/Invoke），不使用 Electron"],
      ["Windows", "WinUI 3 / Windows App SDK（Windows 端保持原生 UI，共用核心代码）"],
      ["共享代码", "NyanDesk.Core / Ipc / Protocol / Client（C#）"],
      ["性能路径", "解码、采集、加密在 .NET 或 C/C++ 实现，不下放到 JavaScript"],
      ["服务器", "ASP.NET Core 10；Web 远程界面与 API 同源托管"],
    ]),
  );
  wrap.appendChild(stack);

  const compliance = card({
    title: "合规与安全基线",
    subtitle: "随代码一起审查，构建产物附带 provenance 与校验和",
    badges: [badge("allowlist", "accent"), badge("零 GPL/AGPL", "success")],
  });
  compliance.appendChild(
    bullets([
      "依赖许可证只允许 MIT / BSD-2 / BSD-3 / Apache-2.0 / ISC / CC0 / Unlicense / MS-PL / Zlib / PostgreSQL 及平台 SDK 例外。",
      "不使用内核驱动、专有采集 SDK 或 Win32 标题栏；不复制 copyleft 代码。",
      "npm 依赖在 CI 与本地构建时扫描许可证，许可证门禁失败即拒绝构建。",
      "端到端加密 + 零知识中转：服务器只转发密文，审计仅记录标识与字节数。",
      "二维码与设备绑定保持移除；登录使用服务器密钥。",
      "默认无遥测、无云依赖、无第三方分析。",
    ]),
  );
  wrap.appendChild(compliance);

  const links = card({ title: "链接", subtitle: "在系统浏览器中打开" });
  const row = el("div", { class: "row" });
  const open = (url: string): void => {
    void app.openUrl(url).catch(() => {
      window.open(url, "_blank", "noopener,noreferrer");
    });
  };
  row.appendChild(button("GitHub 仓库", { variant: "secondary", icon: "external", onClick: () => open(REPO) }));
  row.appendChild(button("规格书", { variant: "secondary", icon: "external", onClick: () => open(SPEC) }));
  row.appendChild(button("Issues", { variant: "secondary", icon: "external", onClick: () => open(ISSUES) }));
  links.appendChild(row);
  links.appendChild(
    notice("人机协同验证项（SAS 比对、Wayland 置顶、托盘、采集预览、TOTP、Web 会话连接）在设置页逐项标记。", "accent"),
  );
  wrap.appendChild(links);

  wrap.appendChild(
    el("p", {
      class: "footer-note",
      text: "Copyright 2026 xiaoluo2333 · 本界面不加载任何第三方字体、脚本或统计服务。",
    }),
  );
  return wrap;
}
