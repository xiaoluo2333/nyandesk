import type { App } from "../app";
import { describeError } from "../app";
import {
  resolveCapturePreview,
  type CapturePreviewStatus,
} from "../lib/capture";
import { formatCountdown, formatDeviceCode, shortenFingerprint } from "../lib/format";
import {
  detectScreenResolution,
  formatResolution,
  loadCachedResolution,
  loadSelectedResolution,
  ratioText,
  RESOLUTION_PRESETS,
  resolutionKey,
  resolvePreviewResolution,
  saveCachedResolution,
  saveSelectedResolution,
  type Resolution,
} from "../lib/preview";
import { validateDeviceCode } from "../lib/validation";
import {
  badge,
  button,
  card,
  emptyState,
  field,
  formError,
  icon,
  kv,
  toast,
} from "../ui/components";
import { append, clear, el } from "../ui/dom";
import { renderSessionPanel } from "../ui/sessionPanel";

const PREVIEW_MAX_HEIGHT = 320;
const KEYBOARD_KEY = "nyandesk.preview.keyboardControl";
const AUDIO_KEY = "nyandesk.preview.audioEnabled";
const WALLPAPER_URL = "./wallpaper.jpg";

let keyboardControl = readFlag(KEYBOARD_KEY, true);
let audioEnabled = readFlag(AUDIO_KEY, false);
let paramsOpen = false;
let selectedResolution: Resolution | null = loadSelectedResolution();
let cachedResolution: Resolution | null = loadCachedResolution();

function readFlag(key: string, fallback: boolean): boolean {
  try {
    const raw = window.localStorage.getItem(key);
    return raw === null ? fallback : raw === "1";
  } catch {
    return fallback;
  }
}

function writeFlag(key: string, value: boolean): void {
  try {
    window.localStorage.setItem(key, value ? "1" : "0");
  } catch {
    // Storage can be unavailable in hardened WebViews.
  }
}

export function renderHome(app: App): HTMLElement {
  const wrap = el("div", { class: "stack" });
  const status = app.state.hostStatus;
  if (app.isHost && app.state.hostError && !status) {
    wrap.appendChild(
      card(
        { title: "本地服务", badges: [badge("未连接", "danger")] },
        emptyState("server", "本地服务未连接", app.state.hostError),
        button("重新连接", {
          variant: "primary",
          icon: "refresh",
          onClick: () => void app.refreshHost(),
        }),
      ),
    );
    return wrap;
  }

  const connected = isDeviceConnected(app);
  const capturePreview = resolveCapturePreview(
    app.isHost ? app.state.hostStatus?.capture ?? null : null,
  );
  const actual = app.isHost
    ? capturePreview.resolution
    : connected
      ? detectScreenResolution()
      : null;
  if (actual && !sameCached(actual)) {
    cachedResolution = actual;
    saveCachedResolution(actual);
  }
  const preview = resolvePreviewResolution({
    connected,
    actual,
    cached: cachedResolution,
    selected: selectedResolution,
  });

  wrap.appendChild(buildPreviewCard(app, connected, preview, capturePreview));
  if (!app.isHost) {
    wrap.appendChild(renderSessionPanel(app));
  }
  wrap.appendChild(buildDeviceAndQuickStart(app));
  return wrap;
}

function isDeviceConnected(app: App): boolean {
  if (app.isHost) {
    return app.state.hostStatus?.service.connected === true;
  }
  return app.state.remoteSession?.phase === "connected";
}

function sameCached(value: Resolution): boolean {
  return (
    cachedResolution !== null &&
    cachedResolution.width === value.width &&
    cachedResolution.height === value.height
  );
}

