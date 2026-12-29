import type { App, SettingsTab } from "../app";
import { describeError, uiVersion } from "../app";
import {
  buildWebRemoteUrl,
  formatCountdown,
  formatDateTime,
  shortenFingerprint,
} from "../lib/format";
import { validateServerKey, validateServerUrl } from "../lib/validation";
import {
  badge,
  button,
  card,
  formError,
  formOk,
  kv,
  statusPill,
  toast,
} from "../ui/components";
import { append, clear, el } from "../ui/dom";
import { createLogViewer } from "../ui/logViewer";

const TABS: ReadonlyArray<{ id: SettingsTab; label: string }> = [
  { id: "connection", label: "连接" },
  { id: "logs", label: "日志" },
  { id: "diagnostics", label: "诊断" },
];

export function renderSettings(app: App): HTMLElement {
  const wrap = el("div", { class: "stack" });
  const tabs = el("div", { class: "tabs", attrs: { role: "tablist", "aria-label": "设置" } });
  for (const tab of TABS) {
    const buttonNode = el("button", {
      class: `tab${app.state.settingsTab === tab.id ? " active" : ""}`,
      attrs: {
        type: "button",
        role: "tab",
        "aria-selected": app.state.settingsTab === tab.id ? "true" : "false",
      },
      on: { click: () => app.setSettingsTab(tab.id) },
    });
    append(buttonNode, tab.label);
    tabs.appendChild(buttonNode);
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
  });
  const viewer = createLogViewer({
    load: () => app.transport.getLogs(600),
  });
  app.registerPageCleanup(() => viewer.dispose());
  container.appendChild(viewer.element);
  return container;
}

function renderDiagnosticsTab(app: App): HTMLElement {
  const rows: Array<[string, string]> = [];
  if (app.isHost) {
    const status = app.state.hostStatus;
    rows.push(["设备码", status?.service.identity?.deviceCodeDisplay ?? "—"]);
    rows.push(["连接状态", status?.service.connected ? "已连接" : "未连接"]);
    rows.push(["版本", status?.app.version ?? uiVersion()]);
  } else {
    const session = app.state.session;
    const device = app.state.devices?.devices.find((item) => item.deviceName === session?.deviceName);
    rows.push(["设备码", device?.deviceCodeDisplay ?? "—"]);
    rows.push(["连接状态", session ? "已连接" : "未连接"]);
    rows.push(["版本", app.state.health?.version ?? session?.serverVersion ?? "—"]);
  }
  const container = card({ title: "诊断" });
  container.appendChild(kv(rows.map(([label, value]) => [label, el("span", { class: "mono", text: value })])));
  return container;
}

/* ------------------------------------------------------------------ host connection */

