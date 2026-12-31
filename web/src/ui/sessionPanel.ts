import type { App } from "../app";
import { describeError, remoteSessionPhaseLabel } from "../app";
import type { RemoteSessionSnapshot } from "../types";
import { formatDeviceCode } from "../lib/format";
import { badge, button, card, formError, kv, toast } from "./components";
import { el } from "./dom";

const ACTIVE_PHASES: ReadonlyArray<RemoteSessionSnapshot["phase"]> = [
  "signaling",
  "waiting",
  "connecting",
  "connected",
];

/** Remote-session status card shared by the home and assist pages. */
export function renderSessionPanel(app: App): HTMLElement {
  const state = app.state.remoteSession;
  const phase = state?.phase ?? "idle";
  const tone =
    phase === "connected"
      ? "success"
      : phase === "failed"
        ? "danger"
        : phase === "waiting" || phase === "connecting" || phase === "signaling"
          ? "warning"
          : "neutral";

  const actions: HTMLElement[] = [];
  if (ACTIVE_PHASES.includes(phase)) {
    actions.push(
      button("挂断", {
        variant: "danger",
        icon: "logout",
        small: true,
        onClick: () => {
          void app.hangupRemoteSession().catch((error: unknown) => {
            toast(describeError(error), "err");
          });
        },
      }),
    );
  }

  const container = card({
    title: "远程会话",
    badges: [badge(remoteSessionPhaseLabel(phase), tone)],
    actions,
  });

  if (!state || phase === "idle") {
    container.appendChild(
      el("p", {
        class: "small muted",
        text: "在快速启动输入 9 位设备码发起会话；直连优先，失败时回落零知识中继。",
      }),
    );
  } else {
    const rows: Array<[string, string]> = [
      ["状态", state.detail || remoteSessionPhaseLabel(phase)],
      ["目标设备", state.hostDeviceCode ? formatDeviceCode(state.hostDeviceCode) : "—"],
      ["会话 ID", state.sessionId ? state.sessionId : "—"],
      ["连接方式", modeLabel(state.mode)],
      ["信令", state.signalingConnected ? "已连接" : "未连接"],
    ];
    if (state.sas) {
      rows.push(["SAS（人工核对）", state.sas]);
    }
    if (typeof state.rttMs === "number") {
      rows.push(["信令延迟", `${state.rttMs} ms`]);
    }
    rows.push(["加密帧", `${state.framesSent} 发送 / ${state.framesReceived} 接收`]);
    rows.push(["流量", `${formatBytes(state.bytesSent)} 发送 / ${formatBytes(state.bytesReceived)} 接收`]);

    const list = kv(
      rows.map(([label, value]) => [
        label,
        el("span", {
          class: label.startsWith("SAS") || label === "会话 ID" ? "mono" : "",
          text: value,
        }),
      ]),
    );
    container.appendChild(list);

    if (state.failureReason) {
      container.appendChild(formError(state.failureReason));
    }
  }

  container.appendChild(
    el("p", {
      class: "small muted",
      text: "真实双机 NAT 穿透与画面编码质量待人工验收。",
    }),
  );
  return container;
}

function modeLabel(mode: RemoteSessionSnapshot["mode"]): string {
  if (mode === "direct") {
    return "P2P 直连";
  }
  if (mode === "relay") {
    return "零知识中继";
  }
  return "直连优先";
}

function formatBytes(value: number): string {
  if (!Number.isFinite(value) || value <= 0) {
    return "0 B";
  }
  if (value < 1024) {
    return `${Math.round(value)} B`;
  }
  if (value < 1024 * 1024) {
    return `${(value / 1024).toFixed(1)} KB`;
  }
  return `${(value / (1024 * 1024)).toFixed(2)} MB`;
}
