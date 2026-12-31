import type { App, SettingsTab } from "../app";
import { describeError, uiVersion } from "../app";
import {
  captureSourceStatusText,
  displayResolution,
  formatDisplaySize,
  inputBackendStatusText,
  primaryDisplay,
} from "../lib/capture";
import {
  arrayBufferToBase64,
  detectCertificateKind,
  formatFingerprint,
  formatSans,
  shortenFingerprint as shortenCertificateFingerprint,
} from "../lib/certificate";
import {
  buildWebRemoteUrl,
  describePlatform,
  formatCountdown,
  formatDateTime,
  shortenFingerprint,
} from "../lib/format";
import {
  CERTIFICATE_MODES,
  PORT80_POLICIES,
  certificateModeLabel,
  describeChainTrust,
  isPublicCertificateMode,
} from "../lib/tls";
import { validateServerKey, validateServerUrl } from "../lib/validation";
import type { ServerCertificateMode, ServerTlsStatus } from "../types";
import type { Child } from "../ui/types";
import {
  badge,
  button,
  card,
  formError,
  formOk,
  icon,
  iconButton,
  kv,
  statusPill,
  toast,
} from "../ui/components";
import { append, clear, el } from "../ui/dom";
import { createLogViewer } from "../ui/logViewer";

const TABS: ReadonlyArray<{ id: SettingsTab; label: string; icon: string }> = [
  { id: "connection", label: "连接", icon: "globe" },
  { id: "logs", label: "日志", icon: "terminal" },
  { id: "diagnostics", label: "诊断", icon: "info" },
];

export function renderSettings(app: App): HTMLElement {
  const wrap = el("div", { class: "stack settings-page" });
  const tabs = el("div", {
    class: "settings-tabs",
    attrs: { role: "tablist", "aria-label": "设置" },
  });
  for (const tab of TABS) {
    const active = app.state.settingsTab === tab.id;
    const tabButton = el("button", {
      class: `settings-tab${active ? " active" : ""}`,
      attrs: {
        type: "button",
        role: "tab",
        "aria-selected": active ? "true" : "false",
      },
      on: { click: () => app.setSettingsTab(tab.id) },
    });
    tabButton.appendChild(icon(tab.icon, 15));
    append(tabButton, tab.label);
    tabs.appendChild(tabButton);
  }
  wrap.appendChild(tabs);

  if (app.state.settingsTab === "logs") {
    wrap.appendChild(renderLogsTab(app));
  } else if (app.state.settingsTab === "diagnostics") {
    wrap.appendChild(renderDiagnosticsTab(app));
  } else {
    wrap.appendChild(app.isHost ? renderHostConnectionTab(app) : renderRemoteConnectionTab(app));
  }
  return wrap;
}

function renderLogsTab(app: App): HTMLElement {
  const container = card({
    title: "日志",
    badges: app.isHost && app.state.hostStatus?.app.debug ? [badge("DEBUG", "warning")] : [],
    className: "settings-card",
  });
  const viewer = createLogViewer({
    load: () => app.transport.getLogs(600),
  });
  app.registerPageCleanup(() => viewer.dispose());
  container.appendChild(viewer.element);
  return container;
}

/* ------------------------------------------------------------------ diagnostics */

function renderDiagnosticsTab(app: App): HTMLElement {
  const grid = el("div", { class: "settings-grid diagnostics-grid" });
  if (app.isHost) {
    const status = app.state.hostStatus;
    const serviceCard = card({
      title: "设备与服务",
      badges: [
        status?.service.connected
          ? badge("服务已连接", "success")
          : badge("服务未连接", status ? "danger" : "neutral"),
      ],
      className: "settings-card",
    });
    const rows: Array<[string, Child]> = [
      ["设备码", mono(status?.service.identity?.deviceCodeDisplay ?? "—")],
      [
        "连接状态",
        statusPill(
          status?.service.connected ? "ok" : status ? "bad" : "idle",
          status?.service.connected ? "已连接" : status ? "未连接" : "读取中",
        ),
      ],
      ["版本", mono(status?.app.version ?? uiVersion())],
      ["界面版本", mono(status?.app.uiVersion ?? uiVersion())],
      ["平台", describePlatform(status?.app.platform)],
      ["主机名", mono(status?.app.hostName ?? "—")],
      ["数据目录", mono(status?.app.dataDirectory ?? "—")],
      ["IPC 套接字", mono(status?.app.socketPath ?? "—")],
      ["Web 资源", mono(status?.app.webRoot ?? "—")],
      ["调试模式", status?.app.debug ? "开启" : "关闭"],
    ];
    if (status?.service.error) {
      serviceCard.appendChild(formError(status.service.error));
    }
    serviceCard.appendChild(kv(rows));
    grid.appendChild(serviceCard);
    grid.appendChild(buildCaptureCard(app));
    grid.appendChild(buildDiagnosticsServerCard(app));
  } else {
    const session = app.state.session;
    const device = app.state.devices?.devices.find((item) => item.deviceName === session?.deviceName);
    const sessionCard = card({
      title: "会话",
      badges: [session ? badge("已登录", "success") : badge("未登录", "neutral")],
      className: "settings-card",
    });
    sessionCard.appendChild(
      kv([
        ["设备名", mono(session?.deviceName ?? "—")],
        ["设备码", mono(device?.deviceCodeDisplay ?? "—")],
        [
          "剩余时间",
          el("span", {
            class: "mono",
            attrs: { "data-countdown": session?.expiresAtUtc ?? "" },
            text: formatCountdown(session?.expiresAtUtc),
          }),
        ],
        ["过期时间", formatDateTime(session?.expiresAtUtc)],
        ["版本", mono(app.state.health?.version ?? session?.serverVersion ?? "—")],
      ]),
    );
    grid.appendChild(sessionCard);
    grid.appendChild(buildDiagnosticsServerCard(app));
  }
  return grid;
}

