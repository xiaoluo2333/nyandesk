import type { App } from "../app";
import { describeError } from "../app";
import { formatDeviceCode, shortenFingerprint } from "../lib/format";
import { validateDeviceCode, validateServerKey, validateServerUrl } from "../lib/validation";
import {
  badge,
  button,
  card,
  emptyState,
  field,
  formError,
  formOk,
  humanBadge,
  icon,
  iconButton,
  kv,
  notice,
  stat,
  statusPill,
  toast,
} from "../ui/components";
import { activityList, metaRow } from "../ui/common";
import { append, clear, el } from "../ui/dom";

export function renderHome(app: App): HTMLElement {
  return app.isHost ? renderHostHome(app) : renderRemoteHome(app);
}

/* ------------------------------------------------------------------ host mode */

function renderHostHome(app: App): HTMLElement {
  const wrap = el("div", { class: "stack" });
  const status = app.state.hostStatus;

  if (app.state.hostError && !status) {
    wrap.appendChild(
      card(
        { title: "本地服务不可用", badges: [badge("需要服务宿主", "danger")] },
        formError(app.state.hostError),
        notice("请先启动本地服务：NyanDesk.Service --console，然后刷新。"),
        button("重新连接", {
          variant: "primary",
          icon: "refresh",
          onClick: () => void app.refreshHost(),
        }),
      ),
    );
    return wrap;
  }

  const identity = status?.service.identity;
  const connected = status?.service.connected === true;

  const hero = card({
    title: "本机设备",
    subtitle: "设备码由本地服务持有，界面只做展示；远程连接仍以设备码定位。",
    className: "card-hero",
    badges: [statusPill(connected ? "ok" : "bad", connected ? "本地服务已连接" : "本地服务未连接")],
    actions: [
      button("复制设备码", {
        variant: "secondary",
        icon: "copy",
        small: true,
        onClick: () => {
          if (identity) {
            void app.copy(identity.deviceCodeDisplay, "设备码");
          }
        },
      }),
      iconButton("refresh", "刷新本地状态", () => void app.refreshHost()),
    ],
  });

  hero.appendChild(
    el(
      "p",
      { class: identity ? "device-code" : "device-code placeholder" },
      identity ? formatDeviceCode(identity.deviceCode) : "— — — — — — — — —",
    ),
  );

  const facts = el("div", { class: "stat-row" });
  facts.appendChild(
    stat(
      "公钥指纹",
      el("span", { class: "mono", text: shortenFingerprint(identity?.fingerprint) }),
    ),
  );
  facts.appendChild(stat("碰撞计数", el("span", { class: "mono", text: identity ? String(identity.collisionCounter) : "—" })));
  facts.appendChild(stat("运行平台", el("span", { text: status?.app.platform ?? "linux" })));
  hero.appendChild(facts);

  hero.appendChild(
    notice(
      "二维码与设备绑定已移除：登录使用服务器密钥，设备码不包含个人信息，也不作为秘密。",
      "accent",
    ),
  );

  const body = el("div", { class: "grid-2" });
  body.appendChild(buildHostLoginCard(app));
  body.appendChild(buildHostStatusCard(app));

  wrap.appendChild(hero);
  wrap.appendChild(body);
  wrap.appendChild(
    card(
      {
        title: "最近事件",
        subtitle: "仅保存在当前界面内存中，不写入磁盘、不上传。",
        actions: [
          button("清空", {
            variant: "ghost",
            small: true,
            onClick: () => {
              app.state.activity = [];
              app.render();
            },
          }),
        ],
      },
      activityList(app.state.activity, 7),
    ),
  );
  return wrap;
}

