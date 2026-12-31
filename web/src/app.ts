import type {
  ActivityEntry,
  CertificateActionResult,
  CertificateExportResult,
  CertificateProbeResult,
  CertificateState,
  DeviceList,
  HostStatus,
  NyanDeskTransport,
  Port80Policy,
  RemoteSessionSnapshot,
  ServerHealth,
  ServerTlsActionResult,
  ServerTlsImportRequest,
  ServerTlsStatus,
  TransportStatus,
  TrustInstallResult,
} from "./types";
import { ApiError, type WebSession } from "./types";
import { uiVersion } from "./lib/version";
import { badge, icon, statusPill, toast } from "./ui/components";
import { append, clear, copyText, el } from "./ui/dom";
import { formatClock, formatDeviceCode } from "./lib/format";
import { renderHome } from "./pages/home";
import { renderDevices } from "./pages/devices";
import { renderAssist } from "./pages/assist";
import { renderSettings } from "./pages/settings";
import { renderAbout } from "./pages/about";
import { renderLogin } from "./pages/login";

export type RouteId = "home" | "devices" | "assist" | "settings" | "about";
export type SettingsTab = "connection" | "logs" | "diagnostics";

export interface RouteDef {
  id: RouteId;
  label: string;
  icon: string;
}

export const ROUTES: RouteDef[] = [
  { id: "home", label: "设备", icon: "monitor" },
  { id: "assist", label: "开始协助", icon: "assist" },
  { id: "devices", label: "设备列表", icon: "devices" },
  { id: "settings", label: "设置", icon: "settings" },
  { id: "about", label: "关于", icon: "info" },
];

export interface AppState {
  route: RouteId;
  settingsTab: SettingsTab;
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
  certificate: CertificateState | null;
  certificateError: string | null;
  certificateProbe: CertificateProbeResult | null;
  certificateNotice: { tone: "ok" | "err" | "info"; message: string } | null;
  certificateExport: CertificateExportResult | null;
  certificateTrust: TrustInstallResult | null;
  serverTls: ServerTlsStatus | null;
  serverTlsError: string | null;
  serverTlsLoading: boolean;
  serverTlsNotice: { tone: "ok" | "err"; message: string } | null;
  remoteSession: RemoteSessionSnapshot | null;
  activity: ActivityEntry[];
}

export { uiVersion };

export class App {
  readonly transport: NyanDeskTransport;
  readonly state: AppState;

  private view: HTMLElement | null = null;
  private topbarTitle: HTMLElement | null = null;
  private topbarBadges: HTMLElement | null = null;
  private sidebarDevice: HTMLElement | null = null;
  private sidebarDeviceDot: HTMLElement | null = null;
  private sidebarDeviceName: HTMLElement | null = null;
  private sidebarDeviceMeta: HTMLElement | null = null;
  private navItems = new Map<RouteId, HTMLButtonElement>();
  private countdownTimer: number | null = null;
  private pageCleanup: (() => void) | null = null;

  constructor(transport: NyanDeskTransport) {
    this.transport = transport;
    this.state = {
      route: readRoute(),
      settingsTab: "connection",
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
      certificate: null,
      certificateError: null,
      certificateProbe: null,
      certificateNotice: null,
      certificateExport: null,
      certificateTrust: null,
      serverTls: null,
      serverTlsError: null,
      serverTlsLoading: false,
      serverTlsNotice: null,
      remoteSession: null,
      activity: [],
    };

    this.transport.subscribeRemoteSession?.((state) => {
      this.state.remoteSession = state;
      if (this.state.sessionChecked && !this.isHost) {
        this.render();
      }
    });
  }

  get isHost(): boolean {
    return this.transport.kind === "host";
  }

  registerPageCleanup(cleanup: () => void): void {
    this.pageCleanup = cleanup;
  }

