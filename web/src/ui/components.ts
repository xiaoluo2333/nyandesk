import type { Child } from "./types";
import { append, el, svgFromMarkup } from "./dom";
import { iconMarkup } from "./icons";

export type Tone = "neutral" | "accent" | "success" | "warning" | "danger";

export function icon(name: string, size = 16): SVGElement {
  const svg = svgFromMarkup(iconMarkup(name));
  svg.style.width = `${size}px`;
  svg.style.height = `${size}px`;
  return svg;
}

export interface ButtonOptions {
  variant?: "primary" | "secondary" | "ghost" | "danger";
  icon?: string;
  small?: boolean;
  title?: string;
  type?: "button" | "submit";
  onClick?: (event: MouseEvent) => void;
}

export function button(label: string, options: ButtonOptions = {}): HTMLButtonElement {
  const classes = ["btn"];
  if (options.variant === "primary") {
    classes.push("btn-primary");
  } else if (options.variant === "ghost") {
    classes.push("btn-ghost");
  } else if (options.variant === "danger") {
    classes.push("btn-danger");
  }
  if (options.small) {
    classes.push("btn-sm");
  }

  const node = el("button", {
    class: classes.join(" "),
    title: options.title,
    attrs: { type: options.type ?? "button" },
    on: options.onClick ? { click: options.onClick } : {},
  });
  if (options.icon) {
    node.appendChild(icon(options.icon, options.small ? 14 : 15));
  }
  append(node, label);
  return node;
}

export function iconButton(name: string, label: string, onClick: () => void): HTMLButtonElement {
  return el(
    "button",
    {
      class: "btn icon-btn",
      title: label,
      attrs: { type: "button", "aria-label": label },
      on: { click: onClick },
    },
    icon(name, 15),
  );
}

export function badge(text: string, tone: Tone = "neutral"): HTMLSpanElement {
  const node = el("span", { class: `badge badge-${tone}` });
  node.appendChild(el("span", { class: "badge-dot" }));
  append(node, text);
  return node;
}

export function humanBadge(): HTMLSpanElement {
  return badge("需人工验收", "warning");
}

export function statusPill(tone: "ok" | "warn" | "bad" | "idle", text: string): HTMLSpanElement {
  const node = el("span", { class: `status-pill ${tone === "idle" ? "" : tone}`.trim() });
  node.appendChild(el("span", { class: "pulse" }));
  append(node, text);
  return node;
}

export interface CardOptions {
  title?: string;
  subtitle?: string;
  actions?: Child[];
  className?: string;
  badges?: HTMLElement[];
}

export function card(options: CardOptions, ...children: Child[]): HTMLElement {
  const node = el("section", {
    class: `card ${options.className ?? ""}`.trim(),
  });

  if (options.title || options.subtitle || options.actions?.length || options.badges?.length) {
    const head = el("div", { class: "card-head" });
    const titles = el("div", {});
    if (options.title) {
      const titleRow = el("div", { class: "row" });
      titleRow.appendChild(el("h2", { class: "card-title", text: options.title }));
      for (const item of options.badges ?? []) {
        titleRow.appendChild(item);
      }
      titles.appendChild(titleRow);
    }
    if (options.subtitle) {
      titles.appendChild(el("p", { class: "card-sub", text: options.subtitle }));
    }
    head.appendChild(titles);
    if (options.actions?.length) {
      const actions = el("div", { class: "card-actions" });
      append(actions, ...options.actions);
      head.appendChild(actions);
    }
    node.appendChild(head);
  }

  append(node, ...children);
  return node;
}

export function kv(items: Array<[string, Child]>): HTMLDListElement {
  const list = el("dl", { class: "kv" });
  for (const [label, value] of items) {
    list.appendChild(el("dt", { text: label }));
    const dd = el("dd", {});
    append(dd, value);
    list.appendChild(dd);
  }
  return list;
}

export function stat(label: string, value: Child): HTMLElement {
  const node = el("div", { class: "stat" });
  node.appendChild(el("div", { class: "stat-label", text: label }));
  const valueNode = el("div", { class: "stat-value" });
  append(valueNode, value);
  node.appendChild(valueNode);
  return node;
}

export function notice(text: string, tone: "neutral" | "accent" | "success" = "neutral"): HTMLElement {
  const node = el("div", { class: `notice ${tone === "neutral" ? "" : tone}`.trim() });
  node.appendChild(icon(tone === "success" ? "check" : tone === "accent" ? "spark" : "alert", 16));
  node.appendChild(el("div", { text }));
  return node;
}

export function emptyState(iconName: string, title: string, description: string): HTMLElement {
  const node = el("div", { class: "empty" });
  node.appendChild(icon(iconName, 26));
  node.appendChild(el("div", { class: "card-title", text: title }));
  node.appendChild(el("p", { class: "card-sub", text: description }));
  return node;
}

export function field(
  labelText: string,
  input: HTMLInputElement,
  hint?: string,
): HTMLElement {
  const id = input.id || `field-${Math.random().toString(36).slice(2, 9)}`;
  input.id = id;
  const node = el("div", { class: "field" });
  node.appendChild(el("label", { text: labelText, attrs: { for: id } }));
  node.appendChild(input);
  if (hint) {
    node.appendChild(el("span", { class: "hint", text: hint }));
  }
  return node;
}

export function formError(message: string): HTMLElement {
  const node = el("div", { class: "form-error", attrs: { role: "alert" } });
  node.appendChild(icon("alert", 15));
  node.appendChild(el("span", { text: message }));
  return node;
}

export function formOk(message: string): HTMLElement {
  const node = el("div", { class: "form-ok", attrs: { role: "status" } });
  node.appendChild(icon("check", 15));
  node.appendChild(el("span", { text: message }));
  return node;
}

export function checklist(
  items: Array<{ title: string; description: string; badge?: HTMLElement }>,
): HTMLUListElement {
  const list = el("ul", { class: "checklist" });
  for (const item of items) {
    const row = el("li", {});
    const desc = el("div", { class: "desc" });
    desc.appendChild(el("strong", { text: item.title }));
    desc.appendChild(el("span", { text: item.description }));
    row.appendChild(desc);
    row.appendChild(item.badge ?? badge("待验收", "neutral"));
    list.appendChild(row);
  }
  return list;
}

let toastHost: HTMLElement | null = null;

export function toast(message: string, tone: "ok" | "err" | "warn" | "info" = "info"): void {
  if (!toastHost) {
    toastHost = el("div", { class: "toast-stack", attrs: { "aria-live": "polite" } });
    document.body.appendChild(toastHost);
  }
  const node = el("div", { class: `toast ${tone === "info" ? "" : tone}`.trim(), text: message });
  toastHost.appendChild(node);
  window.setTimeout(() => {
    node.remove();
  }, 4200);
}
