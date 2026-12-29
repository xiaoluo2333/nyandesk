import type { App } from "../app";
import { describeError } from "../app";
import type { DeviceSummary } from "../types";
import { buildWebRemoteUrl, formatDeviceCode, shortenFingerprint } from "../lib/format";
import { validateServerUrl } from "../lib/validation";
import {
  badge,
  button,
  card,
  emptyState,
  formError,
  kv,
} from "../ui/components";
import { append, el } from "../ui/dom";

export function renderDevices(app: App): HTMLElement {
  return app.isHost ? renderHostDevices(app) : renderRemoteDevices(app);
}

function renderHostDevices(app: App): HTMLElement {
  const wrap = el("div", { class: "stack" });
  const status = app.state.hostStatus;
  const identity = status?.service.identity;
  const login = status?.login;

  const local = card({
    title: "本机设备",
    badges: [badge(status?.service.connected ? "在线" : "离线", status?.service.connected ? "success" : "neutral")],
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

  if (!identity) {
    local.appendChild(
      emptyState("devices", "未读取到设备身份", status?.service.error ?? "本地服务未连接。"),
    );
  } else {
    local.appendChild(el("p", { class: "device-code", text: formatDeviceCode(identity.deviceCode) }));
    local.appendChild(
      kv([
        ["设备码", el("span", { class: "mono", text: identity.deviceCodeDisplay })],
        ["公钥指纹", el("span", { class: "mono", text: shortenFingerprint(identity.fingerprint) })],
        ["碰撞计数", el("span", { class: "mono", text: String(identity.collisionCounter) })],
      ]),
    );
  }
  wrap.appendChild(local);

  const serverUrl = login?.serverUrl ?? "";
  const urlCheck = validateServerUrl(serverUrl);
  const remoteUrl = urlCheck.ok ? buildWebRemoteUrl(serverUrl) : "";

  const openButton = button("打开", {
    variant: "primary",
    icon: "globe",
    small: true,
    onClick: () => {
      if (!remoteUrl) {
        app.record("warn", "请先在设置中配置服务器地址。");
        return;
      }
      void app.openWebRemote(remoteUrl).catch((error: unknown) => {
        app.record("err", describeError(error));
      });
    },
  });
  openButton.disabled = !remoteUrl;
  const copyButton = button("复制链接", {
    variant: "secondary",
    icon: "copy",
    small: true,
    onClick: () => {
      if (remoteUrl) {
        void app.copy(remoteUrl, "Web 远程链接");
      }
    },
  });
  copyButton.disabled = !remoteUrl;

  const remoteCard = card({
    title: "Web 远程界面",
    badges: [login?.loggedIn ? badge("已登录", "success") : badge("未登录", "neutral")],
    actions: [openButton, copyButton],
  });
  remoteCard.appendChild(
    kv([
      ["服务器地址", el("span", { class: "mono", text: login?.serverUrl ?? "—" })],
      ["远程地址", el("span", { class: "mono", text: remoteUrl || "—" })],
    ]),
  );
  wrap.appendChild(remoteCard);
  wrap.appendChild(
    el("p", { class: "empty-hint small muted", text: "跨设备列表在 Web 远程界面查看。" }),
  );
  return wrap;
}

function renderRemoteDevices(app: App): HTMLElement {
  const wrap = el("div", { class: "stack" });
  const devices = app.state.devices;

  const container = card({
    title: "设备列表",
    badges: [badge(devices ? `${devices.count} 台` : "加载中", "accent")],
    actions: [
      button("刷新", {
        variant: "secondary",
        icon: "refresh",
        small: true,
        onClick: () => void app.refreshDevices(),
      }),
    ],
  });

  const search = el("input", {
    class: "input",
    attrs: {
      type: "search",
      placeholder: "搜索设备名、设备码或平台",
      "aria-label": "搜索设备",
    },
  });
  const searchBox = el("div", { class: "search" });
  searchBox.appendChild(search);
  container.appendChild(searchBox);

  if (app.state.devicesError) {
    container.appendChild(formError(app.state.devicesError));
  }

  const listHost = el("div", { class: "device-list" });
  container.appendChild(listHost);

  const paint = (filter: string): void => {
    listHost.replaceChildren();
    if (!devices) {
      return;
    }
    const needle = filter.trim().toLowerCase();
    const filtered = devices.devices.filter((device) => {
      if (!needle) {
        return true;
      }
      return (
        device.deviceName.toLowerCase().includes(needle) ||
        device.deviceCode.includes(needle.replace(/\D/g, "")) ||
        device.platform.toLowerCase().includes(needle)
      );
    });

    if (filtered.length === 0) {
      listHost.appendChild(
        emptyState(
          "search",
          devices.devices.length === 0 ? "暂无设备" : "暂无匹配设备",
          devices.devices.length === 0 ? "被控端登录后显示在这里。" : "换一个关键词。",
        ),
      );
      return;
    }

    for (const device of filtered) {
      listHost.appendChild(deviceRow(device, app));
    }
  };

  search.addEventListener("input", () => paint(search.value));
  paint("");

  wrap.appendChild(container);
  return wrap;
}

function deviceRow(device: DeviceSummary, app: App): HTMLElement {
  const row = el("div", { class: "device-row" });

  const left = el("div", { class: "stack-tight" });
  left.appendChild(el("div", { class: "device-name", text: device.deviceName || "未命名设备" }));
  left.appendChild(
    el("div", {
      class: "device-meta",
      text: `${formatDeviceCode(device.deviceCode)} · ${device.platform || "未知平台"}`,
    }),
  );
  row.appendChild(left);

  row.appendChild(
    el("div", { class: "device-meta", text: shortenFingerprint(device.fingerprint, 14, 4) }),
  );

  const actions = el("div", { class: "row" });
  actions.appendChild(
    button("复制设备码", {
      variant: "ghost",
      small: true,
      icon: "copy",
      onClick: () => void app.copy(device.deviceCodeDisplay, "设备码"),
    }),
  );
  row.appendChild(actions);
  return row;
}