function buildHostLoginCard(app: App): HTMLElement {
  const status = app.state.hostStatus;
  const login = status?.login;
  const container = card({
    title: "服务器登录",
    subtitle: "服务器密钥只交给本地服务校验，界面仅显示掩码。",
    badges: login?.loggedIn ? [badge("已登录", "success")] : [badge("未登录", "neutral")],
  });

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
  const logoutButton = button("退出登录", {
    variant: "ghost",
    icon: "logout",
    onClick: () => {
      void app.hostLogout().catch((error: unknown) => toast(describeError(error), "err"));
    },
  });
  logoutButton.disabled = !login?.loggedIn;

  form.addEventListener("submit", (event) => {
    event.preventDefault();
    clear(errorSlot);
    const url = urlInput.value;
    const key = keyInput.value;
    const urlCheck = validateServerUrl(url);
    if (!urlCheck.ok) {
      errorSlot.appendChild(formError(urlCheck.message ?? "服务器地址无效。"));
      return;
    }
    const keyCheck = validateServerKey(key);
    if (!keyCheck.ok) {
      errorSlot.appendChild(formError(keyCheck.message ?? "服务器密钥无效。"));
      return;
    }
    loginButton.disabled = true;
    void app
      .hostLogin(url.trim(), key)
      .then(() => {
        keyInput.value = "";
        errorSlot.appendChild(formOk("登录信息已保存到本地服务。"));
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

  form.appendChild(field("服务器地址", urlInput, "HTTPS；本机调试可用 http://127.0.0.1。"));
  form.appendChild(field("服务器密钥", keyInput, "首次启动服务器时打印一次，长度 114；不含空格。"));
  append(actions, loginButton, checkButton, logoutButton);
  form.appendChild(actions);
  form.appendChild(errorSlot);

  container.appendChild(form);

  if (login?.loggedIn) {
    container.appendChild(el("hr", { class: "divider" }));
    container.appendChild(
      kv([
        ["已登录地址", el("span", { class: "mono", text: login.serverUrl ?? "—" })],
        ["密钥掩码", el("span", { class: "mono", text: login.keyMasked ?? "—" })],
        ["密钥指纹", el("span", { class: "mono", text: shortenFingerprint(login.keyFingerprint) })],
        ["更新时间", el("span", { text: login.updatedAtUtc ? new Date(login.updatedAtUtc).toLocaleString("zh-CN") : "—" })],
      ]),
    );
  }

  return container;
}

function buildHostStatusCard(app: App): HTMLElement {
  const health = app.state.health;
  const container = card({
    title: "服务器状态",
    subtitle: "健康检查通过共享客户端进行，不读取私钥。",
    badges: [humanBadge()],
    actions: [
      button(app.state.healthLoading ? "检查中…" : "检查", {
        variant: "secondary",
        icon: "server",
        small: true,
        onClick: () => {
          const url = app.state.hostStatus?.login.serverUrl ?? "http://127.0.0.1:8787";
          void app.checkHealth(url);
        },
      }),
    ],
  });

  if (!health) {
    container.appendChild(
      emptyState("server", "尚未检查服务器", "登录或点击「检查」后显示版本、协议与数据面能力。"),
    );
  } else if (!health.reachable) {
    container.appendChild(statusPill("bad", "不可达"));
    container.appendChild(el("p", { class: "small muted", text: health.error ?? "连接失败。" }));
  } else {
    const stats = el("div", { class: "stat-row" });
    stats.appendChild(stat("版本", health.version ?? "—"));
    stats.appendChild(stat("协议", health.protocol ?? "—"));
    stats.appendChild(
      stat(
        "数据面",
        health.quicSupported ? "WebSocket · QUIC 可用" : `WebSocket · QUIC 不可用`,
      ),
    );
    container.appendChild(stats);
    container.appendChild(
      metaRow("服务器时间", health.serverTimeUtc ? new Date(health.serverTimeUtc).toLocaleString("zh-CN") : "—"),
    );
    if (!health.quicSupported && health.quicReason) {
      container.appendChild(el("p", { class: "tiny dim", text: `QUIC：${health.quicReason}` }));
    }
  }

  container.appendChild(el("hr", { class: "divider" }));
  container.appendChild(
    notice("登录校验在本地服务完成；云端在线校验状态标记为「需人工验收」。", "accent"),
  );
  return container;
}

/* ---------------------------------------------------------------- remote mode */

function renderRemoteHome(app: App): HTMLElement {
  const wrap = el("div", { class: "stack" });
  const session = app.state.session;
  const health = app.state.health;

  const hero = card({
    title: "远程控制台",
    subtitle: "同一套前端由服务端托管；会话使用 HttpOnly Cookie，绝对 4 小时过期。",
    className: "card-hero",
    badges: [badge("已登录", "success"), badge(session?.deviceName ?? "—", "accent")],
    actions: [
      button("刷新", {
        variant: "secondary",
        icon: "refresh",
        small: true,
        onClick: () => {
          void app.refreshHealth();
          void app.refreshDevices();
        },
      }),
    ],
  });

  hero.appendChild(
    el(
      "p",
      { class: "device-code", text: session?.deviceName ? session.deviceName : "Web 远程界面" },
    ),
  );
  hero.appendChild(
    el("p", {
      class: "small muted",
      text: "服务器密钥不会写入浏览器存储；刷新页面需要重新认证或沿用当前会话 Cookie。",
    }),
  );

  const stats = el("div", { class: "stat-row" });
  stats.appendChild(stat("会话到期", el("span", { class: "mono", attrs: { "data-countdown": session?.expiresAtUtc ?? "" }, text: "—" })));
  stats.appendChild(stat("服务器版本", health?.version ?? session?.serverVersion ?? "—"));
  stats.appendChild(stat("数据面", health?.dataPlaneTransport ?? "websocket"));
  hero.appendChild(stats);
  wrap.appendChild(hero);

  const grid = el("div", { class: "grid-2" });
  grid.appendChild(buildQuickConnectCard(app));
  grid.appendChild(buildServerCard(app));
  wrap.appendChild(grid);

  const devicesCard = card({
    title: "已注册设备",
    subtitle: app.state.devices ? `共 ${app.state.devices.count} 台` : "正在读取…",
    badges: [humanBadge()],
    actions: [
      button("查看全部", {
        variant: "ghost",
        small: true,
        onClick: () => app.navigate("devices"),
      }),
    ],
  });
  if (app.state.devicesError) {
    devicesCard.appendChild(formError(app.state.devicesError));
  } else if (!app.state.devices) {
    devicesCard.appendChild(el("p", { class: "small muted", text: "正在加载设备列表…" }));
  } else if (app.state.devices.devices.length === 0) {
    devicesCard.appendChild(
      emptyState("devices", "还没有已注册设备", "在 Windows 或 Linux 被控端用服务器密钥登录后，设备会出现在这里。"),
    );
  } else {
    const list = el("div", { class: "device-list" });
    for (const device of app.state.devices.devices.slice(0, 3)) {
      list.appendChild(deviceRow(device.deviceName, device.deviceCodeDisplay, device.platform, device.fingerprint));
    }
    devicesCard.appendChild(list);
  }
  wrap.appendChild(devicesCard);

  wrap.appendChild(
    card(
      { title: "最近事件", subtitle: "仅保存在当前页面内存中。" },
      activityList(app.state.activity, 6),
    ),
  );
  return wrap;
}

function buildQuickConnectCard(app: App): HTMLElement {
  const container = card({
    title: "快速连接",
    subtitle: "输入 9 位设备码发起远程会话。",
    badges: [humanBadge()],
  });

  const form = el("form", { class: "form" });
  const input = el("input", {
    class: "input mono",
    attrs: {
      type: "text",
      inputmode: "numeric",
      placeholder: "123-456-789",
      autocomplete: "off",
      maxlength: "11",
      "aria-label": "设备码",
    },
  });
  input.addEventListener("input", () => {
    const digits = input.value.replace(/\D/g, "").slice(0, 9);
    input.value = digits.length > 6 ? `${digits.slice(0, 3)}-${digits.slice(3, 6)}-${digits.slice(6)}` : digits.length > 3 ? `${digits.slice(0, 3)}-${digits.slice(3)}` : digits;
  });

  const errorSlot = el("div", { class: "stack" });
  const connect = button("连接", { variant: "primary", icon: "monitor", type: "submit" });

  form.addEventListener("submit", (event) => {
    event.preventDefault();
    clear(errorSlot);
    const check = validateDeviceCode(input.value);
    if (!check.ok) {
      errorSlot.appendChild(formError(check.message ?? "设备码无效。"));
      return;
    }
    const code = input.value.replace(/\D/g, "");
    app.record("info", `已请求连接设备 ${formatDeviceCode(code)}。`);
    toast("远程会话连接在 M4 提供；入口与设备码定位已就绪。", "warn");
  });

  form.appendChild(field("设备码", input, "设备码用于定位设备，不是访问凭证。"));
  form.appendChild(connect);
  form.appendChild(errorSlot);
  container.appendChild(form);
  container.appendChild(
    notice("会话建立、审批与音视频传输属于 M4 范围；此入口不会禁用，调用时会明确提示。", "accent"),
  );
  return container;
}

function buildServerCard(app: App): HTMLElement {
  const health = app.state.health;
  const container = card({
    title: "服务器",
    subtitle: window.location.origin,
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
  if (!health) {
    container.appendChild(el("p", { class: "small muted", text: "正在检查服务器健康状态…" }));
    return container;
  }
  if (!health.reachable) {
    container.appendChild(formError(health.error ?? "服务器不可达。"));
    return container;
  }
  container.appendChild(
    kv([
      ["产品", health.product ?? "NyanDesk"],
      ["版本", health.version ?? "—"],
      ["协议", health.protocol ?? "nd/1"],
      ["数据面", health.dataPlaneTransport ?? "websocket"],
      ["服务器时间", health.serverTimeUtc ? new Date(health.serverTimeUtc).toLocaleString("zh-CN") : "—"],
    ]),
  );
  if (!health.quicSupported && health.quicReason) {
    container.appendChild(el("p", { class: "tiny dim", text: `QUIC：${health.quicReason}` }));
  }
  return container;
}

function deviceRow(name: string, code: string, platform: string, fingerprint: string): HTMLElement {
  const row = el("div", { class: "device-row" });
  const left = el("div", { class: "stack", attrs: { style: "gap:2px" } });
  left.appendChild(el("div", { class: "device-name", text: name || "未命名设备" }));
  left.appendChild(el("div", { class: "device-meta", text: `${code} · ${platform || "未知平台"}` }));
  row.appendChild(left);
  row.appendChild(el("div", { class: "device-meta", text: shortenFingerprint(fingerprint, 12, 4) }));
  row.appendChild(badge("已注册", "success"));
  return row;
}
