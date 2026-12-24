import "./admin.css";
import { append, clear, copyText, el } from "../src/ui/dom";

interface AdminSession {
  authenticated: boolean;
  expiresAtUtc: string;
}

interface DeviceSummary {
  deviceCode: string;
  deviceCodeDisplay: string;
  deviceName: string;
  platform: string;
  fingerprint: string;
  registeredAtUtc: string;
}

interface DeviceList {
  count: number;
  devices: DeviceSummary[];
}

interface AuditEvent {
  kind: string;
  occurredAtUtc: string;
  sessionId?: string;
  deviceCode?: string;
  detail?: string;
}

interface AuditResponse {
  count: number;
  events: AuditEvent[];
}

interface ServerLogResponse {
  count: number;
  lines: string[];
}

interface KeyResetResponse {
  serverKey: string;
  fingerprint: string;
  resetAtUtc: string;
}

type AdminRoute = "devices" | "key" | "audit" | "logs";
type LiveState = "connecting" | "live" | "paused" | "error";

class AdminApiError extends Error {
  readonly status: number;
  readonly code: string;

  constructor(status: number, code: string, message: string) {
    super(message);
    this.name = "AdminApiError";
    this.status = status;
    this.code = code;
  }
}

interface AdminState {
  route: AdminRoute;
  session: AdminSession | null;
  devices: DeviceSummary[] | null;
  devicesError: string | null;
  audit: AuditEvent[];
  auditError: string | null;
  filterKind: string;
  filterDevice: string;
  filterSession: string;
  keyResult: KeyResetResponse | null;
  keyError: string | null;
  keyConfirm: boolean;
  content: HTMLElement | null;
  topbarTitle: HTMLElement | null;
  topbarSubtitle: HTMLElement | null;
  auditRowsHost: HTMLElement | null;
  auditCountHost: HTMLElement | null;
  logs: string[];
  logsError: string | null;
  logsErrorHost: HTMLElement | null;
  logsHost: HTMLElement | null;
  logsCountHost: HTMLElement | null;
  logsLiveHost: HTMLElement | null;
  logsPauseButton: HTMLButtonElement | null;
  logsLive: LiveState;
  logsPaused: boolean;
  logsWs: WebSocket | null;
  logsReconnectTimer: number | null;
  logsPendingLines: string[];
  logsFlushing: boolean;
  logsEventTimestamps: number[];
}

const state: AdminState = {
  route: readRoute(),
  session: null,
  devices: null,
  devicesError: null,
  audit: [],
  auditError: null,
  filterKind: "",
  filterDevice: "",
  filterSession: "",
  keyResult: null,
  keyError: null,
  keyConfirm: false,
  content: null,
  topbarTitle: null,
  topbarSubtitle: null,
  auditRowsHost: null,
  auditCountHost: null,
  logs: [],
  logsError: null,
  logsErrorHost: null,
  logsHost: null,
  logsCountHost: null,
  logsLiveHost: null,
  logsPauseButton: null,
  logsLive: "connecting",
  logsPaused: false,
  logsWs: null,
  logsReconnectTimer: null,
  logsPendingLines: [],
  logsFlushing: false,
  logsEventTimestamps: [],
};

const ROUTES: Record<AdminRoute, { label: string; title: string; subtitle: string }> = {
  devices: { label: "设备", title: "已认证设备", subtitle: "服务器设备表中已注册的受控端" },
  key: { label: "服务器密钥", title: "服务器密钥", subtitle: "重置后旧密钥立即失效，Web 会话全部注销" },
  audit: { label: "审计日志", title: "审计日志", subtitle: "按事件类型、设备码或会话 ID 查询审计记录" },
  logs: { label: "服务器日志", title: "服务器日志", subtitle: "读取服务端日志文件并实时推送" },
};

async function api<T>(path: string, options: { method?: "GET" | "POST"; body?: unknown } = {}): Promise<T> {
  const response = await fetch(path, {
    method: options.method ?? "GET",
    credentials: "same-origin",
    cache: "no-store",
    redirect: "error",
    headers: {
      Accept: "application/json",
      ...(options.body === undefined
        ? {}
        : { "Content-Type": "application/json", "X-NyanDesk-Web": "1" }),
    },
    ...(options.body === undefined ? {} : { body: JSON.stringify(options.body) }),
  });

  const text = await response.text();
  let payload: unknown = null;
  if (text) {
    try {
      payload = JSON.parse(text) as unknown;
    } catch {
      payload = null;
    }
  }

  if (!response.ok) {
    const error = (payload as { error?: { code?: string; message?: string } } | null)?.error;
    throw new AdminApiError(
      response.status,
      error?.code ?? `http_${response.status}`,
      error?.message ?? `请求失败（HTTP ${response.status}）。`,
    );
  }

  return payload as T;
}

