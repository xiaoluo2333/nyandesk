import type {
  ActivityEntry,
  DeviceList,
  HostStatus,
  NyanDeskTransport,
  ServerHealth,
  TransportStatus,
} from "./types";
import { ApiError, type WebSession } from "./types";
import { uiVersion } from "./lib/version";
import { badge, button, iconButton, statusPill, toast } from "./ui/components";
import { append, clear, copyText, el } from "./ui/dom";
import { icon } from "./ui/components";
import { formatClock } from "./lib/format";
import { renderHome } from "./pages/home";
import { renderDevices } from "./pages/devices";
import { renderSettings } from "./pages/settings";
import { renderAbout } from "./pages/about";
import { renderLogin } from "./pages/login";

export type RouteId = "home" | "devices" | "settings" | "about";

export interface RouteDef {
  id: RouteId;
  label: string;
  icon: string;
  title: string;
  subtitle: string;
}

export const ROUTES: RouteDef[] = [
  {
    id: "home",
    label: "首页",
    icon: "home",
    title: "首页",
    subtitle: "设备身份、服务器登录与会话入口",
  },
  {
    id: "devices",
    label: "设备",
    icon: "devices",
    title: "设备",
    subtitle: "本机身份与已注册设备",
  },
  {
    id: "settings",
    label: "设置",
    icon: "settings",
    title: "设置",
    subtitle: "服务器、外观、安全与 Web 远程界面",
  },
  {
    id: "about",
    label: "关于",
    icon: "info",
    title: "关于",
    subtitle: "版本、许可与技术栈",
  },
];

export interface AppState {
  route: RouteId;
  hostStatus: HostStatus | null;
  hostError: string | null;
  hostLoading: boolean;
  session: WebSession | null;
  sessionChecked: boolean;
  sessionError: string | null;
  devices: DeviceList | null;
  devicesError: string | null;
  health: ServerHealth | null;
  healthLoading: boolean;
  activity: ActivityEntry[];
}

export { uiVersion };

export class App {
  readonly transport: NyanDeskTransport;
  readonly state: AppState;

  private view: HTMLElement | null = null;
  private topbarBadge: HTMLElement | null = null;
  private topbarTitle: HTMLElement | null = null;
  private topbarSubtitle: HTMLElement | null = null;
  private topbarActions: HTMLElement | null = null;
  private sidebarDeviceDot: HTMLElement | null = null;
  private sidebarDeviceName: HTMLElement | null = null;
  private sidebarDeviceMeta: HTMLElement | null = null;
  private navItems = new Map<RouteId, HTMLButtonElement>();
  private countdownTimer: number | null = null;

  constructor(transport: NyanDeskTransport) {
    this.transport = transport;
    this.state = {
      route: readRoute(),
      hostStatus: null,
      hostError: null,
      hostLoading: false,
      session: null,
      sessionChecked: false,
      sessionError: null,
      devices: null,
      devicesError: null,
      health: null,
      healthLoading: false,
      activity: [],
    };
  }

  get isHost(): boolean {
    return this.transport.kind === "host";
  }

  async bootstrap(): Promise<void> {
    if (this.isHost) {
      this.record("info", "已连接本地宿主桥接。");
      await this.refreshHost(true);
      const login = this.state.hostStatus?.login;
      if (login?.loggedIn && login.serverUrl) {
        await this.checkHealth(login.serverUrl);
      }
    } else {
      try {
        const status = await this.transport.getStatus();
        this.applyTransportStatus(status);
        this.state.sessionChecked = true;
        if (status.session) {
          this.record("ok", `Web 远程会话已恢复（${status.session.deviceName}）。`);
          await this.refreshDevices(true);
        }
      } catch (error) {
        this.state.sessionChecked = true;
        this.state.sessionError = describeError(error);
        this.record("err", this.state.sessionError);
      }
    }
    this.render();
  }

  async refreshHost(silent = false): Promise<void> {
    if (!this.isHost) {
      return;
    }
    this.state.hostLoading = true;
    try {
      const status = await this.transport.getStatus();
      this.applyTransportStatus(status);
      this.state.hostError = null;
      if (!silent) {
        this.record("ok", "已刷新本地服务状态。");
      }
    } catch (error) {
      this.state.hostError = describeError(error);
      this.record("err", this.state.hostError);
    } finally {
      this.state.hostLoading = false;
      this.render();
    }
  }