function buildCaptureCard(app: App): HTMLElement {
  const capture = app.state.hostStatus?.capture;
  const pendingBadge = badge("待 Windows 验收", "warning");
  pendingBadge.title = "DXGI / Windows.Graphics.Capture / SendInput 与 Windows 驱动适配已实现，待在 Windows 环境验收。";
  if (!capture) {
    const loadingCard = card(
      { title: "采集与输入", badges: [pendingBadge], className: "settings-card capture-card" },
      el("div", { class: "cert-empty", text: "读取中…" }),
    );
    return loadingCard;
  }

  const tone =
    capture.state === "ready" ? "success" : capture.state === "headless_frames" ? "warning" : "danger";
  const container = card({
    title: "采集与输入",
    badges: [badge(capture.label, tone), pendingBadge],
    className: "settings-card capture-card",
  });

  const display = primaryDisplay(capture);
  const resolution = displayResolution(display);
  const rows: Array<[string, Child]> = [
    ["画面源", capture.selected?.label ?? "无"],
    ["显示器", `${capture.physicalDisplayCount} 台物理`],
    ["分辨率", resolution ? mono(formatDisplaySize(display)) : "未知"],
    [
      "输入注入",
      capture.input.available && capture.input.selected ? capture.input.selected.label : "不可用",
    ],
    [
      "内核驱动",
      capture.drivers.bundledInInstaller ? "已捆绑" : "未捆绑（可选，由用户自行安装）",
    ],
  ];
  if (capture.state !== "ready" && capture.reasonText) {
    rows.push(["原因", capture.reasonText]);
  }
  if (!capture.input.available && capture.input.reasonText) {
    rows.push(["输入原因", capture.input.reasonText]);
  }
  container.appendChild(kv(rows));

  container.appendChild(el("div", { class: "capture-group-label", text: "采集源" }));
  const sources = el("div", { class: "capture-source-list" });
  for (const source of capture.sources) {
    sources.appendChild(
      captureRow(
        source.label,
        source.available ? "可用" : "不可用",
        source.available ? "success" : "neutral",
        captureSourceStatusText(source),
        source.windowsVerificationPending,
      ),
    );
  }
  container.appendChild(sources);

  container.appendChild(el("div", { class: "capture-group-label", text: "输入后端" }));
  const backends = el("div", { class: "capture-source-list" });
  for (const backend of capture.input.backends) {
    backends.appendChild(
      captureRow(
        backend.label,
        backend.available ? "可用" : "不可用",
        backend.available ? "success" : "neutral",
        inputBackendStatusText(backend),
        backend.windowsVerificationPending,
      ),
    );
  }
  container.appendChild(backends);

  if (capture.drivers.adapters.length > 0) {
    container.appendChild(el("div", { class: "capture-group-label", text: "可选驱动适配" }));
    const adapters = el("div", { class: "capture-source-list" });
    for (const adapter of capture.drivers.adapters) {
      const available = adapter.state === "available";
      adapters.appendChild(
        captureRow(
          adapter.displayName,
          driverStateLabel(adapter.state),
          available ? "success" : "neutral",
          adapter.detail ?? adapter.licensePolicy,
          adapter.kind === "virtual_display" || adapter.kind === "virtual_input",
        ),
      );
    }
    container.appendChild(adapters);
  }

  return container;
}

function captureRow(
  name: string,
  stateLabel: string,
  tone: "success" | "neutral",
  detail: string,
  windowsPending: boolean,
): HTMLElement {
  const row = el("div", { class: "capture-source-row" });
  const head = el("div", { class: "capture-source-head" });
  head.appendChild(el("span", { class: "capture-source-name", text: name }));
  head.appendChild(badge(stateLabel, tone));
  if (windowsPending) {
    const pending = badge("待 Windows 验收", "warning");
    pending.title = "Windows 专属实现已编写，待在 Windows 环境验收。";
    head.appendChild(pending);
  }
  row.appendChild(head);
  if (detail) {
    row.appendChild(el("span", { class: "capture-source-detail", text: detail }));
  }
  return row;
}

function driverStateLabel(state: string): string {
  switch (state) {
    case "available":
      return "可用";
    case "unsupported_platform":
      return "平台不支持";
    case "detection_failed":
      return "检测失败";
    default:
      return "未安装";
  }
}

function buildDiagnosticsServerCard(app: App): HTMLElement {
  const health = app.state.health;
  const login = app.state.hostStatus?.login;
  const certificate = app.state.certificate;
  const cardNode = card({
    title: "服务器与 TLS",
    badges: [health?.reachable ? badge("可达", "success") : badge("不可达", "neutral")],
    className: "settings-card",
  });
  const rows: Array<[string, Child]> = [];
  if (app.isHost) {
    rows.push(["服务器地址", mono(login?.serverUrl ?? health?.url ?? "—")]);
  }
  if (health?.reachable) {
    rows.push(["产品", health.product ?? "NyanDesk"]);
    rows.push(["版本", mono(health.version ?? "—")]);
    rows.push(["协议", health.protocol ?? "nd/1"]);
    rows.push(["数据面", health.dataPlaneTransport ?? "websocket"]);
    rows.push([
      "QUIC",
      health.quicSupported ? "可用" : health.quicReason ?? "不可用",
    ]);
    rows.push(["服务器时间", formatDateTime(health.serverTimeUtc)]);
  } else if (health && !health.reachable) {
    cardNode.appendChild(formError(health.error ?? "服务器不可达。"));
  }
  if (app.isHost) {
    const fingerprint = certificate?.trustedAuthority?.sha256Fingerprint;
    rows.push([
      "信任 CA",
      fingerprint
        ? el("span", { class: "mono tiny", text: formatFingerprint(fingerprint) })
        : el("span", { class: "muted", text: "未导入" }),
    ]);
    rows.push(["信任库", mono(certificate?.trustStorePath ?? "—")]);
  }
  if (rows.length > 0) {
    cardNode.appendChild(kv(rows));
  } else {
    cardNode.appendChild(el("p", { class: "muted small empty-hint", text: "暂无服务器数据。" }));
  }
  return cardNode;
}