function readRoute(): AdminRoute {
  const raw = window.location.hash.replace(/^#\/?/, "").split("?")[0] ?? "";
  return raw === "key" || raw === "audit" || raw === "logs" ? raw : "devices";
}

function iconMarkup(
  name: "devices" | "key" | "audit" | "logs" | "logout" | "refresh" | "copy" | "shield" | "alert",
): string {
  const open =
    '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">';
  switch (name) {
    case "devices":
      return `${open}<rect x="3.5" y="5" width="12" height="9" rx="1.6"/><path d="M7 17.5h5"/><rect x="17" y="9" width="3.5" height="8" rx="1.2"/></svg>`;
    case "key":
      return `${open}<circle cx="8" cy="12" r="3.5"/><path d="M11.5 12H21"/><path d="M17 12v3"/><path d="M14 12v2"/></svg>`;
    case "audit":
      return `${open}<rect x="4" y="3.5" width="16" height="17" rx="2"/><path d="M8 8h8M8 12h8M8 16h5"/></svg>`;
    case "logs":
      return `${open}<rect x="3" y="5" width="18" height="14" rx="2"/><path d="m7 10 2.5 2L7 14"/><path d="M12.5 14.5H17"/></svg>`;
    case "logout":
      return `${open}<path d="M14 4h4a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2h-4"/><path d="m9 15 3-3-3-3"/><path d="M12 12H3"/></svg>`;
    case "refresh":
      return `${open}<path d="M20 11a8 8 0 1 0-2.3 6"/><path d="M20 5v6h-6"/></svg>`;
    case "copy":
      return `${open}<rect x="9" y="9" width="10" height="10" rx="2"/><path d="M15 9V6a2 2 0 0 0-2-2H6a2 2 0 0 0-2 2v7a2 2 0 0 0 2 2h3"/></svg>`;
    case "shield":
      return `${open}<path d="M12 3.5 5 6v5.5c0 4.2 2.9 7.4 7 9 4.1-1.6 7-4.8 7-9V6z"/><path d="m9 12 2 2 4-4"/></svg>`;
    case "alert":
    default:
      return `${open}<path d="M12 4 3 20h18z"/><path d="M12 10v4.5"/><path d="M12 17.5h.01"/></svg>`;
  }
}

function icon(name: Parameters<typeof iconMarkup>[0], size = 16): SVGElement {
  const holder = document.createElement("span");
  holder.innerHTML = iconMarkup(name);
  const svg = holder.firstElementChild;
  if (!(svg instanceof SVGElement)) {
    throw new Error("invalid icon");
  }
  svg.style.width = `${size}px`;
  svg.style.height = `${size}px`;
  return svg;
}

function brandMark(): HTMLElement {
  const mark = el("div", { class: "admin-brand-mark" });
  mark.appendChild(icon("shield", 20));
  return mark;
}

function errorMessage(error: unknown): string {
  if (error instanceof AdminApiError) {
    return error.message;
  }
  if (error instanceof Error) {
    return error.message;
  }
  return "发生未知错误。";
}

function formatTime(value: string | undefined): string {
  if (!value) {
    return "—";
  }
  const date = new Date(value);
  return Number.isNaN(date.getTime()) ? value : date.toLocaleString("zh-CN", { hour12: false });
}

function renderLogin(message = ""): void {
  closeLogSocket();
  const root = document.getElementById("app");
  if (!root) {
    return;
  }
  clear(root);
  const wrap = el("div", { class: "admin-login-wrap" });
  const panel = el("div", { class: "admin-login-panel" });

  const brand = el("div", { class: "admin-brand" });
  brand.appendChild(brandMark());
  const brandText = el("div", {});
  brandText.appendChild(el("div", { class: "admin-brand-title", text: "NyanDesk" }));
  brandText.appendChild(el("div", { class: "admin-brand-sub", text: "隐藏管理后台" }));
  brand.appendChild(brandText);
  panel.appendChild(brand);

  panel.appendChild(el("h1", { text: "管理后台登录" }));
  panel.appendChild(
    el("p", {
      text: "此入口仅通过服务端日志公布，前端任何页面都不提供链接。登录密码就是连接服务器使用的服务器密钥。",
    }),
  );

  const form = el("form", { class: "stack" });
  const field = el("div", { class: "field" });
  field.appendChild(el("label", { text: "服务器密钥", attrs: { for: "admin-key" } }));
  const input = el("input", {
    class: "input mono",
    attrs: {
      id: "admin-key",
      type: "password",
      placeholder: "114 位服务器密钥",
      autocomplete: "off",
      maxlength: "256",
      spellcheck: "false",
    },
  });
  field.appendChild(input);
  form.appendChild(field);

  const errorSlot = el("div", {});
  if (message) {
    errorSlot.appendChild(el("div", { class: "form-error", text: message }));
  }
  form.appendChild(errorSlot);

  const submit = el("button", {
    class: "btn btn-primary",
    attrs: { type: "submit" },
    text: "登录管理后台",
  });
  form.appendChild(submit);

  form.addEventListener("submit", (event) => {
    event.preventDefault();
    clear(errorSlot);
    const key = input.value;
    if (!key) {
      errorSlot.appendChild(el("div", { class: "form-error", text: "请输入服务器密钥。" }));
      input.focus();
      return;
    }
    submit.disabled = true;
    submit.textContent = "正在验证…";
    void api<AdminSession>("./api/login", { method: "POST", body: { serverKey: key } })
      .then((session) => {
        state.session = session;
        renderShell();
      })
      .catch((error: unknown) => {
        errorSlot.appendChild(el("div", { class: "form-error", text: errorMessage(error) }));
      })
      .finally(() => {
        submit.disabled = false;
        submit.textContent = "登录管理后台";
      });
  });

  panel.appendChild(form);
  panel.appendChild(
    el("p", {
      class: "tiny muted",
      text: "Linux 桌面壳已在代码层禁止进入管理后台；此页面仅供浏览器访问。",
    }),
  );
  wrap.appendChild(panel);
  root.appendChild(wrap);
  input.focus();
}

function renderShell(): void {
  const root = document.getElementById("app");
  if (!root) {
    return;
  }
  clear(root);

  const shell = el("div", { class: "admin-shell" });
  const sidebar = el("aside", { class: "admin-sidebar" });

  const brand = el("div", { class: "admin-brand" });
  brand.appendChild(brandMark());
  const brandText = el("div", {});
  brandText.appendChild(el("div", { class: "admin-brand-title", text: "NyanDesk" }));
  brandText.appendChild(el("div", { class: "admin-brand-sub", text: "管理后台" }));
  brand.appendChild(brandText);
  sidebar.appendChild(brand);

  const navSection = el("div", { class: "stack" });
  navSection.appendChild(el("div", { class: "admin-section-label", text: "管理" }));
  const nav = el("nav", { class: "admin-nav", attrs: { "aria-label": "管理导航" } });
  const navButtons = new Map<AdminRoute, HTMLButtonElement>();
  for (const route of ["devices", "key", "audit", "logs"] as AdminRoute[]) {
    const button = el("button", {
      class: "admin-nav-item",
      attrs: { type: "button" },
      on: {
        click: () => {
          window.location.hash = `#/${route}`;
        },
      },
    });
    const iconName = route === "devices" ? "devices" : route === "key" ? "key" : route === "audit" ? "audit" : "logs";
    button.appendChild(icon(iconName, 16));
    append(button, ROUTES[route].label);
    navButtons.set(route, button);
    nav.appendChild(button);
  }
  navSection.appendChild(nav);
  sidebar.appendChild(navSection);

  const foot = el("div", { class: "admin-sidebar-foot" });
  const meta = el("div", { class: "row-between tiny muted" });
  meta.appendChild(el("span", { text: "会话到期" }));
  meta.appendChild(el("span", { class: "mono", text: formatTime(state.session?.expiresAtUtc) }));
  foot.appendChild(meta);
  const logout = el("button", {
    class: "btn btn-ghost btn-sm",
    attrs: { type: "button" },
    on: {
      click: () => {
        void api<unknown>("./api/logout", { method: "POST", body: {} })
          .catch(() => undefined)
          .finally(() => {
            state.session = null;
            renderLogin();
          });
      },
    },
  });
  logout.appendChild(icon("logout", 14));
  append(logout, "退出管理后台");
  foot.appendChild(logout);
  sidebar.appendChild(foot);

  const main = el("div", { class: "admin-main" });
  const topbar = el("header", { class: "admin-topbar" });
  const titles = el("div", {});
  state.topbarTitle = el("h1", { text: "" });
  state.topbarSubtitle = el("p", { text: "" });
  titles.appendChild(state.topbarTitle);
  titles.appendChild(state.topbarSubtitle);
  topbar.appendChild(titles);
  const actions = el("div", { class: "admin-topbar-actions" });
  actions.appendChild(el("span", { class: "badge badge-success", text: "隐藏入口已启用" }));
  topbar.appendChild(actions);
  main.appendChild(topbar);

  const content = el("div", { class: "admin-content" });
  state.content = el("div", { class: "admin-content-inner" });
  content.appendChild(state.content);
  main.appendChild(content);

  shell.appendChild(sidebar);
  shell.appendChild(main);
  root.appendChild(shell);

  const syncNav = (): void => {
    for (const [route, button] of navButtons) {
      if (route === state.route) {
        button.setAttribute("aria-current", "page");
      } else {
        button.removeAttribute("aria-current");
      }
    }
  };
  (window as unknown as { __adminSyncNav?: () => void }).__adminSyncNav = syncNav;
  syncNav();
  renderRoute();
}

function renderRoute(): void {
  state.route = readRoute();
  const route = ROUTES[state.route];
  if (state.topbarTitle) {
    state.topbarTitle.textContent = route.title;
  }
  if (state.topbarSubtitle) {
    state.topbarSubtitle.textContent = route.subtitle;
  }
  (window as unknown as { __adminSyncNav?: () => void }).__adminSyncNav?.();

  if (state.route !== "logs") {
    closeLogSocket();
    state.logsPaused = false;
    state.logsLive = "connecting";
  }
  state.auditRowsHost = null;
  state.auditCountHost = null;
  state.logsErrorHost = null;
  state.logsHost = null;
  state.logsCountHost = null;
  state.logsLiveHost = null;
  state.logsPauseButton = null;
  if (!state.content) {
    return;
  }
  clear(state.content);
  if (state.route === "devices") {
    renderDevicesPage();
  } else if (state.route === "key") {
    renderKeyPage();
  } else if (state.route === "audit") {
    renderAuditPage();
  } else {
    renderLogsPage();
  }
}

/* ------------------------------------------------------------------ devices */

let devicePaintHook: (() => void) | null = null;

function renderDevicesPage(): void {
  if (!state.content) {
    return;
  }
  const card = el("section", { class: "card" });
  const head = el("div", { class: "card-head" });
  const titles = el("div", {});
  titles.appendChild(el("h2", { class: "card-title", text: "已认证设备" }));
  const sub = el("p", { class: "card-sub", text: "正在读取设备列表…" });
  titles.appendChild(sub);
  head.appendChild(titles);
  const actions = el("div", { class: "card-actions" });
  const refresh = el("button", {
    class: "btn btn-sm",
    attrs: { type: "button" },
    on: { click: () => void loadDevices() },
  });
  refresh.appendChild(icon("refresh", 14));
  append(refresh, "刷新");
  actions.appendChild(refresh);
  head.appendChild(actions);
  card.appendChild(head);

  const body = el("div", {});
  card.appendChild(body);
  state.content.appendChild(card);

  const paint = (): void => {
    clear(body);
    if (state.devicesError) {
      body.appendChild(el("div", { class: "form-error", text: state.devicesError }));
      return;
    }
    if (!state.devices) {
      body.appendChild(el("div", { class: "empty", text: "正在加载设备列表…" }));
      return;
    }
    sub.textContent = `共 ${state.devices.length} 台设备`;
    if (state.devices.length === 0) {
      body.appendChild(el("div", { class: "empty", text: "还没有已注册设备。" }));
      return;
    }
    const table = el("table", { class: "table" });
    const thead = el("thead", {});
    const headRow = el("tr", {});
    for (const label of ["设备名", "设备码", "平台", "公钥指纹", "注册时间"]) {
      headRow.appendChild(el("th", { text: label }));
    }
    thead.appendChild(headRow);
    table.appendChild(thead);
    const tbody = el("tbody", {});
    for (const device of state.devices) {
      const row = el("tr", {});
      row.appendChild(el("td", { text: device.deviceName || "未命名设备" }));
      row.appendChild(el("td", { class: "code", text: device.deviceCodeDisplay }));
      row.appendChild(el("td", { text: device.platform || "未知" }));
      row.appendChild(el("td", { class: "mono", text: device.fingerprint }));
      row.appendChild(el("td", { text: formatTime(device.registeredAtUtc) }));
      tbody.appendChild(row);
    }
    table.appendChild(tbody);
    body.appendChild(table);
  };

  devicePaintHook = paint;
  paint();
  void loadDevices();
}

async function loadDevices(repaint = true): Promise<void> {
  try {
    const list = await api<DeviceList>("./api/devices");
    state.devices = list.devices;
    state.devicesError = null;
  } catch (error) {
    state.devicesError = errorMessage(error);
  }
  if (repaint) {
    devicePaintHook?.();
  }
}

/* ------------------------------------------------------------------ server key */

function renderKeyPage(): void {
  if (!state.content) {
    return;
  }
  const card = el("section", { class: "card" });
  const head = el("div", { class: "card-head" });
  const titles = el("div", {});
  titles.appendChild(el("h2", { class: "card-title", text: "服务器密钥" }));
  titles.appendChild(el("p", { class: "card-sub", text: "重置会生成新的 114 位密钥，旧密钥与全部 Web 会话立即失效" }));
  head.appendChild(titles);
  card.appendChild(head);

  card.appendChild(
    el("div", {
      class: "notice danger",
      text: "请确认当前没有正在依赖旧密钥的设备。新密钥只显示一次，请立即妥善保存；管理后台会话会自动续签，浏览器 Web 会话需重新登录。",
    }),
  );

  if (state.keyError) {
    card.appendChild(el("div", { class: "form-error", text: state.keyError }));
  }

  if (state.keyResult) {
    const reveal = el("div", { class: "key-reveal" });
    reveal.appendChild(el("div", { class: "badge badge-warning", text: "新密钥仅显示一次" }));
    reveal.appendChild(el("div", { class: "key-value", text: state.keyResult.serverKey }));
    const row = el("div", { class: "row-between" });
    row.appendChild(
      el("span", {
        class: "tiny muted mono",
        text: `指纹 ${state.keyResult.fingerprint} · ${formatTime(state.keyResult.resetAtUtc)}`,
      }),
    );
    const copy = el("button", {
      class: "btn btn-sm",
      attrs: { type: "button" },
      on: {
        click: () => {
          void copyText(state.keyResult?.serverKey ?? "").then((ok) => {
            copy.textContent = ok ? "已复制" : "复制失败";
          });
        },
      },
    });
    copy.appendChild(icon("copy", 14));
    append(copy, "复制新密钥");
    row.appendChild(copy);
    reveal.appendChild(row);
    card.appendChild(reveal);
  }

  const actions = el("div", { class: "row" });
  if (!state.keyConfirm) {
    const start = el("button", {
      class: "btn btn-danger",
      attrs: { type: "button" },
      on: {
        click: () => {
          state.keyConfirm = true;
          state.keyError = null;
          renderKeyPage();
        },
      },
    });
    start.appendChild(icon("key", 15));
    append(start, "重置服务器密钥");
    actions.appendChild(start);
  } else {
    actions.appendChild(
      el("span", { class: "small", text: "确认立即重置？旧密钥将无法再登录。" }),
    );
    const confirm = el("button", {
      class: "btn btn-danger",
      attrs: { type: "button" },
      on: {
        click: () => {
          confirm.disabled = true;
          confirm.textContent = "正在重置…";
          void api<KeyResetResponse>("./api/keys/reset", { method: "POST", body: {} })
            .then((result) => {
              state.keyResult = result;
              state.keyConfirm = false;
              state.keyError = null;
              renderKeyPage();
            })
            .catch((error: unknown) => {
              state.keyError = errorMessage(error);
              state.keyConfirm = false;
              renderKeyPage();
            });
        },
      },
    });
    append(confirm, "确认重置");
    const cancel = el("button", {
      class: "btn",
      attrs: { type: "button" },
      on: {
        click: () => {
          state.keyConfirm = false;
          renderKeyPage();
        },
      },
    });
    append(cancel, "取消");
    actions.appendChild(confirm);
    actions.appendChild(cancel);
  }
  card.appendChild(actions);
  state.content.appendChild(card);
}

/* ------------------------------------------------------------------ audit query (pure) */

function renderAuditPage(): void {
  if (!state.content) {
    return;
  }
  const card = el("section", { class: "card" });
  const head = el("div", { class: "card-head" });
  const titles = el("div", {});
  titles.appendChild(el("h2", { class: "card-title", text: "审计日志" }));
  const count = el("p", { class: "card-sub", text: "正在查询审计记录…" });
  state.auditCountHost = count;
  titles.appendChild(count);
  head.appendChild(titles);
  const actions = el("div", { class: "card-actions" });
  const refresh = el("button", {
    class: "btn btn-sm",
    attrs: { type: "button" },
    on: { click: () => void loadAudit() },
  });
  refresh.appendChild(icon("refresh", 14));
  append(refresh, "刷新");
  actions.appendChild(refresh);
  head.appendChild(actions);
  card.appendChild(head);

  const toolbar = el("form", { class: "toolbar" });
  const makeInput = (label: string, placeholder: string, value: string, onInput: (value: string) => void) => {
    const wrap = el("div", { class: "field-inline" });
    wrap.appendChild(el("label", { text: label }));
    const input = el("input", {
      class: "input",
      attrs: { type: "text", placeholder, value, spellcheck: "false" },
      on: { input: (event) => onInput((event.target as HTMLInputElement).value) },
    });
    wrap.appendChild(input);
    return wrap;
  };
  toolbar.appendChild(
    makeInput("事件类型", "如 web.login 或 relay", state.filterKind, (value) => {
      state.filterKind = value;
    }),
  );
  toolbar.appendChild(
    makeInput("设备码", "按设备码过滤", state.filterDevice, (value) => {
      state.filterDevice = value;
    }),
  );
  toolbar.appendChild(
    makeInput("会话 ID", "按会话 ID 过滤", state.filterSession, (value) => {
      state.filterSession = value;
    }),
  );
  const query = el("button", { class: "btn btn-primary", attrs: { type: "submit" }, text: "查询" });
  toolbar.appendChild(query);
  toolbar.addEventListener("submit", (event) => {
    event.preventDefault();
    void loadAudit();
  });
  card.appendChild(toolbar);

  card.appendChild(
    el("div", {
      class: "notice",
      text: "审计记录来自服务端审计存储；支持按事件类型、设备码与会话 ID 过滤查询。",
    }),
  );

  if (state.auditError) {
    card.appendChild(el("div", { class: "form-error", text: state.auditError }));
  }

  const rowsHost = el("div", {});
  state.auditRowsHost = rowsHost;
  card.appendChild(rowsHost);
  state.content.appendChild(card);

  paintAuditRows();
  void loadAudit();
}

function paintAuditRows(): void {
  if (!state.auditRowsHost) {
    return;
  }
  const host = state.auditRowsHost;
  clear(host);
  if (state.auditCountHost) {
    state.auditCountHost.textContent = `当前显示 ${state.audit.length} 条审计记录`;
  }
  if (state.audit.length === 0) {
    host.appendChild(el("div", { class: "empty", text: "没有匹配的审计事件。" }));
    return;
  }
  const table = el("table", { class: "table" });
  const thead = el("thead", {});
  const headRow = el("tr", {});
  for (const label of ["时间", "事件", "设备码", "会话 ID", "详情"]) {
    headRow.appendChild(el("th", { text: label }));
  }
  thead.appendChild(headRow);
  table.appendChild(thead);
  const tbody = el("tbody", {});
  for (const event of state.audit) {
    tbody.appendChild(auditRow(event));
  }
  table.appendChild(tbody);
  host.appendChild(table);
}

function auditRow(event: AuditEvent): HTMLTableRowElement {
  const row = el("tr", {});
  row.appendChild(el("td", { class: "audit-meta mono", text: formatTime(event.occurredAtUtc) }));
  row.appendChild(el("td", { class: "kind", text: event.kind }));
  row.appendChild(el("td", { class: "mono", text: event.deviceCode ?? "—" }));
  row.appendChild(el("td", { class: "mono tiny", text: event.sessionId ?? "—" }));
  row.appendChild(el("td", { text: event.detail ?? "—" }));
  return row;
}

async function loadAudit(): Promise<void> {
  try {
    const params = new URLSearchParams({ limit: "200" });
    if (state.filterKind.trim()) {
      params.set("kind", state.filterKind.trim());
    }
    if (state.filterDevice.trim()) {
      params.set("device", state.filterDevice.trim());
    }
    if (state.filterSession.trim()) {
      params.set("session", state.filterSession.trim());
    }
    const result = await api<AuditResponse>(`./api/audit?${params.toString()}`);
    state.audit = result.events;
    state.auditError = null;
  } catch (error) {
    state.auditError = errorMessage(error);
  }
  if (state.auditError && state.auditRowsHost) {
    clear(state.auditRowsHost);
    state.auditRowsHost.appendChild(el("div", { class: "form-error", text: state.auditError }));
    return;
  }
  paintAuditRows();
}

/* ------------------------------------------------------------------ server logs (live) */

function renderLogsPage(): void {
  if (!state.content) {
    return;
  }
  const card = el("section", { class: "card" });
  const head = el("div", { class: "card-head" });
  const titles = el("div", {});
  titles.appendChild(el("h2", { class: "card-title", text: "服务器日志" }));
  const count = el("p", { class: "card-sub", text: "正在读取服务端日志文件…" });
  state.logsCountHost = count;
  titles.appendChild(count);
  head.appendChild(titles);

  const actions = el("div", { class: "card-actions" });
  state.logsLiveHost = el("span", { class: "badge" });
  actions.appendChild(state.logsLiveHost);
  state.logsPauseButton = el("button", {
    class: "btn btn-sm",
    attrs: { type: "button" },
    on: { click: () => void toggleLogPause() },
  });
  actions.appendChild(state.logsPauseButton);
  const refresh = el("button", {
    class: "btn btn-sm",
    attrs: { type: "button" },
    on: { click: () => void loadServerLogs() },
  });
  refresh.appendChild(icon("refresh", 14));
  append(refresh, "刷新");
  actions.appendChild(refresh);
  head.appendChild(actions);
  card.appendChild(head);

  card.appendChild(
    el("div", {
      class: "notice",
      text: "读取服务端日志文件（data/server.log，不是审计记录）。新日志写入后通过 WebSocket 实时推送；暂停会关闭连接，恢复后自动补拉最新日志；落后过多时页面会自动刷新。",
    }),
  );

  state.logsErrorHost = el("div", {});
  card.appendChild(state.logsErrorHost);

  const viewer = el("div", { class: "log-view", attrs: { role: "log", "aria-live": "polite" } });
  state.logsHost = viewer;
  card.appendChild(viewer);
  state.content.appendChild(card);

  paintLogsLive();
  paintLogsRows();
  void (async () => {
    await loadServerLogs();
    if (state.route === "logs" && !state.logsPaused) {
      connectLogs();
    }
  })();
}

function paintLogsLive(): void {
  if (state.logsLiveHost) {
    clear(state.logsLiveHost);
    const dot = el("span", {
      class: `live-dot ${state.logsLive === "live" ? "live" : state.logsLive}`,
    });
    state.logsLiveHost.appendChild(dot);
    const label =
      state.logsLive === "live"
        ? "实时推送中"
        : state.logsLive === "paused"
          ? "推送已暂停"
          : state.logsLive === "error"
            ? "推送异常"
            : "连接中…";
    append(state.logsLiveHost, label);
    state.logsLiveHost.className =
      `badge ${state.logsLive === "live" ? "badge-success" : state.logsLive === "error" ? "badge-danger" : ""}`.trim();
  }
  if (state.logsPauseButton) {
    state.logsPauseButton.textContent = state.logsPaused ? "恢复推送" : "暂停推送";
  }
}

function paintLogsError(): void {
  if (!state.logsErrorHost) {
    return;
  }
  clear(state.logsErrorHost);
  if (state.logsError) {
    state.logsErrorHost.appendChild(el("div", { class: "form-error", text: state.logsError }));
  }
}

function logLineNode(line: string): HTMLElement {
  return el("div", { class: "log-line", text: line });
}

function paintLogsRows(): void {
  if (!state.logsHost) {
    return;
  }
  const host = state.logsHost;
  clear(host);
  if (state.logsCountHost) {
    state.logsCountHost.textContent = state.logs.length > 0
      ? `当前显示 ${state.logs.length} 行 · 日志文件`
      : "日志文件为空";
  }
  if (state.logs.length === 0) {
    host.appendChild(el("div", { class: "empty log-empty", text: "日志文件为空。" }));
    return;
  }
  for (const line of state.logs) {
    host.appendChild(logLineNode(line));
  }
  host.scrollTop = host.scrollHeight;
}

function appendLogLines(lines: string[]): void {
  if (!state.logsHost || lines.length === 0) {
    return;
  }
  const host = state.logsHost;
  const empty = host.querySelector(".log-empty");
  if (empty) {
    paintLogsRows();
    return;
  }
  for (const line of lines) {
    state.logs.push(line);
    host.appendChild(logLineNode(line));
  }
  while (state.logs.length > 600 && host.firstElementChild) {
    state.logs.shift();
    host.removeChild(host.firstElementChild);
  }
  if (state.logsCountHost) {
    state.logsCountHost.textContent = `当前显示 ${state.logs.length} 行 · 实时追加`;
  }
  host.scrollTop = host.scrollHeight;
}

async function loadServerLogs(): Promise<void> {
  try {
    const result = await api<ServerLogResponse>("./api/server-logs?limit=200");
    state.logs = result.lines;
    state.logsError = null;
  } catch (error) {
    state.logsError = errorMessage(error);
  }
  paintLogsError();
  paintLogsRows();
}

function closeLogSocket(): void {
  if (state.logsReconnectTimer !== null) {
    window.clearTimeout(state.logsReconnectTimer);
    state.logsReconnectTimer = null;
  }
  const ws = state.logsWs;
  state.logsWs = null;
  if (ws) {
    ws.onopen = null;
    ws.onmessage = null;
    ws.onerror = null;
    ws.onclose = null;
    try {
      ws.close();
    } catch {
      // Ignore close errors.
    }
  }
}

function connectLogs(): void {
  if (state.route !== "logs" || state.logsPaused) {
    return;
  }
  closeLogSocket();
  const url = new URL("./api/server-logs/ws", window.location.href);
  url.protocol = window.location.protocol === "https:" ? "wss:" : "ws:";
  let ws: WebSocket;
  try {
    ws = new WebSocket(url);
  } catch {
    state.logsLive = "error";
    paintLogsLive();
    return;
  }
  state.logsWs = ws;
  state.logsLive = "connecting";
  paintLogsLive();

  ws.onopen = () => {
    if (state.logsWs !== ws) {
      return;
    }
    state.logsLive = "live";
    paintLogsLive();
  };

  ws.onmessage = (event) => {
    if (state.logsWs !== ws) {
      return;
    }
    let message: { type?: string; line?: string };
    try {
      message = JSON.parse(String(event.data)) as { type?: string; line?: string };
    } catch {
      return;
    }
    if (message.type === "ready") {
      state.logsLive = "live";
      paintLogsLive();
      return;
    }
    if (message.type === "log" && typeof message.line === "string") {
      handleLiveLog(message.line);
    }
  };

  ws.onerror = () => {
    if (state.logsWs === ws) {
      state.logsLive = "error";
      paintLogsLive();
    }
  };

  ws.onclose = () => {
    if (state.logsWs !== ws) {
      return;
    }
    state.logsWs = null;
    if (state.route !== "logs" || state.logsPaused) {
      return;
    }
    state.logsLive = "connecting";
    paintLogsLive();
    state.logsReconnectTimer = window.setTimeout(() => {
      if (state.route === "logs" && !state.logsPaused && !state.logsWs) {
        void (async () => {
          await loadServerLogs();
          connectLogs();
        })();
      }
    }, 1500);
  };
}

function handleLiveLog(line: string): void {
  state.logsPendingLines.push(line);
  const now = Date.now();
  state.logsEventTimestamps.push(now);
  while (state.logsEventTimestamps.length > 0 && now - (state.logsEventTimestamps[0] ?? now) > 1000) {
    state.logsEventTimestamps.shift();
  }
  const tooFarBehind =
    state.logsPendingLines.length > 120 ||
    state.logsEventTimestamps.length > 80 ||
    (document.hidden && state.logsPendingLines.length > 40) ||
    Boolean(state.logsWs && state.logsWs.bufferedAmount > 512 * 1024);
  if (tooFarBehind) {
    if (state.logsLiveHost) {
      state.logsLiveHost.textContent = "落后过多，正在刷新…";
    }
    window.location.reload();
    return;
  }
  if (!state.logsFlushing) {
    state.logsFlushing = true;
    window.setTimeout(() => {
      state.logsFlushing = false;
      if (state.logsPendingLines.length > 0) {
        const lines = state.logsPendingLines;
        state.logsPendingLines = [];
        if (state.route === "logs" && state.logsHost) {
          appendLogLines(lines);
        }
      }
    }, 40);
  }
}

async function toggleLogPause(): Promise<void> {
  if (state.logsPaused) {
    state.logsPaused = false;
    state.logsLive = "connecting";
    paintLogsLive();
    await loadServerLogs();
    connectLogs();
  } else {
    state.logsPaused = true;
    closeLogSocket();
    state.logsLive = "paused";
    paintLogsLive();
  }
}

/* ------------------------------------------------------------------ boot */

async function boot(): Promise<void> {
  window.addEventListener("hashchange", () => {
    renderRoute();
  });
  window.addEventListener("beforeunload", () => {
    closeLogSocket();
  });
  try {
    const session = await api<AdminSession>("./api/session");
    state.session = session;
    renderShell();
  } catch (error) {
    if (error instanceof AdminApiError && error.status === 401) {
      renderLogin();
    } else {
      renderLogin(errorMessage(error));
    }
  }
}

void boot();