  async checkHealth(url: string): Promise<ServerHealth | null> {
    this.state.healthLoading = true;
    this.render();
    try {
      const health = await this.transport.checkHealth(url);
      this.state.health = health;
      this.record(
        health.reachable ? "ok" : "warn",
        health.reachable
          ? `服务器可达：${health.product ?? "NyanDesk"} ${health.version ?? ""}`.trim()
          : `服务器不可达：${health.error ?? "未知原因"}`,
      );
      return health;
    } catch (error) {
      const message = describeError(error);
      this.state.health = { url, reachable: false, error: message };
      this.record("err", message);
      return this.state.health;
    } finally {
      this.state.healthLoading = false;
      this.render();
    }
  }

  async hostLogin(url: string, serverKey: string): Promise<void> {
    if (!this.isHost) {
      return;
    }
    const status = await this.transport.login({ serverUrl: url, serverKey });
    this.applyTransportStatus(status);
    this.record("ok", `服务器密钥登录已保存（${status.login.keyMasked ?? "掩码不可用"}）。`);
    await this.checkHealth(url);
  }

  async hostLogout(): Promise<void> {
    if (!this.isHost) {
      return;
    }
    const status = await this.transport.logout();
    this.applyTransportStatus(status);
    this.record("info", "已退出服务器登录。");
    this.render();
  }

  async webLogin(deviceName: string, serverKey: string): Promise<void> {
    if (this.isHost) {
      return;
    }
    const status = await this.transport.login({ deviceName, serverKey });
    this.applyTransportStatus(status);
    this.state.sessionChecked = true;
    if (status.session) {
      this.record("ok", `Web 远程会话已建立（${status.session.deviceName}）。`);
    }
    await this.refreshDevices(true);
    if (!status.health) {
      await this.refreshHealth(true);
    }
    this.navigate("home", true);
  }

  async webLogout(): Promise<void> {
    if (this.isHost) {
      return;
    }
    try {
      const status = await this.transport.logout();
      this.applyTransportStatus(status);
    } finally {
      this.state.session = null;
      this.state.devices = null;
      this.state.health = null;
      this.record("info", "已退出 Web 远程会话。");
      this.render();
    }
  }

  async refreshDevices(silent = false): Promise<void> {
    if (this.isHost || !this.state.session) {
      return;
    }
    try {
      const devices = await this.transport.getDevices();
      this.state.devices = devices;
      this.state.devicesError = null;
      if (!silent) {
        this.record("ok", `设备列表已刷新（${devices.count} 台）。`);
      }
    } catch (error) {
      this.state.devicesError = describeError(error);
      this.record("err", this.state.devicesError);
    } finally {
      this.render();
    }
  }

  async refreshHealth(silent = false): Promise<void> {
    if (this.isHost || !this.state.session) {
      return;
    }
    try {
      this.state.health = await this.transport.checkHealth();
      if (!silent) {
        this.record("ok", "服务器健康检查通过。");
      }
    } catch (error) {
      this.state.health = { url: window.location.origin, reachable: false, error: describeError(error) };
      this.record("err", this.state.health.error ?? "服务器健康检查失败。");
    } finally {
      this.render();
    }
  }

  async openUrl(url: string): Promise<void> {
    await this.transport.openExternal(url);
  }

  async openWebRemote(url: string): Promise<void> {
    await this.openUrl(url);
    this.record("info", `已在系统浏览器打开 ${url}`);
  }

  async copy(value: string, label: string): Promise<void> {
    const ok = await copyText(value);
    toast(ok ? `${label}已复制` : `无法复制${label}`, ok ? "ok" : "err");
    this.record(ok ? "info" : "warn", ok ? `已复制${label}。` : `复制${label}失败。`);
  }

  record(level: ActivityEntry["level"], message: string): void {
    this.state.activity.unshift({ at: new Date(), level, message });
    this.state.activity = this.state.activity.slice(0, 40);
  }

  navigate(route: RouteId, updateHash = true): void {
    if (updateHash && readRoute() !== route) {
      window.location.hash = `#/${route}`;
      return;
    }
    this.state.route = route;
    this.render();
  }

  handleHashChange(): void {
    this.state.route = readRoute();
    this.render();
  }

  private applyTransportStatus(status: TransportStatus): void {
    if (this.isHost) {
      this.state.hostStatus = {
        app: status.app,
        service: status.service,
        login: status.login,
        health: status.health,
      };
    }
    this.state.session = status.session;
    if (status.health !== null) {
      this.state.health = status.health;
    }
  }

  render(): void {
    if (this.isHost) {
      if (!this.state.sessionChecked) {
        this.state.sessionChecked = true;
      }
    } else if (!this.state.sessionChecked) {
      this.renderBoot();
      return;
    } else if (!this.state.session) {
      this.renderLoginScreen();
      return;
    }

    if (!this.view) {
      this.buildShell();
    }
    this.renderPage();
    this.renderTopbar();
    this.syncNav();
    this.startCountdown();
  }