/* ------------------------------------------------------------------ host connection */

function renderHostConnectionTab(app: App): HTMLElement {
  const grid = el("div", { class: "settings-grid" });
  const left = el("div", { class: "stack settings-col" });
  left.appendChild(buildServerConnectionCard(app));
  left.appendChild(buildWebRemoteCard(app));
  const right = el("div", { class: "stack settings-col" });
  right.appendChild(buildCertificateCard(app));
  grid.append(left, right);
  return grid;
}

function buildServerConnectionCard(app: App): HTMLElement {
  const status = app.state.hostStatus;
  const login = status?.login;
  const health = app.state.health;

  const serverActions: HTMLElement[] = login?.loggedIn
    ? [
        button("退出登录", {
          variant: "ghost",
          small: true,
          icon: "logout",
          onClick: () => {
            void app.hostLogout().catch((error: unknown) => toast(describeError(error), "err"));
          },
        }),
      ]
    : [];
  const container = card({
    title: "服务器连接",
    badges: [login?.loggedIn ? badge("已登录", "success") : badge("未登录", "neutral")],
    actions: serverActions,
    className: "settings-card",
  });
  if (app.state.hostLoading) {
    container.classList.add("is-loading");
  }

  const form = el("form", { class: "form" });
  const urlInput = el("input", {
    class: "input mono",
    attrs: {
      type: "url",
      inputmode: "url",
      placeholder: "https://192.168.1.10:8443",
      autocomplete: "off",
      spellcheck: "false",
      value: login?.serverUrl ?? app.state.health?.url ?? "http://127.0.0.1:8787",
    },
  });
  urlInput.id = "host-server-url";
  const keyInput = el("input", {
    class: "input mono",
    attrs: {
      type: "password",
      placeholder: "114 位服务器密钥",
      autocomplete: "off",
      maxlength: "256",
      spellcheck: "false",
    },
  });
  keyInput.id = "host-server-key";

  const urlField = el("div", { class: "field" });
  urlField.appendChild(el("label", { text: "服务器地址", attrs: { for: "host-server-url" } }));
  urlField.appendChild(urlInput);
  const keyField = el("div", { class: "field" });
  keyField.appendChild(el("label", { text: "服务器密钥", attrs: { for: "host-server-key" } }));
  keyField.appendChild(keyInput);
  form.append(urlField, keyField);

  const errorSlot = el("div", { class: "stack" });
  const actions = el("div", { class: "row" });
  const loginButton = button(login?.loggedIn ? "更新登录" : "登录服务器", {
    variant: "primary",
    icon: "lock",
    type: "submit",
  });
  const checkButton = button("检测连接", { variant: "secondary", icon: "server" });
  append(actions, loginButton, checkButton);
  form.appendChild(actions);
  form.appendChild(errorSlot);

  form.addEventListener("submit", (event) => {
    event.preventDefault();
    clear(errorSlot);
    const urlCheck = validateServerUrl(urlInput.value);
    if (!urlCheck.ok) {
      errorSlot.appendChild(formError(urlCheck.message ?? "服务器地址无效。"));
      return;
    }
    const keyCheck = validateServerKey(keyInput.value);
    if (!keyCheck.ok) {
      errorSlot.appendChild(formError(keyCheck.message ?? "服务器密钥无效。"));
      return;
    }
    loginButton.disabled = true;
    void app
      .hostLogin(urlInput.value.trim(), keyInput.value)
      .then(() => {
        keyInput.value = "";
        toast("已保存。", "ok");
      })
      .catch((error: unknown) => {
        errorSlot.appendChild(formError(describeError(error)));
      })
      .finally(() => {
        loginButton.disabled = false;
      });
  });

  checkButton.addEventListener("click", () => {
    clear(errorSlot);
    const urlCheck = validateServerUrl(urlInput.value);
    if (!urlCheck.ok) {
      errorSlot.appendChild(formError(urlCheck.message ?? "服务器地址无效。"));
      return;
    }
    checkButton.disabled = true;
    void app
      .checkHealth(urlInput.value.trim())
      .finally(() => {
        checkButton.disabled = false;
      });
  });

  container.appendChild(form);

  const rows: Array<[string, Child]> = [];
  if (login?.loggedIn) {
    rows.push(["服务器地址", mono(login.serverUrl ?? "—")]);
    rows.push(["密钥掩码", mono(login.keyMasked ?? "—")]);
    rows.push(["密钥指纹", mono(shortenFingerprint(login.keyFingerprint))]);
    rows.push(["登录时间", formatDateTime(login.updatedAtUtc)]);
  }
  if (health) {
    if (health.reachable) {
      rows.push([
        "健康状态",
        statusPill("ok", `可达${health.version ? ` · ${health.version}` : ""}`),
      ]);
      rows.push(["协议", mono(health.protocol ?? "—")]);
      rows.push(["数据面", mono(health.dataPlaneTransport ?? "websocket")]);
      rows.push(["服务器时间", formatDateTime(health.serverTimeUtc)]);
    } else {
      container.appendChild(formError(health.error ?? "服务器不可达。"));
    }
  }
  if (rows.length > 0) {
    container.appendChild(el("hr", { class: "divider" }));
    container.appendChild(kv(rows));
  }
  return container;
}