function buildPreviewCard(
  app: App,
  connected: boolean,
  preview: ReturnType<typeof resolvePreviewResolution>,
  capturePreview: CapturePreviewStatus,
): HTMLElement {
  const container = card({ className: "preview-card" });

  const meta = el("div", { class: "preview-meta" });
  const metaLeft = el("div", { class: "row" });
  metaLeft.appendChild(el("span", { class: "field-label", text: "分辨率" }));
  metaLeft.appendChild(el("span", { class: "mono preview-resolution-value", text: preview.label }));
  if (preview.cached) {
    metaLeft.appendChild(badge("缓存", "neutral"));
  }
  const metaRight = el("div", { class: "row" });
  metaRight.appendChild(el("span", { class: "field-label", text: "比例" }));
  metaRight.appendChild(el("span", { class: "mono small", text: ratioText(preview.ratio) }));
  metaRight.appendChild(badge(connected ? "在线" : "离线", connected ? "success" : "neutral"));
  append(meta, metaLeft, metaRight);
  container.appendChild(meta);

  const frame = el("div", { class: "preview-frame" });
  const stage = el("div", { class: "preview-stage" });
  stage.style.aspectRatio = `${preview.ratio.width} / ${preview.ratio.height}`;
  stage.style.maxWidth = `${Math.round(PREVIEW_MAX_HEIGHT * preview.aspectRatio)}px`;

  const wallpaper = el("img", {
    class: "preview-wallpaper",
    attrs: {
      src: WALLPAPER_URL,
      alt: "",
      draggable: "false",
      decoding: "async",
    },
  });
  stage.appendChild(wallpaper);

  // Live screen frames, when available, fill the same frame with cover cropping.
  const screenLayer = el("div", { class: "preview-screen", attrs: { hidden: true } });
  stage.appendChild(screenLayer);

  if (app.isHost && capturePreview.degraded) {
    const overlay = el("div", { class: "preview-state preview-degraded" });
    overlay.appendChild(el("div", { class: "preview-degraded-label", text: capturePreview.label }));
    if (capturePreview.detail) {
      overlay.appendChild(el("div", { class: "preview-degraded-detail", text: capturePreview.detail }));
    }
    stage.appendChild(overlay);
  } else if (!connected) {
    const remotePhase = app.state.remoteSession?.phase;
    const stateText = app.isHost
      ? "本地服务未连接"
      : remotePhase === "waiting"
        ? "等待对方"
        : remotePhase === "connecting" || remotePhase === "signaling"
          ? "连接中"
          : remotePhase === "failed"
            ? "会话失败"
            : "设备未连接";
    stage.appendChild(el("div", { class: "preview-state", text: stateText }));
  }
  frame.appendChild(stage);
  container.appendChild(frame);

  const controls = el("div", {
    class: "preview-controls",
    attrs: { role: "group", "aria-label": "画面控制" },
  });
  controls.appendChild(
    toggleControl("键盘", "键鼠可控", keyboardControl, (next) => {
      keyboardControl = next;
      writeFlag(KEYBOARD_KEY, next);
    }),
  );
  controls.appendChild(
    toggleControl("volume", "声音开启", audioEnabled, (next) => {
      audioEnabled = next;
      writeFlag(AUDIO_KEY, next);
    }),
  );
  controls.appendChild(
    actionControl("sliders", "采集参数", paramsOpen, () => {
      paramsOpen = !paramsOpen;
      app.render();
    }),
  );
  controls.appendChild(
    actionControl("assist", "远程协助", false, () => app.navigate("assist")),
  );
  container.appendChild(controls);

  if (paramsOpen) {
    container.appendChild(buildParamsPanel(app, preview));
  }
  return container;
}

function toggleControl(
  iconName: string,
  label: string,
  active: boolean,
  onChange: (next: boolean) => void,
): HTMLButtonElement {
  const node = el("button", {
    class: `control-btn${active ? " active" : ""}`,
    attrs: { type: "button", "aria-pressed": active ? "true" : "false" },
  });
  node.appendChild(icon(iconName, 16));
  node.appendChild(el("span", { class: "control-btn-label", text: label }));
  node.appendChild(el("span", { class: "control-btn-state", text: active ? "开" : "关" }));
  node.addEventListener("click", () => {
    const next = node.getAttribute("aria-pressed") !== "true";
    node.setAttribute("aria-pressed", next ? "true" : "false");
    node.classList.toggle("active", next);
    const stateNode = node.querySelector(".control-btn-state");
    if (stateNode) {
      stateNode.textContent = next ? "开" : "关";
    }
    onChange(next);
  });
  return node;
}

function actionControl(
  iconName: string,
  label: string,
  active: boolean,
  onClick: () => void,
): HTMLButtonElement {
  const node = el("button", {
    class: `control-btn${active ? " active" : ""}`,
    attrs: { type: "button", "aria-pressed": active ? "true" : "false" },
    on: { click: onClick },
  });
  node.appendChild(icon(iconName, 16));
  node.appendChild(el("span", { class: "control-btn-label", text: label }));
  if (label === "采集参数") {
    const chevron = icon("chevron", 13);
    chevron.classList.add("control-btn-chevron");
    node.appendChild(chevron);
  }
  return node;
}