  private renderBoot(): void {
    const root = document.getElementById("app");
    if (!root) {
      return;
    }
    clear(root);
    const screen = el("div", { class: "boot-screen" });
    screen.appendChild(el("div", { class: "boot-mark" }));
    screen.appendChild(el("p", { text: "正在读取服务器会话…" }));
    root.appendChild(screen);
  }

  private renderLoginScreen(): void {
    const root = document.getElementById("app");
    if (!root) {
      return;
    }
    clear(root);
    root.appendChild(renderLogin(this));
  }

  private buildShell(): void {
    const root = document.getElementById("app");
    if (!root) {
      return;
    }
    clear(root);

    const shell = el("div", { class: "shell" });
    const sidebar = el("aside", { class: "sidebar" });

    const brand = el("div", { class: "brand" });
    const mark = el("div", { class: "brand-mark" });
    mark.appendChild(icon("logo", 22));
    brand.appendChild(mark);
    const brandText = el("div", {});
    brandText.appendChild(el("div", { class: "brand-title", text: "NyanDesk" }));
    brandText.appendChild(el("div", { class: "brand-sub", text: "喵桌控制台" }));
    brand.appendChild(brandText);
    sidebar.appendChild(brand);

    const deviceSection = el("div", { class: "sidebar-section" });
    deviceSection.appendChild(el("div", { class: "sidebar-label", text: "当前设备" }));
    const devicePill = el("div", { class: "sidebar-device" });
    this.sidebarDeviceDot = el("span", { class: "sidebar-device-dot" });
    devicePill.appendChild(this.sidebarDeviceDot);
    const deviceText = el("div", { class: "sidebar-device-text" });
    this.sidebarDeviceName = el("span", { class: "sidebar-device-name", text: "读取中…" });
    this.sidebarDeviceMeta = el("span", {
      class: "sidebar-device-meta",
      text: this.isHost ? "Linux · 本地宿主" : "浏览器 · 远程控制台",
    });
    deviceText.appendChild(this.sidebarDeviceName);
    deviceText.appendChild(this.sidebarDeviceMeta);
    devicePill.appendChild(deviceText);
    deviceSection.appendChild(devicePill);
    sidebar.appendChild(deviceSection);

    const navSection = el("div", { class: "sidebar-section" });
    navSection.appendChild(el("div", { class: "sidebar-label", text: "控制台" }));
    const nav = el("nav", { class: "nav", attrs: { "aria-label": "主导航" } });
    for (const route of ROUTES) {
      const item = el("button", {
        class: "nav-item",
        attrs: { type: "button" },
        on: { click: () => this.navigate(route.id) },
      });
      item.appendChild(icon(route.icon, 16));
      append(item, route.label);
      this.navItems.set(route.id, item);
      nav.appendChild(item);
    }
    navSection.appendChild(nav);
    sidebar.appendChild(navSection);

    const foot = el("div", { class: "sidebar-foot" });
    foot.appendChild(
      el(
        "div",
        { class: "meta-line" },
        el("span", { text: "运行模式" }),
        el("strong", { text: this.isHost ? "本机宿主" : "远端浏览器" }),
      ),
    );
    foot.appendChild(
      el(
        "div",
        { class: "meta-line" },
        el("span", { text: "界面版本" }),
        el("strong", { class: "mono", text: uiVersion() }),
      ),
    );
    const modeBadge = badge(this.isHost ? "WebView · 本地" : "Web · 远程", this.isHost ? "accent" : "success");
    foot.appendChild(modeBadge);
    sidebar.appendChild(foot);

    const main = el("div", { class: "main" });
    const topbar = el("header", { class: "topbar" });
    const titles = el("div", { class: "topbar-titles" });
    const titleRow = el("div", { class: "topbar-title-row" });
    this.topbarBadge = el("div", { class: "topbar-badge" });
    this.topbarTitle = el("h1", { text: "" });
    titleRow.appendChild(this.topbarBadge);
    titleRow.appendChild(this.topbarTitle);
    this.topbarSubtitle = el("p", { text: "" });
    titles.appendChild(titleRow);
    titles.appendChild(this.topbarSubtitle);
    topbar.appendChild(titles);
    this.topbarActions = el("div", { class: "topbar-actions" });
    topbar.appendChild(this.topbarActions);
    main.appendChild(topbar);

    const content = el("div", { class: "content" });
    this.view = el("div", { class: "content-inner" });
    content.appendChild(this.view);
    main.appendChild(content);

    shell.appendChild(sidebar);
    shell.appendChild(main);
    root.appendChild(shell);
  }