function buildWebRemoteCard(app: App): HTMLElement {
  const login = app.state.hostStatus?.login;
  const initial = login?.serverUrl ?? app.state.health?.url ?? "http://127.0.0.1:8787";
  const container = card({ title: "Web 远程界面", className: "settings-card" });

  const input = el("input", {
    class: "input mono",
    attrs: {
      type: "url",
      placeholder: "https://192.168.1.10:8443",
      autocomplete: "off",
      spellcheck: "false",
      "aria-label": "Web 远程界面服务器地址",
      value: initial,
    },
  });

  const previewWrap = el("div", { class: "preview-box" });
  const preview = el("span", { class: "mono tiny", text: buildWebRemoteUrl(initial) || "—" });
  previewWrap.appendChild(el("span", { class: "small muted", text: "地址" }));
  previewWrap.appendChild(preview);

  const errorSlot = el("div", { class: "stack" });
  input.addEventListener("input", () => {
    preview.textContent = buildWebRemoteUrl(input.value) || "无效地址";
  });

  const open = (): void => {
    clear(errorSlot);
    const check = validateServerUrl(input.value);
    if (!check.ok) {
      errorSlot.appendChild(formError(check.message ?? "服务器地址无效。"));
      return;
    }
    const target = buildWebRemoteUrl(input.value);
    void app.openWebRemote(target).catch((error: unknown) => {
      errorSlot.appendChild(formError(describeError(error)));
    });
  };

  const actions = el("div", { class: "row" });
  actions.appendChild(button("打开", { variant: "primary", small: true, icon: "globe", onClick: open }));
  actions.appendChild(
    button("复制链接", {
      variant: "secondary",
      small: true,
      icon: "copy",
      onClick: () => {
        const target = buildWebRemoteUrl(input.value);
        if (!target) {
          clear(errorSlot);
          errorSlot.appendChild(formError("服务器地址无效。"));
          return;
        }
        void app.copy(target, "Web 远程链接");
      },
    }),
  );

  container.appendChild(input);
  container.appendChild(previewWrap);
  container.appendChild(actions);
  container.appendChild(errorSlot);
  return container;
}

/* ------------------------------------------------------------------ certificate card */

