import type { App } from "../app";
import { describeError } from "../app";
import type { DeviceSummary } from "../types";
import { formatDeviceCode, shortenFingerprint } from "../lib/format";
import { validateServerUrl } from "../lib/validation";
import {
  badge,
  button,
  card,
  emptyState,
  formError,
  humanBadge,
  notice,
  stat,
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
    subtitle: "来自 Unix 域套接字上的 IPC；界面上不读取私钥。",
    badges: [badge("Linux · 被控端", "accent")],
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
      emptyState(
        "devices",
        "未读取到本机身份",
        status?.service.error ?? "请启动 NyanDesk.Service 后刷新。",
      ),
    );
  } else {
    local.appendChild(
      el("p", { class: "device-code", text: formatDeviceCode(identity.deviceCode) }),
    );
    const stats = el("div", { class: "stat-row" });
    stats.appendChild(stat("设备码", el("span", { class: "mono", text: identity.deviceCodeDisplay })));
    stats.appendChild(stat("指纹", el("span", { class: "mono", text: shortenFingerprint(identity.fingerprint) })));
    stats.appendChild(stat("碰撞计数", el("span", { class: "mono", text: String(identity.collisionCounter) })));
    local.appendChild(stats);
  }
  wrap.appendChild(local);

  const serverDevices = card({
    title: "服务器设备列表",
    subtitle: "设备列表由服务端持有，经 Web 远程界面展示。",
    badges: [humanBadge()],
  });

  serverDevices.appendChild(
    notice(
      "本机外壳通过 IPC 只读取自身身份；跨设备列表与在线状态在 Web 远程界面中查看，避免在本地复制一套业务逻辑。",
      "accent",
    ),
  );

  const serverUrl = login?.serverUrl ?? "http://127.0.0.1:8787";
  const urlCheck = validateServerUrl(serverUrl);
  const remoteUrl = urlCheck.ok ? `${serverUrl.replace(/\/+$/, "")}/app/` : "";

  const actions = el("div", { class: "row" });
  actions.appendChild(
    button("打开 Web 远程界面", {
      variant: "primary",
      icon: "globe",
      onClick: () => {
        if (!remoteUrl) {
          app.record("warn", "请先在设置中配置有效的服务器地址。");
          return;
        }
        void app.openWebRemote(remoteUrl).catch((error: unknown) => {
          app.record("err", describeError(error));
        });
      },
    }),
  );
  actions.appendChild(
    button("复制链接", {
      variant: "secondary",
      icon: "copy",
      onClick: () => {
        if (remoteUrl) {
          void app.copy(remoteUrl, "Web 远程链接");
        }
      },
    }),
  );
  serverDevices.appendChild(actions);
  serverDevices.appendChild(
    el("p", { class: "tiny dim", text: remoteUrl || "尚未配置有效的服务器地址。" }),
  );
  wrap.appendChild(serverDevices);
  return wrap;
}

function renderRemoteDevices(app: App): HTMLElement {
  const wrap = el("div", { class: "stack" });
  const devices = app.state.devices;

  const container = card({
    title: "已注册设备",
    subtitle: devices ? `共 ${devices.count} 台 · 数据来自服务端设备表` : "正在读取设备表…",
    badges: [badge("服务端数据", "accent")],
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
  const searchIcon = el("span", { class: "sr-only", text: "搜索" });
  searchBox.appendChild(searchIcon);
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
          devices.devices.length === 0 ? "还没有已注册设备" : "没有匹配的设备",
          devices.devices.length === 0
            ? "被控端用服务器密钥登录后，设备会出现在这里。"
            : "换一个关键词试试。",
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

  container.appendChild(
    notice("设备在线状态与远程会话将在 M4 接入；当前列表仅反映注册信息。", "accent"),
  );
  wrap.appendChild(container);
  return wrap;
}

function deviceRow(device: DeviceSummary, app: App): HTMLElement {
  const row = el("div", { class: "device-row" });

  const left = el("div", { class: "stack", attrs: { style: "gap:2px;min-width:0" } });
  const name = el("div", { class: "device-name" });
  append(name, device.deviceName || "未命名设备");
  left.appendChild(name);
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
