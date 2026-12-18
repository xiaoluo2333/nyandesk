import type { ActivityEntry } from "../types";
import { append, el } from "./dom";

const LEVEL_LABEL: Record<ActivityEntry["level"], string> = {
  info: "INFO",
  ok: "OK",
  warn: "WARN",
  err: "ERR",
};

export function activityList(entries: ActivityEntry[], limit = 8): HTMLElement {
  const list = el("ul", { class: "activity" });
  if (entries.length === 0) {
    list.appendChild(el("li", { class: "muted", text: "暂无事件。操作结果会显示在这里。" }));
    return list;
  }
  for (const entry of entries.slice(0, limit)) {
    const row = el("li", {});
    row.appendChild(
      el("time", {
        text: entry.at.toLocaleTimeString("zh-CN", { hour12: false }),
      }),
    );
    row.appendChild(el("span", { class: `lvl ${entry.level}`, text: LEVEL_LABEL[entry.level] }));
    row.appendChild(el("span", { text: entry.message }));
    list.appendChild(row);
  }
  return list;
}

export function metaRow(label: string, value: string, mono = false): HTMLElement {
  const row = el("div", { class: "row-between small" });
  row.appendChild(el("span", { class: "muted", text: label }));
  row.appendChild(el("span", { class: mono ? "mono" : "", text: value }));
  return row;
}

export function bullets(items: string[]): HTMLElement {
  const list = el("ul", { class: "stack", attrs: { style: "margin:0;padding-left:18px;color:var(--text-soft);font-size:12.5px" } });
  for (const item of items) {
    append(list, el("li", { text: item }));
  }
  return list;
}