function buildCertificateCard(app: App): HTMLElement {
  const state = app.state.certificate;
  const pendingBadge = badge("Windows 待验收", "warning");
  pendingBadge.title = "Windows Root 证书存储安装已实现，待在 Windows 环境验收。";
  const container = card({
    title: "证书与 TLS",
    badges: [
      state?.hasTrustedAuthority ? badge("CA 已信任", "success") : badge("未导入 CA", "neutral"),
      pendingBadge,
    ],
    className: "settings-card certificate-card",
  });

  if (app.state.certificateError) {
    container.appendChild(formError(app.state.certificateError));
  }
  if (app.state.certificateNotice) {
    const notice = app.state.certificateNotice;
    container.appendChild(
      notice.tone === "ok" ? formOk(notice.message) : formError(notice.message),
    );
  }

  if (state?.trustedAuthority) {
    container.appendChild(
      buildFingerprintBlock("CA 指纹", state.trustedAuthority.sha256Fingerprint, app),
    );
    container.appendChild(
      kv([
        ["CA 主体", mono(state.trustedAuthority.subject)],
        ["有效期至", formatDateTime(state.trustedAuthority.notAfterUtc)],
        ["导入时间", formatDateTime(state.trustedAtUtc)],
        ["导入来源", state.trustedSource ?? "—"],
      ]),
    );
  } else if (state) {
    container.appendChild(
      el("div", { class: "cert-empty", text: "未导入服务器 CA 证书。可通过导入或服务端导出的 CA 文件添加。" }),
    );
  } else {
    container.appendChild(el("div", { class: "cert-empty", text: "读取中…" }));
  }

  if (state) {
    const serverUrl =
      app.state.hostStatus?.login?.serverUrl ?? app.state.health?.url ?? "";
    const guide = el("div", { class: "tls-trust-guide" });
    guide.appendChild(el("div", { class: "cert-subtitle", text: "私有 CA 浏览器信任" }));
    if (state.trustedAuthority) {
      guide.appendChild(buildFingerprintInline(state.trustedAuthority.sha256Fingerprint, app));
    }
    guide.appendChild(
      el("p", {
        class: "hint",
        text: "浏览器访问自签证书时：下载 CA 安装到系统受信任根，或首次访问时手动信任一次。",
      }),
    );
    const downloadUrl = buildServerCaDownloadUrl(serverUrl);
    if (downloadUrl) {
      const link = el("a", {
        class: "btn btn-secondary btn-sm",
        attrs: { href: downloadUrl, target: "_blank", rel: "noreferrer" },
      });
      link.appendChild(icon("external", 14));
      append(link, "下载 CA");
      guide.appendChild(link);
    }
    container.appendChild(guide);
  }

  const panelHost = el("div", { class: "cert-panel-host" });
  const actions = el("div", { class: "cert-actions" });
  let activePanel: "generate" | "import" | null = null;

  const showPanel = (panel: "generate" | "import" | null): void => {
    activePanel = activePanel === panel ? null : panel;
    clear(panelHost);
    if (activePanel === "generate") {
      panelHost.appendChild(buildGeneratePanel(app, () => showPanel(null)));
    } else if (activePanel === "import") {
      panelHost.appendChild(buildImportPanel(app, () => showPanel(null)));
    }
  };

  const probeButton = button("查看指纹", {
    variant: "secondary",
    small: true,
    icon: "search",
    onClick: () => {
      const urlInput = document.getElementById("host-server-url") as HTMLInputElement | null;
      const url = urlInput?.value.trim() || app.state.hostStatus?.login?.serverUrl || "";
      if (!url) {
        app.setCertificateNotice("err", "请先填写服务器地址。");
        return;
      }
      probeButton.disabled = true;
      void app
        .probeCertificate(url)
        .catch((error: unknown) => app.setCertificateNotice("err", describeError(error)))
        .finally(() => {
          probeButton.disabled = false;
        });
    },
  });

  append(
    actions,
    button("生成", {
      variant: "secondary",
      small: true,
      icon: "spark",
      onClick: () => showPanel("generate"),
    }),
    button("导入", {
      variant: "secondary",
      small: true,
      icon: "lock",
      onClick: () => showPanel("import"),
    }),
    probeButton,
    button("导出 CA", {
      variant: "secondary",
      small: true,
      icon: "external",
      onClick: () => {
        void app
          .exportCertificate()
          .catch((error: unknown) => app.setCertificateNotice("err", describeError(error)));
      },
    }),
    button("安装信任根", {
      variant: "secondary",
      small: true,
      icon: "shield",
      onClick: () => {
        void app
          .installSystemTrust()
          .catch((error: unknown) => app.setCertificateNotice("err", describeError(error)));
      },
    }),
  );
  container.appendChild(actions);
  container.appendChild(panelHost);

  const probe = app.state.certificateProbe;
  if (probe) {
    container.appendChild(el("hr", { class: "divider" }));
    if (probe.reachable && probe.serverCertificate) {
      const server = probe.serverCertificate;
      const head = el("div", { class: "cert-subhead" });
      head.appendChild(el("span", { class: "cert-subtitle", text: "服务器证书" }));
      head.appendChild(
        badge(
          probe.caMatches ? "与已导入 CA 匹配" : "系统信任或未匹配已导入 CA",
          probe.caMatches ? "success" : "warning",
        ),
      );
      container.appendChild(head);
      container.appendChild(buildFingerprintBlock("服务器证书指纹", server.serverFingerprint, app));
      container.appendChild(
        kv([
          ["CA 指纹", buildFingerprintInline(server.caFingerprint, app)],
          ["SAN", el("span", { class: "mono tiny", text: formatSans(server.dnsNames, server.ipAddresses) })],
          ["有效期至", formatDateTime(server.serverNotAfterUtc)],
          ["CA 下载路径", mono(server.caDownloadPath)],
        ]),
      );
    } else {
      container.appendChild(formError(probe.error ?? "TLS 探测失败。"));
      if (probe.presentedCertificate) {
        container.appendChild(
          buildFingerprintBlock(
            "服务器证书指纹",
            probe.presentedCertificate.sha256Fingerprint,
            app,
          ),
        );
      }
    }
  }

  if (app.state.certificateExport) {
    const exported = app.state.certificateExport;
    container.appendChild(el("hr", { class: "divider" }));
    container.appendChild(formOk(exported.message));
    const pathRow = el("div", { class: "cert-path-row" });
    append(pathRow, mono(exported.path));
    pathRow.appendChild(
      iconButton("copy", "复制导出路径", () => void app.copy(exported.path, "CA 导出路径")),
    );
    container.appendChild(pathRow);
  }

  if (app.state.certificateTrust) {
    const trust = app.state.certificateTrust;
    container.appendChild(el("hr", { class: "divider" }));
    if (trust.installed) {
      container.appendChild(
        formOk(`${trust.message ?? "已安装系统信任根。"}${trust.method ? `（${trust.method}）` : ""}`),
      );
      if (trust.requiresElevation) {
        container.appendChild(
          el("div", { class: "hint", text: "如需全机信任，请以管理员 / root 身份重新安装。" }),
        );
      }
    } else {
      container.appendChild(formError(trust.message ?? "系统信任根安装未完成。"));
      if (trust.commands.length > 0) {
        container.appendChild(buildCommandList(app, trust.commands));
      }
    }
  }

  if (state?.generatedBundle) {
    const bundle = state.generatedBundle;
    container.appendChild(el("hr", { class: "divider" }));
    container.appendChild(
      el("div", { class: "cert-subtitle", text: "本地生成的证书包" }),
    );
    container.appendChild(
      kv([
        [
          "CA 指纹",
          buildFingerprintInline(bundle.authorityFingerprint, app),
        ],
        ["服务器证书指纹", mono(shortenCertificateFingerprint(bundle.serverFingerprint))],
        ["签发 SAN", el("span", { class: "mono tiny", text: bundle.sans })],
        ["输出目录", mono(state.generatedDirectory)],
        ["CA 文件", mono(bundle.authorityCertificatePath)],
        ["服务器证书", mono(bundle.serverCertificatePath)],
        ["服务器私钥", mono(bundle.serverPrivateKeyPath)],
      ]),
    );
  }

  return container;
}

function buildGeneratePanel(app: App, close: () => void): HTMLElement {
  const form = el("form", { class: "cert-inline-form" });
  const input = el("input", {
    class: "input mono",
    attrs: {
      type: "text",
      placeholder: "主机名（可选，默认本机 IP 与 localhost）",
      autocomplete: "off",
      spellcheck: "false",
      "aria-label": "证书主机名",
    },
  });
  const submit = button("生成", { variant: "primary", small: true, icon: "spark", type: "submit" });
  const cancel = button("取消", { variant: "ghost", small: true, onClick: close });
  const row = el("div", { class: "cert-inline-row" });
  append(row, input, submit, cancel);
  form.appendChild(row);
  form.appendChild(
    el("span", { class: "hint", text: "生成到本地目录，不会自动替换已信任的 CA。" }),
  );
  form.addEventListener("submit", (event) => {
    event.preventDefault();
    submit.disabled = true;
    void app
      .generateCertificate(input.value.trim() || undefined)
      .catch((error: unknown) => app.setCertificateNotice("err", describeError(error)))
      .finally(() => {
        submit.disabled = false;
      });
  });
  return form;
}