function renderHostConnectionTab(app: App): HTMLElement {
  const wrap = el("div", { class: "stack" });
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
  const server = card({
    title: "服务器",
    badges: [login?.loggedIn ? badge("已登录", "success") : badge("未登录", "neutral")],
    actions: serverActions,
  });
  if (app.state.hostLoading) {
    server.classList.add("is-loading");
  }

  const form = el("form", { class: "form" });
  const urlInput = el("input", {
    class: "input mono",
    attrs: {
      type: "url",
      inputmode: "url",
      placeholder: "https://desk.example.com",
      autocomplete: "off",
      spellcheck: "false",
      value: login?.serverUrl ?? "http://127.0.0.1:8787",
    },
  });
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
  const errorSlot = el("div", { class: "stack" });
  const actions = el("div", { class: "row" });
  const loginButton = button(login?.loggedIn ? "更新登录" : "登录服务器", {
    variant: "primary",
    icon: "lock",
    type: "submit",
  });
  const checkButton = button("检查服务器", { variant: "secondary", icon: "server" });
  append(actions, loginButton, checkButton);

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
        errorSlot.appendChild(formOk("已保存。"));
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

  const urlField = el("div", { class: "field" });
  const urlId = "host-server-url";
  urlInput.id = urlId;
  urlField.appendChild(el("label", { text: "服务器地址", attrs: { for: urlId } }));
  urlField.appendChild(urlInput);
  urlField.appendChild(el("span", { class: "hint", text: "HTTPS；本机调试可用 http://127.0.0.1。" }));
  form.appendChild(urlField);

  const keyField = el("div", { class: "field" });
  const keyId = "host-server-key";
  keyInput.id = keyId;
  keyField.appendChild(el("label", { text: "服务器密钥", attrs: { for: keyId } }));
  keyField.appendChild(keyInput);
  keyField.appendChild(el("span", { class: "hint", text: "114 位字符。" }));
  form.appendChild(keyField);

  form.appendChild(actions);
  form.appendChild(errorSlot);
  server.appendChild(form);

  if (login?.loggedIn) {
    server.appendChild(el("hr", { class: "divider" }));
    server.appendChild(
      kv([
        ["服务器地址", el("span", { class: "mono", text: login.serverUrl ?? "—" })],
        ["密钥掩码", el("span", { class: "mono", text: login.keyMasked ?? "—" })],
        ["密钥指纹", el("span", { class: "mono", text: shortenFingerprint(login.keyFingerprint) })],
        ["登录时间", formatDateTime(login.updatedAtUtc)],
      ]),
    );
  }

  if (health) {
    server.appendChild(el("hr", { class: "divider" }));
    if (health.reachable) {
      server.appendChild(
        kv([
          [
            "健康状态",
            statusPill("ok", `可达${health.version ? ` · ${health.version}` : ""}`),
          ],
          ["协议", health.protocol ?? "—"],
          ["数据面", health.dataPlaneTransport ?? "websocket"],
          ["服务器时间", formatDateTime(health.serverTimeUtc)],
        ]),
      );
    } else {
      server.appendChild(formError(health.error ?? "服务器不可达。"));
    }
  }
  wrap.appendChild(server);
  wrap.appendChild(buildWebRemoteCard(app));
  return wrap;
}

function buildWebRemoteCard(app: App): HTMLElement {
  const login = app.state.hostStatus?.login;
  const initial = login?.serverUrl ?? "http://127.0.0.1:8787";

  const container = card({ title: "Web 远程界面" });

  const input = el("input", {
    class: "input mono",
    attrs: {
      type: "url",
      placeholder: "https://desk.example.com",
      autocomplete: "off",
      spellcheck: "false",
      "aria-label": "服务器地址",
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
  actions.appendChild(button("打开", { variant: "primary", icon: "globe", onClick: open }));
  actions.appendChild(
    button("复制链接", {
      variant: "secondary",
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

/* ------------------------------------------------------------------ remote connection */

function renderRemoteConnectionTab(app: App): HTMLElement {
  const wrap = el("div", { class: "stack" });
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
  });
  sessionCard.appendChild(
    kv([
      ["设备名", session?.deviceName ?? "—"],
      [
        "剩余时间",
        el("span", {
          class: "mono",
          attrs: { "data-countdown": session?.expiresAtUtc ?? "" },
          text: formatCountdown(session?.expiresAtUtc),
        }),
      ],
      ["过期时间", formatDateTime(session?.expiresAtUtc)],
      ["服务器版本", health?.version ?? session?.serverVersion ?? "—"],
    ]),
  );
  wrap.appendChild(sessionCard);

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
  });
  if (health?.reachable) {
    server.appendChild(
      kv([
        ["版本", health.version ?? "—"],
        ["协议", health.protocol ?? "nd/1"],
        ["数据面", health.dataPlaneTransport ?? "websocket"],
        ["服务器时间", formatDateTime(health.serverTimeUtc)],
      ]),
    );
  } else if (health && !health.reachable) {
    server.appendChild(formError(health.error ?? "服务器不可达。"));
  }
  wrap.appendChild(server);
  return wrap;
}