  async bootstrap(): Promise<void> {
    if (this.isHost) {
      this.record("info", "已连接本地宿主桥接。");
      await this.refreshHost(true);
      await this.refreshCertificate(true);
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
          await this.refreshServerTls(true);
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

  async refreshCertificate(silent = true): Promise<void> {
    if (!this.isHost || !this.transport.getCertificateState) {
      return;
    }
    try {
      this.state.certificate = await this.transport.getCertificateState();
      this.state.certificateError = null;
    } catch (error) {
      this.state.certificateError = describeError(error);
      if (!silent) {
        this.record("err", this.state.certificateError);
      }
    } finally {
      this.render();
    }
  }

  async generateCertificate(hostname?: string): Promise<CertificateActionResult> {
    if (!this.transport.generateCertificate) {
      throw new Error("当前部署不支持证书生成。");
    }
    const result = await this.transport.generateCertificate(hostname);
    this.state.certificate = result.state;
    this.state.certificateNotice = { tone: "ok", message: result.message };
    this.record("ok", result.message);
    this.render();
    return result;
  }

  async importCertificate(
    fileName: string,
    contentBase64: string,
    password?: string,
  ): Promise<CertificateActionResult> {
    if (!this.transport.importCertificate) {
      throw new Error("当前部署不支持证书导入。");
    }
    const result = await this.transport.importCertificate({ fileName, contentBase64, password });
    this.state.certificate = result.state;
    this.state.certificateProbe = null;
    this.state.certificateNotice = { tone: "ok", message: result.message };
    this.record("ok", result.message);
    this.render();
    return result;
  }

  async exportCertificate(): Promise<CertificateExportResult> {
    if (!this.transport.exportCertificate) {
      throw new Error("当前部署不支持证书导出。");
    }
    const result = await this.transport.exportCertificate();
    this.state.certificateExport = result;
    this.record("info", `CA 已导出：${result.path}`);
    this.render();
    return result;
  }

  async probeCertificate(serverUrl: string): Promise<CertificateProbeResult> {
    if (!this.transport.probeCertificate) {
      throw new Error("当前部署不支持证书探测。");
    }
    const result = await this.transport.probeCertificate(serverUrl);
    this.state.certificateProbe = result;
    this.record(
      result.reachable ? "ok" : "warn",
      result.reachable
        ? `TLS 校验通过（服务器证书 ${result.serverCertificate?.serverFingerprint.slice(0, 16) ?? "—"}…）。`
        : `TLS 校验失败：${result.error ?? "未知原因"}`,
    );
    this.render();
    return result;
  }

  async installSystemTrust(): Promise<TrustInstallResult> {
    if (!this.transport.installSystemTrust) {
      throw new Error("当前部署不支持安装系统信任根。");
    }
    const result = await this.transport.installSystemTrust();
    this.state.certificateTrust = result;
    this.record(
      result.installed ? "ok" : "warn",
      result.message ?? (result.installed ? "已安装系统信任根。" : "系统信任根安装未完成。"),
    );
    this.render();
    return result;
  }

  setCertificateNotice(tone: "ok" | "err" | "info", message: string): void {
    this.state.certificateNotice = { tone, message };
    this.record(tone === "err" ? "err" : "info", message);
    this.render();
  }

  async refreshServerTls(silent = true): Promise<void> {
    if (this.isHost || !this.transport.getServerTls || this.state.serverTlsLoading) {
      return;
    }
    this.state.serverTlsLoading = true;
    try {
      this.state.serverTls = await this.transport.getServerTls();
      this.state.serverTlsError = null;
    } catch (error) {
      this.state.serverTlsError = describeError(error);
      if (!silent) {
        this.record("err", this.state.serverTlsError);
      }
    } finally {
      this.state.serverTlsLoading = false;
      this.render();
    }
  }

  async importServerCertificate(request: ServerTlsImportRequest): Promise<ServerTlsActionResult> {
    if (!this.transport.importServerCertificate) {
      throw new Error("当前部署不支持导入服务器证书。");
    }
    const result = await this.transport.importServerCertificate(request);
    this.state.serverTls = result.status;
    this.state.serverTlsError = null;
    this.state.serverTlsNotice = { tone: "ok", message: result.message };
    this.record("ok", result.message);
    this.render();
    return result;
  }

  async setServerCertificateMode(mode: "self_signed"): Promise<ServerTlsActionResult> {
    if (!this.transport.setServerCertificateMode) {
      throw new Error("当前部署不支持切换服务器证书。");
    }
    const result = await this.transport.setServerCertificateMode(mode);
    this.state.serverTls = result.status;
    this.state.serverTlsError = null;
    this.state.serverTlsNotice = { tone: "ok", message: result.message };
    this.record("ok", result.message);
    this.render();
    return result;
  }

  async setPort80Policy(policy: Port80Policy): Promise<ServerTlsStatus> {
    if (!this.transport.setPort80Policy) {
      throw new Error("当前部署不支持设置 80 端口策略。");
    }
    const status = await this.transport.setPort80Policy(policy);
    this.state.serverTls = status;
    this.state.serverTlsError = null;
    this.state.serverTlsNotice = {
      tone: "ok",
      message: `80 端口策略已设为「${policy === "off" ? "关闭" : "只跳转"}」。`,
    };
    this.record("info", this.state.serverTlsNotice.message);
    this.render();
    return status;
  }

  setServerTlsNotice(tone: "ok" | "err", message: string): void {
    this.state.serverTlsNotice = { tone, message };
    this.record(tone === "err" ? "err" : "info", message);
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
    await this.refreshServerTls(true);
    this.navigate("home", true);
  }

  async webLogout(): Promise<void> {
    if (this.isHost) {
      return;
    }
    try {
      await this.transport.hangupRemoteSession?.().catch(() => {});
      const status = await this.transport.logout();
      this.applyTransportStatus(status);
    } finally {
      this.state.session = null;
      this.state.devices = null;
      this.state.health = null;
      this.state.remoteSession = null;
      this.state.serverTls = null;
      this.state.serverTlsError = null;
      this.state.serverTlsNotice = null;
      this.record("info", "已退出 Web 远程会话。");
      this.render();
    }
  }

  async startRemoteSession(hostDeviceCode: string, permission = "control"): Promise<void> {
    if (this.isHost || !this.transport.startRemoteSession) {
      return;
    }
    this.state.remoteSession = this.transport.getRemoteSession?.() ?? null;
    await this.transport.startRemoteSession(hostDeviceCode, permission);
    this.record("info", `已向设备 ${formatDeviceCode(hostDeviceCode)} 发起会话请求。`);
  }

  async hangupRemoteSession(reason = "已挂断"): Promise<void> {
    if (this.isHost || !this.transport.hangupRemoteSession) {
      return;
    }
    await this.transport.hangupRemoteSession(reason);
    this.record("info", "已结束远程会话。");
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

  setSettingsTab(tab: SettingsTab): void {
    this.state.settingsTab = tab;
    this.render();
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
        capture: status.capture ?? emptyCaptureStatus(),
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
      this.runCleanup();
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

  private runCleanup(): void {
    if (this.pageCleanup) {
      this.pageCleanup();
      this.pageCleanup = null;
    }
  }

  private renderBoot(): void {
    const root = document.getElementById("app");
    if (!root) {
      return;
    }
    clear(root);
    const screen = el("div", { class: "boot-screen" });
    screen.appendChild(el("div", { class: "boot-mark" }));
    screen.appendChild(el("p", { text: "正在加载…" }));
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
    mark.appendChild(icon("logo", 21));
    brand.appendChild(mark);
    const brandText = el("div", {});
    brandText.appendChild(el("div", { class: "brand-title", text: "NyanDesk" }));
    brandText.appendChild(el("div", { class: "brand-sub", text: "喵桌控制台" }));
    brand.appendChild(brandText);
    sidebar.appendChild(brand);

    const deviceSection = el("div", { class: "sidebar-section" });
    deviceSection.appendChild(el("div", { class: "sidebar-label", text: "本机设备" }));
    this.sidebarDevice = el("button", {
      class: "device-tile",
      attrs: { type: "button" },
      on: { click: () => this.navigate("home") },
    });
    const deviceIcon = el("span", { class: "device-tile-icon" });
    deviceIcon.appendChild(icon("monitor", 17));
    this.sidebarDevice.appendChild(deviceIcon);
    const deviceText = el("span", { class: "device-tile-text" });
    const deviceNameRow = el("span", { class: "device-tile-name-row" });
    this.sidebarDeviceDot = el("span", { class: "device-tile-dot" });
    this.sidebarDeviceName = el("span", { class: "device-tile-name", text: "读取中…" });
    append(deviceNameRow, this.sidebarDeviceDot, this.sidebarDeviceName);
    this.sidebarDeviceMeta = el("span", { class: "device-tile-meta", text: "—" });
    append(deviceText, deviceNameRow, this.sidebarDeviceMeta);
    this.sidebarDevice.appendChild(deviceText);
    deviceSection.appendChild(this.sidebarDevice);
    sidebar.appendChild(deviceSection);

    const navSection = el("div", { class: "sidebar-section" });
    navSection.appendChild(el("div", { class: "sidebar-label", text: "远程协助" }));
    const nav = el("nav", { class: "nav", attrs: { "aria-label": "主导航" } });
    for (const route of ROUTES.filter((item) => item.id === "assist" || item.id === "devices")) {
      nav.appendChild(this.buildNavItem(route));
    }
    navSection.appendChild(nav);
    sidebar.appendChild(navSection);

    const bottomNav = el("div", { class: "sidebar-bottom" });
    for (const route of ROUTES.filter((item) => item.id === "about" || item.id === "settings")) {
      bottomNav.appendChild(this.buildNavItem(route));
    }

    const foot = el("div", { class: "sidebar-foot" });
    const versionLine = el("div", { class: "meta-line" });
    versionLine.appendChild(el("span", { text: "界面版本" }));
    versionLine.appendChild(el("strong", { class: "mono", text: uiVersion() }));
    foot.appendChild(versionLine);
    foot.appendChild(
      badge(this.isHost ? "WebView · 本地" : "Web · 远程", this.isHost ? "accent" : "success"),
    );
    append(bottomNav, foot);
    sidebar.appendChild(bottomNav);

    const main = el("div", { class: "main" });
    const topbar = el("header", { class: "topbar" });
    const titleRow = el("div", { class: "topbar-title-row" });
    this.topbarBadges = el("div", { class: "topbar-badge" });
    this.topbarTitle = el("h1", { text: "" });
    append(titleRow, this.topbarBadges, this.topbarTitle);
    topbar.appendChild(titleRow);
    main.appendChild(topbar);

    const content = el("div", { class: "content" });
    this.view = el("div", { class: "content-inner" });
    content.appendChild(this.view);
    main.appendChild(content);

    append(shell, sidebar, main);
    root.appendChild(shell);
  }

  private buildNavItem(route: RouteDef): HTMLButtonElement {
    const item = el("button", {
      class: "nav-item",
      attrs: { type: "button" },
      on: { click: () => this.navigate(route.id) },
    });
    item.appendChild(icon(route.icon, 16));
    append(item, route.label);
    this.navItems.set(route.id, item);
    return item;
  }

  private renderTopbar(): void {
    const route = ROUTES.find((item) => item.id === this.state.route) ?? ROUTES[0]!;
    const deviceTitle = this.deviceDisplayName();
    const title = this.state.route === "home" ? deviceTitle : route.label;
    document.title = `${title} · NyanDesk 喵桌`;
    if (this.topbarTitle) {
      this.topbarTitle.textContent = title;
    }

    const badges = this.topbarBadges;
    if (!badges) {
      return;
    }
    clear(badges);
    if (this.isHost) {
      const host = this.state.hostStatus;
      const connected = host?.service.connected === true;
      badges.appendChild(
        statusPill(connected ? "ok" : host ? "bad" : "idle", connected ? "在线" : host ? "离线" : "读取中"),
      );
      if (host?.app.debug) {
        badges.appendChild(badge("DEBUG", "warning"));
      }
      this.updateSidebarDevice(
        host?.app.hostName || host?.service.identity?.deviceCodeDisplay || "本机设备",
        host?.service.identity?.deviceCodeDisplay ?? (connected ? "本地宿主" : "未连接"),
        connected,
      );
    } else {
      const online = Boolean(this.state.session);
      badges.appendChild(statusPill(online ? "ok" : "idle", online ? "在线" : "离线"));
      if (this.state.session) {
        badges.appendChild(
          el("span", {
            class: "badge badge-accent mono",
            attrs: { "data-countdown": this.state.session.expiresAtUtc },
            text: "会话 --:--:--",
          }),
        );
      }
      const remoteSession = this.state.remoteSession;
      if (remoteSession && remoteSession.phase !== "idle") {
        const tone =
          remoteSession.phase === "connected"
            ? "success"
            : remoteSession.phase === "failed"
              ? "danger"
              : remoteSession.phase === "waiting" || remoteSession.phase === "connecting"
                ? "warning"
                : "neutral";
        badges.appendChild(badge(remoteSessionPhaseLabel(remoteSession.phase), tone));
      }
      const device = this.currentRemoteDevice();
      this.updateSidebarDevice(
        this.state.session?.deviceName ?? "Web 控制台",
        device?.deviceCodeDisplay ?? "远程会话",
        online,
      );
    }

    if (this.sidebarDevice) {
      this.sidebarDevice.classList.toggle("active", this.state.route === "home");
    }
  }

  private deviceDisplayName(): string {
    if (this.isHost) {
      return (
        this.state.hostStatus?.app.hostName ||
        this.state.hostStatus?.service.identity?.deviceCodeDisplay ||
        "本机设备"
      );
    }
    return this.state.session?.deviceName || "Web 控制台";
  }

  private currentRemoteDevice() {
    const name = this.state.session?.deviceName;
    if (!name || !this.state.devices) {
      return null;
    }
    return this.state.devices.devices.find((device) => device.deviceName === name) ?? null;
  }

  private updateSidebarDevice(name: string, meta: string, online: boolean): void {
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
    this.runCleanup();
    clear(this.view);
    const page =
      this.state.route === "devices"
        ? renderDevices(this)
        : this.state.route === "assist"
          ? renderAssist(this)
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
        node.textContent = node.classList.contains("badge") ? `会话 ${text}` : text;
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

export function remoteSessionPhaseLabel(phase: RemoteSessionSnapshot["phase"]): string {
  switch (phase) {
    case "signaling":
      return "连接信令";
    case "waiting":
      return "等待对方";
    case "connecting":
      return "连接中";
    case "connected":
      return "已连接";
    case "disconnected":
      return "已断开";
    case "failed":
      return "失败";
    default:
      return "空闲";
  }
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

function emptyCaptureStatus(): HostStatus["capture"] {
  return {
    state: "no_frames",
    label: "无可用画面",
    reasonText: "尚未读取画面源状态。",
    sources: [],
    physicalDisplayCount: 0,
    displays: [],
    input: {
      available: false,
      label: "输入不可用",
      backends: [],
      windowsVerificationPending: true,
    },
    drivers: {
      bundledInInstaller: false,
      requiresUserInstall: true,
      licensePolicy: "",
      adapters: [],
    },
    windowsVerificationPending: true,
  };
}