function buildImportPanel(app: App, close: () => void): HTMLElement {
  const form = el("form", { class: "cert-inline-form cert-import-form" });
  const fileInput = el("input", {
    class: "input cert-file-input",
    attrs: {
      type: "file",
      accept: ".pem,.crt,.cer,.ca,.pfx,.p12",
      "aria-label": "证书文件",
    },
  });
  const passwordInput = el("input", {
    class: "input mono",
    attrs: {
      type: "password",
      placeholder: "PFX 口令",
      autocomplete: "off",
      spellcheck: "false",
      "aria-label": "PFX 口令",
    },
  });
  passwordInput.hidden = true;
  fileInput.addEventListener("change", () => {
    const fileName = fileInput.files?.[0]?.name ?? "";
    const kind = detectCertificateKind(fileName);
    passwordInput.hidden = kind !== "pfx";
    if (kind !== "pfx") {
      passwordInput.value = "";
    }
  });

  const submit = button("导入", { variant: "primary", small: true, icon: "lock", type: "submit" });
  const cancel = button("取消", { variant: "ghost", small: true, onClick: close });
  const row = el("div", { class: "cert-inline-row" });
  append(row, fileInput, passwordInput, submit, cancel);
  form.appendChild(row);
  form.appendChild(el("span", { class: "hint", text: "PFX 口令仅用于本次解析，不会写入日志或保存。" }));

  const localError = el("div", { class: "stack" });
  form.appendChild(localError);

  form.addEventListener("submit", (event) => {
    event.preventDefault();
    clear(localError);
    const file = fileInput.files?.[0];
    if (!file) {
      localError.appendChild(formError("请选择 PEM 或 PFX 证书文件。"));
      return;
    }
    submit.disabled = true;
    void (async () => {
      try {
        const contentBase64 = arrayBufferToBase64(await file.arrayBuffer());
        const password =
          detectCertificateKind(file.name) === "pfx" ? passwordInput.value : undefined;
        await app.importCertificate(file.name, contentBase64, password);
      } catch (error) {
        app.setCertificateNotice("err", describeError(error));
      } finally {
        passwordInput.value = "";
        submit.disabled = false;
      }
    })();
  });
  return form;
}

function buildCommandList(app: App, commands: readonly string[]): HTMLElement {
  const container = el("div", { class: "cert-commands" });
  const head = el("div", { class: "cert-command-head" });
  head.appendChild(el("span", { class: "field-label", text: "手动安装命令" }));
  head.appendChild(
    iconButton("copy", "复制全部命令", () => void app.copy(commands.join("\n"), "安装命令")),
  );
  container.appendChild(head);
  for (const command of commands) {
    const row = el("div", { class: "cert-command-row" });
    row.appendChild(el("code", { class: "cert-command", text: command }));
    row.appendChild(
      iconButton("copy", "复制命令", () => void app.copy(command, "命令")),
    );
    container.appendChild(row);
  }
  return container;
}

function buildFingerprintBlock(label: string, fingerprint: string, app: App): HTMLElement {
  const block = el("div", { class: "fingerprint-block" });
  const head = el("div", { class: "fingerprint-head" });
  head.appendChild(el("span", { class: "field-label", text: label }));
  head.appendChild(
    iconButton("copy", `复制${label}`, () => void app.copy(formatFingerprint(fingerprint), label)),
  );
  block.appendChild(head);
  block.appendChild(el("code", { class: "fingerprint-value", text: formatFingerprint(fingerprint) }));
  return block;
}

function buildFingerprintInline(fingerprint: string, app: App): HTMLElement {
  const wrap = el("span", { class: "fingerprint-inline" });
  wrap.appendChild(
    el("code", { class: "mono tiny", text: shortenCertificateFingerprint(fingerprint) }),
  );
  wrap.appendChild(
    iconButton("copy", "复制指纹", () => void app.copy(formatFingerprint(fingerprint), "指纹")),
  );
  return wrap;
}

function mono(value: string): HTMLElement {
  return el("span", { class: "mono tiny", text: value });
}

function buildServerCaDownloadUrl(serverUrl: string): string {
  const trimmed = serverUrl.trim();
  if (!trimmed) {
    return "";
  }
  try {
    return new URL("/api/v1/certificate/ca", trimmed).toString();
  } catch {
    return "";
  }
}

/* ------------------------------------------------------------------ remote connection */

function renderRemoteConnectionTab(app: App): HTMLElement {
  const grid = el("div", { class: "settings-grid" });
  const session = app.state.session;
  const health = app.state.health;

  const sessionCard = card({
    title: "会话",
    badges: [badge("已登录", "success")],
    actions: [
      button("退出登录", {
        variant: "danger",
        icon: "logout",
        small: true,
        onClick: () => void app.webLogout(),
      }),
    ],
    className: "settings-card",
  });
  sessionCard.appendChild(
    kv([
      ["设备名", mono(session?.deviceName ?? "—")],
      [
        "剩余时间",
        el("span", {
          class: "mono",
          attrs: { "data-countdown": session?.expiresAtUtc ?? "" },
          text: formatCountdown(session?.expiresAtUtc),
        }),
      ],
      ["过期时间", formatDateTime(session?.expiresAtUtc)],
      ["服务器版本", mono(health?.version ?? session?.serverVersion ?? "—")],
    ]),
  );
  grid.appendChild(sessionCard);

  const server = card({
    title: "服务器",
    badges: [health?.reachable ? badge("可达", "success") : badge("未知", "neutral")],
    actions: [
      button("检查", {
        variant: "secondary",
        icon: "server",
        small: true,
        onClick: () => void app.refreshHealth(),
      }),
    ],
    className: "settings-card",
  });
  if (health?.reachable) {
    server.appendChild(
      kv([
        ["版本", mono(health.version ?? "—")],
        ["协议", mono(health.protocol ?? "nd/1")],
        ["数据面", mono(health.dataPlaneTransport ?? "websocket")],
        ["服务器时间", formatDateTime(health.serverTimeUtc)],
      ]),
    );
  } else if (health && !health.reachable) {
    server.appendChild(formError(health.error ?? "服务器不可达。"));
  }
  grid.appendChild(server);
  grid.appendChild(buildServerTlsCard(app));
  return grid;
}

