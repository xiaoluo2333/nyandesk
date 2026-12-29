import type { LogFileSnapshot } from "../types";
import {
  LOG_LEVEL_FILTERS,
  matchesLogLevelFilter,
  parseLogLine,
  type LogLevelFilter,
} from "../lib/logs";
import { button, emptyState, icon, statusPill } from "./components";
import { append, clear, el } from "./dom";

export interface LogViewerOptions {
  load: () => Promise<LogFileSnapshot>;
  intervalMs?: number;
}

export interface LogViewerHandle {
  element: HTMLElement;
  dispose(): void;
  refresh(): Promise<void>;
}

const MAX_VISIBLE_LINES = 800;

/**
 * Terminal-style log file reader. It polls the file-backed transport endpoint
 * instead of subscribing to IPC events, and supports pausing, resuming and
 * clearing the current view without touching the log file itself.
 */
export function createLogViewer(options: LogViewerOptions): LogViewerHandle {
  const intervalMs = options.intervalMs ?? 1500;
  let lines: string[] = [];
  let lastSnapshotLines: string[] = [];
  let filter: LogLevelFilter = "all";
  let paused = false;
  let disposed = false;
  let loading = false;
  let available = true;
  let error: string | null = null;
  let timer: number | null = null;

  const panel = el("div", { class: "log-panel" });

  const toolbar = el("div", { class: "log-toolbar" });
  const statusRow = el("div", { class: "log-status" });
  const liveSlot = el("span", { class: "log-live-slot" });
  const countNode = el("span", { class: "log-count muted small", text: "0 行" });
  append(statusRow, liveSlot, countNode);

  const actions = el("div", { class: "log-actions" });

  const levelSelect = el("select", {
    class: "select log-level-select",
    attrs: { "aria-label": "日志等级", title: "日志等级" },
  });
  for (const item of LOG_LEVEL_FILTERS) {
    const option = el("option", { text: item.label, attrs: { value: item.value } });
    if (item.value === filter) {
      option.selected = true;
    }
    levelSelect.appendChild(option);
  }
  levelSelect.addEventListener("change", () => {
    filter = levelSelect.value as LogLevelFilter;
    paint();
  });

  const pauseButton = button("暂停", {
    variant: "secondary",
    icon: "pause",
    small: true,
    onClick: () => {
      paused = !paused;
      syncControls();
      if (!paused) {
        void refresh();
      }
      schedule();
    },
  });

  const clearButton = button("清空视图", {
    variant: "ghost",
    icon: "trash",
    small: true,
    onClick: () => {
      lines = [];
      paint();
    },
  });

  const refreshButton = button("刷新", {
    variant: "ghost",
    icon: "refresh",
    small: true,
    onClick: () => {
      void refresh();
    },
  });

  append(actions, levelSelect, pauseButton, clearButton, refreshButton);
  append(toolbar, statusRow, actions);
  panel.appendChild(toolbar);

  const terminal = el("div", {
    class: "log-terminal",
    attrs: { role: "log", "aria-label": "日志视图" },
  });
  panel.appendChild(terminal);

  function syncControls(): void {
    clear(pauseButton);
    pauseButton.appendChild(icon(paused ? "play" : "pause", 14));
    append(pauseButton, paused ? "继续" : "暂停");
    pauseButton.setAttribute("aria-pressed", paused ? "true" : "false");
  }

  function visibleLines(): string[] {
    return lines.filter((line) => matchesLogLevelFilter(parseLogLine(line).level, filter));
  }

  function updateCount(): void {
    countNode.textContent = `${visibleLines().length} 行`;
  }

  function paintStatus(): void {
    clear(liveSlot);
    if (!available) {
      liveSlot.appendChild(statusPill("idle", "不可用"));
      return;
    }
    if (error) {
      liveSlot.appendChild(statusPill("bad", "读取失败"));
      return;
    }
    if (paused) {
      liveSlot.appendChild(statusPill("warn", "已暂停"));
      return;
    }
    liveSlot.appendChild(statusPill("ok", loading ? "读取中" : "文件读取"));
  }

  function logLineNode(line: string): HTMLElement {
    const parsed = parseLogLine(line);
    const row = el("div", { class: `log-line lvl-${parsed.level}` });
    if (parsed.timestamp) {
      row.appendChild(el("span", { class: "log-time", text: parsed.timestamp }));
    }
    if (parsed.levelLabel) {
      row.appendChild(el("span", { class: `log-level lvl-${parsed.level}`, text: parsed.levelLabel }));
    }
    row.appendChild(el("span", { class: "log-message", text: parsed.message }));
    return row;
  }

  function paint(): void {
    clear(terminal);
    if (!available) {
      terminal.appendChild(
        emptyState("terminal", "日志文件不可用", "仅本地宿主可读取日志文件。"),
      );
      updateCount();
      paintStatus();
      return;
    }
    if (error) {
      terminal.appendChild(el("div", { class: "log-empty", text: error }));
    } else {
      const visible = visibleLines();
      if (visible.length === 0) {
        terminal.appendChild(el("div", { class: "log-empty", text: "暂无日志" }));
      } else {
        for (const line of visible) {
          terminal.appendChild(logLineNode(line));
        }
        terminal.scrollTop = terminal.scrollHeight;
      }
    }
    updateCount();
    paintStatus();
  }

  function diffSnapshot(snapshot: LogFileSnapshot): string[] {
    const incomingAll = snapshot.lines ?? [];
    let newLines: string[];
    if (lastSnapshotLines.length === 0) {
      newLines = incomingAll;
    } else {
      const previousLast = lastSnapshotLines[lastSnapshotLines.length - 1] ?? "";
      let anchor = -1;
      for (let i = incomingAll.length - 1; i >= 0; i -= 1) {
        if (incomingAll[i] === previousLast) {
          anchor = i;
          break;
        }
      }
      newLines = anchor >= 0 ? incomingAll.slice(anchor + 1) : incomingAll.slice();
    }
    lastSnapshotLines = incomingAll.slice();
    return newLines;
  }

  async function refresh(): Promise<void> {
    if (disposed || loading) {
      return;
    }
    loading = true;
    paintStatus();
    try {
      const snapshot = await options.load();
      if (disposed) {
        return;
      }
      available = snapshot.available;
      error = null;
      if (!available) {
        lines = [];
        lastSnapshotLines = [];
      } else {
        const newLines = diffSnapshot(snapshot);
        if (newLines.length > 0) {
          lines = [...lines, ...newLines].slice(-MAX_VISIBLE_LINES);
        }
      }
    } catch (err) {
      if (disposed) {
        return;
      }
      error = err instanceof Error ? err.message : "读取日志失败。";
    } finally {
      loading = false;
      if (!disposed) {
        paint();
        schedule();
      }
    }
  }

  function schedule(): void {
    if (timer !== null) {
      window.clearTimeout(timer);
      timer = null;
    }
    if (disposed || paused || !available) {
      return;
    }
    timer = window.setTimeout(() => {
      void refresh();
    }, intervalMs);
  }

  syncControls();
  paint();
  void refresh();

  return {
    element: panel,
    refresh,
    dispose: () => {
      disposed = true;
      if (timer !== null) {
        window.clearTimeout(timer);
        timer = null;
      }
    },
  };
}