  private renderTopbar(): void {
    const route = ROUTES.find((item) => item.id === this.state.route) ?? ROUTES[0]!;
    document.title = `${route.title} · NyanDesk 喵桌`;
    if (this.topbarTitle) {
      this.topbarTitle.textContent = route.title;
    }
    if (this.topbarSubtitle) {
      this.topbarSubtitle.textContent = route.subtitle;
    }
    if (!this.topbarActions) {
      return;
    }
    clear(this.topbarActions);
    if (this.topbarBadge) {
      clear(this.topbarBadge);
    }

    const host = this.state.hostStatus;
    if (this.isHost) {
      const connected = host?.service.connected === true;
      this.topbarBadge?.appendChild(
        statusPill(connected ? "ok" : host ? "bad" : "idle", connected ? "在线" : host ? "离线" : "读取中"),
      );
      this.topbarActions.appendChild(
        button("刷新", {
          variant: "secondary",
          icon: "refresh",
          small: true,
          onClick: () => void this.refreshHost(),
        }),
      );
      this.updateSidebarDevice(
        host?.service.identity?.deviceCodeDisplay ?? (connected ? "本机设备" : "本地服务未连接"),
        connected,
        this.isHost ? "Linux · 本地宿主" : "浏览器 · 远程控制台",
      );
    } else {
      this.topbarBadge?.appendChild(
        statusPill(this.state.session ? "ok" : "idle", this.state.session ? "在线" : "离线"),
      );
      if (this.state.session) {
        const countdown = el("span", {
          class: "badge badge-accent mono",
          attrs: { "data-countdown": this.state.session.expiresAtUtc },
          text: "会话 --:--:--",
        });
        this.topbarActions.appendChild(countdown);
        this.topbarActions.appendChild(
          iconButton("logout", "退出 Web 会话", () => void this.webLogout()),
        );
      }
      this.topbarActions.appendChild(
        button("刷新", {
          variant: "secondary",
          icon: "refresh",
          small: true,
          onClick: () => {
            void this.refreshDevices();
            void this.refreshHealth();
          },
        }),
      );
      this.updateSidebarDevice(
        this.state.session?.deviceName ?? "Web 控制台",
        Boolean(this.state.session),
        "浏览器 · 远程控制台",
      );
    }
  }

  private updateSidebarDevice(name: string, online: boolean, meta: string): void {
    if (this.sidebarDeviceName) {
      this.sidebarDeviceName.textContent = name;
    }
    if (this.sidebarDeviceMeta) {
      this.sidebarDeviceMeta.textContent = meta;
    }
    if (this.sidebarDeviceDot) {
      this.sidebarDeviceDot.classList.toggle("offline", !online);
    }
  }

  private syncNav(): void {
    for (const [id, item] of this.navItems) {
      if (id === this.state.route) {
        item.setAttribute("aria-current", "page");
      } else {
        item.removeAttribute("aria-current");
      }
    }
  }

  private renderPage(): void {
    if (!this.view) {
      return;
    }
    clear(this.view);
    const page =
      this.state.route === "devices"
        ? renderDevices(this)
        : this.state.route === "settings"
          ? renderSettings(this)
          : this.state.route === "about"
            ? renderAbout(this)
            : renderHome(this);
    page.classList.add("view-enter");
    this.view.appendChild(page);
  }

  private startCountdown(): void {
    if (this.isHost || !this.state.session) {
      if (this.countdownTimer !== null) {
        window.clearInterval(this.countdownTimer);
        this.countdownTimer = null;
      }
      return;
    }
    if (this.countdownTimer !== null) {
      return;
    }
    const update = (): void => {
      const target = this.state.session?.expiresAtUtc;
      if (!target) {
        return;
      }
      const end = new Date(target).getTime();
      const remaining = Math.max(0, end - Date.now());
      const total = Math.floor(remaining / 1000);
      const text = `${String(Math.floor(total / 3600)).padStart(2, "0")}:${String(
        Math.floor((total % 3600) / 60),
      ).padStart(2, "0")}:${String(total % 60).padStart(2, "0")}`;
      for (const node of document.querySelectorAll<HTMLElement>("[data-countdown]")) {
        node.textContent = `会话 ${text}`;
      }
      if (remaining <= 0) {
        this.state.session = null;
        this.record("warn", "Web 远程会话已到期，请重新登录。");
        this.render();
      }
    };
    update();
    this.countdownTimer = window.setInterval(update, 1000);
  }
}

function readRoute(): RouteId {
  const raw = window.location.hash.replace(/^#\/?/, "").split("?")[0] ?? "";
  const found = ROUTES.find((route) => route.id === raw);
  return found?.id ?? "home";
}

export function describeError(error: unknown): string {
  if (error instanceof ApiError) {
    return error.message;
  }
  if (error instanceof Error) {
    return error.message;
  }
  return "发生未知错误。";
}

export function nowClock(): string {
  return formatClock(new Date());
}