/* ------------------------------------------------------------------ server TLS (browser console) */

function buildServerTlsCard(app: App): HTMLElement {
  const status = app.state.serverTls;
  const container = card({
    title: "证书与 TLS",
    badges: [
      status
        ? badge(
            certificateModeLabel(status.mode),
            isPublicCertificateMode(status.mode) ? "success" : "neutral",
          )
        : badge("读取中", "neutral"),
      badge("HTTPS · WSS", "accent"),
    ],
    actions: [
      button("刷新", {
        variant: "secondary",
        small: true,
        icon: "search",
        onClick: () => void app.refreshServerTls(false),
      }),
    ],
    className: "settings-card certificate-card tls-card",
  });

  if (app.state.serverTlsError) {
    container.appendChild(formError(app.state.serverTlsError));
  }
  if (app.state.serverTlsNotice) {
    const notice = app.state.serverTlsNotice;
    container.appendChild(notice.tone === "ok" ? formOk(notice.message) : formError(notice.message));
  }

  if (!status) {
    container.appendChild(el("div", { class: "cert-empty", text: "读取中…" }));
    return container;
  }
  if (status.lastError) {
    container.appendChild(formError(status.lastError));
  }

  if (status.certificate) {
    const certificate = status.certificate;
    container.appendChild(buildFingerprintBlock("服务器证书指纹", certificate.serverFingerprint, app));
    container.appendChild(
      kv([
        ["当前访问主机", mono(status.currentHost || "—")],
        ["颁发者", mono(certificate.serverIssuer)],
        [
          "SAN",
          el("span", {
            class: "mono tiny",
            text: formatSans(certificate.dnsNames, certificate.ipAddresses),
          }),
        ],
        ["证书链", describeChainTrust(status)],
        ["有效期至", formatDateTime(certificate.notAfterUtc)],
      ]),
    );
  } else {
    container.appendChild(
      el("div", { class: "cert-empty", text: "当前未启用 HTTPS 监听。" }),
    );
  }

  container.appendChild(el("hr", { class: "divider" }));
  container.appendChild(el("div", { class: "cert-subtitle", text: "证书类型" }));

  const modeHost = el("div", { class: "stack" });
  let selectedMode: ServerCertificateMode = status.mode;
  const modeRow = el("div", { class: "cert-mode-grid" });
  const renderModePanel = (): void => {
    clear(modeHost);
    if (selectedMode === "self_signed") {
      if (status.mode !== "self_signed") {
        modeHost.appendChild(el("div", { class: "hint", text: "切换中…" }));
      }
      return;
    }

    modeHost.appendChild(buildPublicImportPanel(app, selectedMode, () => {
      selectedMode = status.mode;
      renderModePanel();
    }));
  };

  for (const option of CERTIFICATE_MODES) {
    const input = el("input", {
      attrs: { type: "radio", name: "server-cert-mode", value: option.mode },
    });
    input.checked = selectedMode === option.mode;
    input.addEventListener("change", () => {
      if (!input.checked) {
        return;
      }

      selectedMode = option.mode;
      if (option.mode === "self_signed" && status.mode !== "self_signed") {
        void app.setServerCertificateMode("self_signed").catch((error: unknown) => {
          selectedMode = status.mode;
          renderModePanel();
          app.setServerTlsNotice("err", describeError(error));
        });
        return;
      }

      renderModePanel();
    });
    const label = el("label", { class: "cert-mode-option" });
    label.append(input, el("span", { text: option.label }));
    modeRow.appendChild(label);
  }

  container.appendChild(modeRow);
  container.appendChild(modeHost);
  renderModePanel();

  container.appendChild(el("hr", { class: "divider" }));
  container.appendChild(el("div", { class: "cert-subtitle", text: "80 端口策略" }));
  const portRow = el("div", { class: "cert-mode-grid" });
  for (const item of PORT80_POLICIES) {
    const input = el("input", {
      attrs: { type: "radio", name: "server-port80-policy", value: item.policy },
    });
    input.checked = status.port80Policy === item.policy;
    input.addEventListener("change", () => {
      if (!input.checked) {
        return;
      }

      void app.setPort80Policy(item.policy).catch((error: unknown) => {
        app.setServerTlsNotice("err", describeError(error));
      });
    });
    const label = el("label", { class: "cert-mode-option" });
    label.append(input, el("span", { text: item.label }));
    portRow.appendChild(label);
  }

  container.appendChild(portRow);
  container.appendChild(
    el("span", {
      class: "hint",
      text:
        status.port80Policy === "off"
          ? status.port80Listening
            ? "80 端口已关闭，重启后不再监听。"
            : "未监听 80 端口。"
          : status.port80Listening
            ? "80 端口仅返回 301 跳转到 HTTPS，不处理业务请求。"
            : "80 端口未监听，重启后生效。",
    }),
  );

  container.appendChild(el("hr", { class: "divider" }));
  container.appendChild(buildBrowserTrustGuide(status, app));
  return container;
}

