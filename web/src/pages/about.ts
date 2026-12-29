import type { App } from "../app";
import { uiVersion } from "../app";
import { webKernelVersion } from "../kernel/webKernel";
import { badge, button, card, kv } from "../ui/components";
import { el } from "../ui/dom";

const REPO = "https://github.com/xiaoluo2333/nyandesk";
const SPEC = `${REPO}/blob/main/spec_agent/NyanDesk-SPEC.md`;
const ISSUES = `${REPO}/issues`;

export function renderAbout(app: App): HTMLElement {
  const wrap = el("div", { class: "stack" });
  const version = app.isHost
    ? app.state.hostStatus?.app.version ?? uiVersion()
    : app.state.health?.version ?? app.state.session?.serverVersion ?? "—";
  const kernelLabel = app.isHost
    ? ".NET 内核"
    : webKernelVersion()
      ? `Web 内核 ${webKernelVersion()}`
      : "Web 内核未加载";

  const hero = card({
    className: "card-hero",
    badges: [badge("Apache-2.0", "success")],
  });

  const brand = el("div", { class: "about-brand" });
  const mark = el("div", { class: "brand-mark" });
  mark.innerHTML =
    '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M5.5 10.5c0-3 2.7-5.5 6.5-5.5s6.5 2.5 6.5 5.5c0 1.2-.5 2.2-1.3 3.1"/><path d="M8.2 14.6c-1.2.9-2 2.2-2 3.6 0 .7.5 1.3 1.2 1.3h9.2c.7 0 1.2-.6 1.2-1.3 0-1.4-.8-2.7-2-3.6"/><path d="M9.8 11.4h.01M14.2 11.4h.01"/><path d="M10.6 13.6c.8.5 2 .5 2.8 0"/></svg>';
  brand.appendChild(mark);
  brand.appendChild(el("div", { class: "about-title", text: "NyanDesk 喵桌" }));
  hero.appendChild(brand);

  hero.appendChild(
    kv([
      ["版本", version],
      ["界面版本", uiVersion()],
      ["运行模式", app.isHost ? "本地宿主" : "Web 远程"],
      ["内核", kernelLabel],
      ["许可", "Apache-2.0 / CC BY 4.0"],
    ]),
  );
  wrap.appendChild(hero);

  const links = card({ title: "链接" });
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
  wrap.appendChild(links);
  return wrap;
}
