import type { App } from "../app";
import { describeError } from "../app";
import { formatDeviceCode, shortenFingerprint } from "../lib/format";
import { validateDeviceCode } from "../lib/validation";
import {
  badge,
  button,
  card,
  emptyState,
  field,
  formError,
  kv,
  toast,
} from "../ui/components";
import { append, clear, el } from "../ui/dom";
import { renderSessionPanel } from "../ui/sessionPanel";

export function renderAssist(app: App): HTMLElement {
  const wrap = el("div", { class: "stack" });
  wrap.appendChild(buildQuickConnectCard(app));
  if (!app.isHost) {
    wrap.appendChild(renderSessionPanel(app));
  }
  wrap.appendChild(buildDeviceCard(app));
  wrap.appendChild(buildConnectionPlanCard(app));
  return wrap;
}

function buildQuickConnectCard(app: App): HTMLElement {
  const container = card({ title: "开始协助" });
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

function buildDeviceCard(app: App): HTMLElement {
  if (app.isHost) {
    const status = app.state.hostStatus;
    const identity = status?.service.identity;
    const container = card({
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
      container.appendChild(emptyState("devices", "暂无设备码", status?.service.error ?? "本地服务未连接。"));
      return container;
    }
    container.appendChild(
      el("p", { class: "device-code", text: formatDeviceCode(identity.deviceCode) }),
    );
    container.appendChild(
      kv([
        ["设备码", el("span", { class: "mono", text: identity.deviceCodeDisplay })],
        ["公钥指纹", el("span", { class: "mono", text: shortenFingerprint(identity.fingerprint) })],
      ]),
    );
    return container;
  }

  const devices = app.state.devices;
  const container = card({
    title: "已注册设备",
    badges: [badge(devices ? `${devices.count} 台` : "加载中", "accent")],
    actions: [
      button("全部", {
        variant: "ghost",
        small: true,
        onClick: () => app.navigate("devices"),
      }),
    ],
  });
  if (app.state.devicesError) {
    container.appendChild(formError(app.state.devicesError));
  } else if (!devices) {
    container.appendChild(emptyState("devices", "正在读取…", ""));
  } else if (devices.devices.length === 0) {
    container.appendChild(emptyState("devices", "暂无设备", "被控端登录后显示在这里。"));
  } else {
    const list = el("div", { class: "device-list" });
    for (const device of devices.devices.slice(0, 4)) {
      const row = el("div", { class: "device-row" });
      const left = el("div", { class: "stack-tight" });
      left.appendChild(el("div", { class: "device-name", text: device.deviceName || "未命名设备" }));
      left.appendChild(
        el("div", {
          class: "device-meta",
          text: `${device.deviceCodeDisplay} · ${device.platform || "未知平台"}`,
        }),
      );
      row.appendChild(left);
      row.appendChild(
        el("div", { class: "device-meta", text: shortenFingerprint(device.fingerprint, 12, 4) }),
      );
      append(row, badge("已注册", "success"));
      list.appendChild(row);
    }
    container.appendChild(list);
  }
  return container;
}

function buildConnectionPlanCard(app: App): HTMLElement {
  const plan = app.transport.connectionPlan;
  const container = card({ title: "连接方式" });
  const items: Array<[string, string]> = [
    ["优先级", plan.directFirst ? "直连优先" : "中继优先"],
    ["兜底", plan.relayFallback ? "零知识中继" : "不回落"],
  ];
  for (const candidate of plan.candidates) {
    items.push([
      candidate.label,
      candidate.mode === "direct" ? "P2P 直连" : candidate.zeroKnowledge ? "仅转发密文" : "中继",
    ]);
  }
  container.appendChild(kv(items));
  return container;
}