function buildParamsPanel(
  app: App,
  preview: ReturnType<typeof resolvePreviewResolution>,
): HTMLElement {
  const panel = el("div", { class: "preview-params" });
  const select = el("select", {
    class: "select",
    attrs: { "aria-label": "预览分辨率" },
  });
  const currentKey = resolutionKey(preview.ratio);
  const options: Resolution[] = [];
  for (const item of RESOLUTION_PRESETS) {
    options.push(item);
  }
  if (!options.some((item) => resolutionKey(item) === currentKey)) {
    options.unshift(preview.ratio);
  }
  for (const item of options) {
    const option = el("option", {
      text: formatResolution(item),
      attrs: { value: resolutionKey(item) },
    });
    if (resolutionKey(item) === currentKey) {
      option.selected = true;
    }
    select.appendChild(option);
  }
  select.addEventListener("change", () => {
    const found = options.find((item) => resolutionKey(item) === select.value) ?? null;
    selectedResolution = found;
    saveSelectedResolution(found);
    app.render();
  });

  const fieldNode = el("div", { class: "field" });
  const selectId = "preview-resolution-select";
  select.id = selectId;
  fieldNode.appendChild(el("label", { text: "分辨率列表", attrs: { for: selectId } }));
  fieldNode.appendChild(select);
  panel.appendChild(fieldNode);

  const hint = el("div", { class: "preview-params-hint small muted" });
  hint.appendChild(
    el("span", {
      text: `设备分辨率 ${preview.label} · 当前画面比例 ${ratioText(preview.ratio)}`,
    }),
  );
  const reset = button("跟随设备", {
    variant: "ghost",
    small: true,
    icon: "refresh",
    onClick: () => {
      selectedResolution = null;
      saveSelectedResolution(null);
      app.render();
    },
  });
  reset.disabled = selectedResolution === null;
  hint.appendChild(reset);
  panel.appendChild(hint);
  return panel;
}

function buildDeviceAndQuickStart(app: App): HTMLElement {
  const grid = el("div", { class: "home-grid" });
  if (app.isHost) {
    const status = app.state.hostStatus;
    const identity = status?.service.identity;
    const login = status?.login;
    const deviceCard = card({
      title: "本机设备",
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
      ],
    });
    deviceCard.appendChild(
      el(
        "p",
        { class: identity ? "device-code" : "device-code placeholder" },
        identity ? formatDeviceCode(identity.deviceCode) : "— — — — — — — — —",
      ),
    );
    deviceCard.appendChild(
      kv([
        ["平台", status?.app.platform ?? "linux"],
        ["公钥指纹", el("span", { class: "mono", text: shortenFingerprint(identity?.fingerprint) })],
        ["服务状态", status?.service.connected ? "已连接" : "未连接"],
        ["服务器", login?.loggedIn ? login.serverUrl ?? "已登录" : "未登录"],
      ]),
    );
    grid.appendChild(deviceCard);
  } else {
    const session = app.state.session;
    const device = app.state.devices?.devices.find((item) => item.deviceName === session?.deviceName);
    const deviceCard = card({
      title: "设备",
      actions: [
        button("刷新", {
          variant: "secondary",
          icon: "refresh",
          small: true,
          onClick: () => {
            void app.refreshDevices();
            void app.refreshHealth();
          },
        }),
      ],
    });
    deviceCard.appendChild(
      el("p", { class: "device-code device-name-code", text: session?.deviceName || "Web 控制台" }),
    );
    deviceCard.appendChild(
      kv([
        ["设备码", device?.deviceCodeDisplay ?? "—"],
        ["平台", device?.platform ?? "—"],
        ["远程会话", app.state.remoteSession?.detail ?? "未连接"],
        [
          "会话到期",
          el("span", {
            class: "mono",
            attrs: { "data-countdown": session?.expiresAtUtc ?? "" },
            text: formatCountdown(session?.expiresAtUtc),
          }),
        ],
        ["服务器版本", app.state.health?.version ?? session?.serverVersion ?? "—"],
      ]),
    );
    grid.appendChild(deviceCard);
  }
  grid.appendChild(buildQuickStartCard(app));
  return grid;
}

function buildQuickStartCard(app: App): HTMLElement {
  const container = card({ title: "快速启动" });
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
    input.value =
      digits.length > 6
        ? `${digits.slice(0, 3)}-${digits.slice(3, 6)}-${digits.slice(6)}`
        : digits.length > 3
          ? `${digits.slice(0, 3)}-${digits.slice(3)}`
          : digits;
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
    if (app.isHost) {
      app.record("info", `已请求连接设备 ${formatDeviceCode(code)}。`);
      toast("宿主模式由本地 .NET 内核处理会话。", "info");
      return;
    }
    connect.disabled = true;
    void app
      .startRemoteSession(code)
      .catch((error: unknown) => {
        errorSlot.appendChild(formError(describeError(error)));
      })
      .finally(() => {
        connect.disabled = false;
      });
  });

  form.appendChild(field("设备码", input, "9 位数字"));
  form.appendChild(connect);
  form.appendChild(errorSlot);
  container.appendChild(form);
  return container;
}