function buildPublicImportPanel(
  app: App,
  mode: "public_ip" | "public_domain",
  onCancel: () => void,
): HTMLElement {
  const status = app.state.serverTls;
  const form = el("form", { class: "cert-inline-form cert-import-form" });

  if (mode === "public_ip") {
    form.appendChild(
      el("span", {
        class: "hint",
        text: "Let's Encrypt 不为 IP 签发证书，仅支持导入与校验。",
      }),
    );
  } else if (status) {
    const acme = el("div", { class: "tls-acme-reserved" });
    const head = el("div", { class: "tls-acme-head" });
    head.appendChild(el("span", { class: "field-label", text: "ACME 自动签发" }));
    head.appendChild(badge("未实现", "neutral"));
    acme.appendChild(head);
    const email = el("input", {
      class: "input mono",
      attrs: {
        type: "text",
        placeholder: "邮箱（预留）",
        "aria-label": "ACME 邮箱（预留）",
        disabled: "true",
      },
    });
    email.disabled = true;
    email.value = status.acme.email ?? "";
    const domains = el("input", {
      class: "input mono",
      attrs: {
        type: "text",
        placeholder: "域名（预留）",
        "aria-label": "ACME 域名（预留）",
        disabled: "true",
      },
    });
    domains.disabled = true;
    domains.value = status.acme.domains.join(", ");
    const row = el("div", { class: "cert-inline-row" });
    row.append(email, domains);
    acme.appendChild(row);
    acme.appendChild(el("span", { class: "hint", text: "仅预留配置字段。" }));
    form.appendChild(acme);
  }

  const fileInput = el("input", {
    class: "input cert-file-input",
    attrs: {
      type: "file",
      accept: ".pem,.crt,.cer,.pfx,.p12",
      "aria-label": "证书链文件",
    },
  });
  const keyInput = el("input", {
    class: "input cert-file-input",
    attrs: {
      type: "file",
      accept: ".pem,.key,.crt",
      "aria-label": "私钥文件",
    },
  });
  const passwordInput = el("input", {
    class: "input mono",
    attrs: {
      type: "password",
      placeholder: "PFX 口令",
      autocomplete: "off",
      spellcheck: "false",
      "aria-label": "PFX 口令",
    },
  });
  passwordInput.hidden = true;

  const certField = el("div", { class: "field" });
  certField.append(el("label", { text: "证书链（PEM / PFX）" }), fileInput);
  const keyField = el("div", { class: "field" });
  keyField.append(el("label", { text: "私钥（PEM，可与证书链合并）" }), keyInput);
  const passwordField = el("div", { class: "field" });
  passwordField.append(el("label", { text: "PFX 口令" }), passwordInput);
  passwordField.hidden = true;

  fileInput.addEventListener("change", () => {
    const fileName = fileInput.files?.[0]?.name ?? "";
    const kind = detectCertificateKind(fileName);
    const isPfx = kind === "pfx";
    passwordField.hidden = !isPfx;
    keyField.hidden = isPfx;
    if (!isPfx) {
      passwordInput.value = "";
    }
  });

  const submit = button("导入并热加载", {
    variant: "primary",
    small: true,
    icon: "lock",
    type: "submit",
  });
  const cancel = button("取消", { variant: "ghost", small: true, onClick: onCancel });
  const actions = el("div", { class: "cert-inline-row" });
  append(actions, submit, cancel);
  const localError = el("div", { class: "stack" });

  form.append(certField, keyField, passwordField, actions, localError);
  form.appendChild(
    el("span", {
      class: "hint",
      text: "证书需覆盖当前访问主机或 IP；PEM 可合并私钥；PFX 口令仅用于本次解析。",
    }),
  );

  form.addEventListener("submit", (event) => {
    event.preventDefault();
    clear(localError);
    const file = fileInput.files?.[0];
    if (!file) {
      localError.appendChild(formError("请选择 PEM 或 PFX 证书文件。"));
      return;
    }

    submit.disabled = true;
    void (async () => {
      try {
        const fileName = file.name;
        const isPfx = detectCertificateKind(fileName) === "pfx";
        const keyFile = keyInput.files?.[0];
        const payload = {
          mode,
          fileName,
          contentBase64: arrayBufferToBase64(await file.arrayBuffer()),
          ...(isPfx
            ? {}
            : keyFile
              ? {
                  privateKeyFileName: keyFile.name,
                  privateKeyContentBase64: arrayBufferToBase64(await keyFile.arrayBuffer()),
                }
              : {}),
          ...(isPfx ? { password: passwordInput.value } : {}),
        };
        await app.importServerCertificate(payload);
      } catch (error) {
        localError.appendChild(formError(describeError(error)));
      } finally {
        passwordInput.value = "";
        submit.disabled = false;
      }
    })();
  });

  return form;
}

function buildBrowserTrustGuide(status: ServerTlsStatus, app: App): HTMLElement {
  const guide = el("div", { class: "tls-trust-guide" });
  guide.appendChild(el("div", { class: "cert-subtitle", text: "私有 CA 浏览器信任" }));
  const fingerprint = status.browserTrust.caFingerprint ?? status.privateCaFingerprint;
  if (fingerprint) {
    guide.appendChild(buildFingerprintInline(fingerprint, app));
  }
  guide.appendChild(
    el("p", {
      class: "hint",
      text: "下载 CA 安装到系统受信任根，或首次访问时手动信任一次。",
    }),
  );
  const path = status.browserTrust.caDownloadPath || "/api/v1/certificate/ca";
  const link = el("a", {
    class: "btn btn-secondary btn-sm",
    attrs: { href: path, download: "" },
  });
  link.appendChild(icon("external", 14));
  append(link, "下载 CA");
  guide.appendChild(link);
  return guide;
}
