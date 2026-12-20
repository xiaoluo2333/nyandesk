import type { App } from "../app";
import { describeError, uiVersion } from "../app";
import { buildWebRemoteUrl, formatDateTime, shortenFingerprint } from "../lib/format";
import { validateServerUrl } from "../lib/validation";
import {
  badge,
  button,
  card,
  checklist,
  emptyState,
  formError,
  humanBadge,
  kv,
  notice,
  statusPill,
  toast,
} from "../ui/components";
import { append, el } from "../ui/dom";
import { bullets } from "../ui/common";

export function renderSettings(app: App): HTMLElement {
  return app.isHost ? renderHostSettings(app) : renderRemoteSettings(app);
}

function renderHostSettings(app: App): HTMLElement {
  const wrap = el("div", { class: "stack" });
  const status = app.state.hostStatus;
  const login = status?.login;
  const health = app.state.health;

  wrap.appendChild(buildWebRemoteCard(app));

  const server = card({
    title: "服务器",
    subtitle: "地址、登录状态与健康检查",
    badges: login?.loggedIn ? [badge("已登录", "success")] : [badge("未登录", "neutral")],
    actions: [
      button("检查服务器", {
        variant: "secondary",
        icon: "server",
        small: true,
        onClick: () => {
          const url = login?.serverUrl ?? "http://127.0.0.1:8787";
          void app.checkHealth(url);
        },
      }),
      button("退出登录", {
        variant: "ghost",
        small: true,
        icon: "logout",
        onClick: () => {
          void app.hostLogout().catch((error: unknown) => toast(describeError(error), "err"));
        },
      }),
    ],
  });

  if (!login?.loggedIn) {
    server.appendChild(
      emptyState("server", "尚未登录服务器", "在首页输入服务器地址与 114 位服务器密钥即可登录。"),
    );
  } else {
    server.appendChild(
      kv([
        ["服务器地址", el("span", { class: "mono", text: login.serverUrl ?? "—" })],
        ["密钥掩码", el("span", { class: "mono", text: login.keyMasked ?? "—" })],
        ["密钥指纹", el("span", { class: "mono", text: shortenFingerprint(login.keyFingerprint) })],
        ["登录时间", el("span", { text: formatDateTime(login.updatedAtUtc) })],
        [
          "健康状态",
          health
            ? statusPill(health.reachable ? "ok" : "bad", health.reachable ? `可达 · ${health.version ?? ""}` : "不可达")
            : statusPill("idle", "未检查"),
        ],
      ]),
    );
    if (health?.reachable) {
      server.appendChild(
        el("p", {
          class: "tiny dim",
          text: `协议 ${health.protocol ?? "nd/1"} · 数据面 ${health.dataPlaneTransport ?? "websocket"} · 服务器时间 ${formatDateTime(health.serverTimeUtc)}`,
        }),
      );
    } else if (health && !health.reachable) {
      server.appendChild(formError(health.error ?? "服务器不可达。"));
    }
  }
  wrap.appendChild(server);

  const appearance = card({
    title: "外观",
    subtitle: "与 Windows 端保持同一套暗色基调",
    badges: [badge("深色 · 固定", "accent")],
  });
  appearance.appendChild(
    kv([
      ["主题", "深色（#08080D 背景 / #8B7CFF 强调色）"],
      ["字体", "系统字体栈 + 等宽数字"],
      ["动效", "遵循 prefers-reduced-motion"],
    ]),
  );
  const appearanceNote = el("div", { class: "row" });
  appearanceNote.appendChild(humanBadge());
  appearanceNote.appendChild(
    el("span", { class: "small muted", text: "跟随系统主题与浅色模式尚未实现，不会禁用现有功能。" }),
  );
  appearance.appendChild(appearanceNote);
  wrap.appendChild(appearance);

  const security = card({
    title: "安全",
    subtitle: "与 Spec、Windows 端一致的边界",
    badges: [badge("E2EE", "success"), badge("零内核驱动", "success")],
  });
  security.appendChild(
    bullets([
      "设备私钥由本地服务持有，WebView 不读取、不缓存私钥。",
      "服务器密钥只交给本地服务校验；界面仅显示掩码与 SHA-256 指纹。",
      "数据面端到端加密，优先 P2P 直连；仅直连失败时回落零知识中继，只转发密文。",
      "二维码与设备绑定保持移除；登录只使用服务器密钥。",
      "默认无遥测、无 CDN、无第三方分析。",
    ]),
  );
  wrap.appendChild(security);

  const runtime = card({
    title: "宿主与服务",
    subtitle: "Linux WebView 宿主 + 本地 IPC",
    badges: [badge("WebView2 / WebKitGTK", "accent")],
  });
  runtime.appendChild(
    kv([
      ["宿主版本", status?.app.version ?? "—"],
      ["界面版本", status?.app.uiVersion ?? uiVersion()],
      ["运行平台", status?.app.platform ?? "linux"],
      ["IPC 套接字", el("span", { class: "mono", text: status?.app.socketPath ?? "—" })],
      ["数据目录", el("span", { class: "mono", text: status?.app.dataDirectory ?? "—" })],
      ["前端资源", el("span", { class: "mono", text: status?.app.webRoot ?? "—" })],
    ]),
  );
  wrap.appendChild(runtime);

  wrap.appendChild(
    card(
      {
        title: "人机协同验证项",
        subtitle: "未验证项在界面标记，不隐藏、不禁用。",
        badges: [badge("待人工验收", "warning")],
      },
      checklist([
        {
          title: "SAS 六位码人工比对",
          description: "连接建立时的短认证字符串需要人工比对，当前尚未接入会话。",
          badge: humanBadge(),
        },
        {
          title: "Wayland 窗口置顶",
          description: "X11 与 Wayland 行为不同，需要在云桌面与真机分别验证。",
          badge: humanBadge(),
        },
        {
          title: "托盘常驻",
          description: "Linux 宿主使用 GTK 状态图标，桌面环境差异较大。",
          badge: humanBadge(),
        },
        {
          title: "Linux 采集预览",
          description: "采集管线仍在 M2，界面不提供预览入口。",
          badge: humanBadge(),
        },
        {
          title: "Web 远程界面 HTTPS 部署",
          description: "反向代理 + TLS 下的 Cookie Secure 与 CSP 需要真实验证。",
          badge: humanBadge(),
        },
      ]),
    ),
  );

  wrap.appendChild(buildDiagnosticsCard(app));
  return wrap;
}

function buildWebRemoteCard(app: App): HTMLElement {
  const login = app.state.hostStatus?.login;
  const initial = login?.serverUrl ?? "http://127.0.0.1:8787";

  const container = card({
    title: "连接到 Web 远程界面",
    subtitle: "同一套前端由服务器托管，可在任意浏览器打开；不再为 Linux 单独维护原生 UI。",
    badges: [badge("已实现", "success"), humanBadge()],
  });

  const urlInput = el("input", {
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

  const preview = el("span", { class: "mono tiny", text: buildWebRemoteUrl(initial) || "—" });
  const previewWrap = el("div", { class: "notice accent" });
  previewWrap.appendChild(el("div", { class: "stack", attrs: { style: "gap:2px" } }));
  const previewInner = previewWrap.firstElementChild as HTMLElement;
  previewInner.appendChild(el("span", { class: "small muted", text: "将打开的地址" }));
  previewInner.appendChild(preview);

  let errorSlot = el("div", { class: "stack" });

  urlInput.addEventListener("input", () => {
    const url = buildWebRemoteUrl(urlInput.value);
    preview.textContent = url || "服务器地址无效";
  });

  const open = (): void => {
    errorSlot.replaceChildren();
    const check = validateServerUrl(urlInput.value);
    if (!check.ok) {
      errorSlot.appendChild(formError(check.message ?? "服务器地址无效。"));
      return;
    }
    const target = buildWebRemoteUrl(urlInput.value);
    void app.openWebRemote(target).catch((error: unknown) => {
      errorSlot.appendChild(formError(describeError(error)));
    });
  };

  const actions = el("div", { class: "row" });
  actions.appendChild(button("打开 Web 远程界面", { variant: "primary", icon: "globe", onClick: open }));
  actions.appendChild(
    button("复制链接", {
      variant: "secondary",
      icon: "copy",
      onClick: () => {
        const target = buildWebRemoteUrl(urlInput.value);
        if (!target) {
          errorSlot.replaceChildren(formError("服务器地址无效。"));
          return;
        }
        void app.copy(target, "Web 远程链接");
      },
    }),
  );

  container.appendChild(urlInput);
  container.appendChild(previewWrap);
  container.appendChild(actions);
  container.appendChild(errorSlot);
  container.appendChild(
    notice(
      "远程界面沿用服务器密钥与设备身份体系：登录需要「已登录设备名 + 114 位服务器密钥」，成功后写入 HttpOnly、SameSite=Strict Cookie，绝对 4 小时过期；每 IP 每分钟最多 5 次尝试。",
      "accent",
    ),
  );
  return container;
}

function buildDiagnosticsCard(app: App): HTMLElement {
  const container = card({
    title: "诊断",
    subtitle: "复制脱敏后的界面与宿主信息，便于提交 Issue。",
    actions: [
      button("复制诊断信息", {
        variant: "secondary",
        icon: "copy",
        small: true,
        onClick: () => {
          const payload = {
            uiMode: "host",
            uiVersion: uiVersion(),
            app: app.state.hostStatus?.app,
            serviceConnected: app.state.hostStatus?.service.connected ?? false,
            loggedIn: app.state.hostStatus?.login.loggedIn ?? false,
            health: app.state.health,
            now: new Date().toISOString(),
          };
          void app.copy(JSON.stringify(payload, null, 2), "诊断信息");
        },
      }),
    ],
  });
  container.appendChild(
    el("p", {
      class: "small muted",
      text: "不包含服务器密钥、私钥、验证码或屏幕内容。",
    }),
  );
  return container;
}

function renderRemoteSettings(app: App): HTMLElement {
  const wrap = el("div", { class: "stack" });
  const session = app.state.session;
  const health = app.state.health;

  const sessionCard = card({
    title: "Web 会话",
    subtitle: "服务端会话表持有；浏览器只保存不透明 Cookie",
    badges: [badge("HttpOnly", "success"), badge("SameSite=Strict", "success")],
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
      ["登录设备名", session?.deviceName ?? "—"],
      [
        "剩余时间",
        el("span", {
          class: "mono",
          attrs: { "data-countdown": session?.expiresAtUtc ?? "" },
          text: "—",
        }),
      ],
      ["绝对过期", formatDateTime(session?.expiresAtUtc)],
      ["服务器版本", health?.version ?? session?.serverVersion ?? "—"],
    ]),
  );
  sessionCard.appendChild(
    notice("会话不做滑动续期；到期后必须重新使用服务器密钥登录。", "accent"),
  );
  wrap.appendChild(sessionCard);

  const server = card({
    title: "服务器",
    subtitle: window.location.origin,
    badges: [health?.reachable ? badge("可达", "success") : badge("检查中", "neutral")],
    actions: [
      button("重新检查", {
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
        ["产品", health.product ?? "NyanDesk"],
        ["版本", health.version ?? "—"],
        ["协议", health.protocol ?? "nd/1"],
        ["数据面", health.dataPlaneTransport ?? "websocket"],
        ["QUIC", health.quicSupported ? "可用" : health.quicReason ?? "不可用"],
        ["服务器时间", formatDateTime(health.serverTimeUtc)],
      ]),
    );
  } else if (health && !health.reachable) {
    server.appendChild(formError(health.error ?? "服务器不可达。"));
  } else {
    server.appendChild(el("p", { class: "small muted", text: "正在检查…" }));
  }
  wrap.appendChild(server);

  const security = card({
    title: "安全",
    subtitle: "零知识中转与端到端加密",
    badges: [badge("E2EE", "success"), badge("零知识中继", "success")],
  });
  security.appendChild(
    bullets([
      "服务器只保存设备公钥、设备码与审计元数据，不接触屏幕内容。",
      "Web 登录使用服务器密钥，失败响应不区分设备名与密钥错误。",
      "登录失败按 IP 限流，5 次/分钟并指数退避。",
      "页面无第三方脚本、字体、统计与 CDN 依赖。",
      "二维码与设备绑定保持移除状态。",
    ]),
  );
  wrap.appendChild(security);

  wrap.appendChild(
    card(
      {
        title: "人机协同验证项",
        subtitle: "未验证项在界面标记，不隐藏、不禁用。",
        badges: [badge("待人工验收", "warning")],
      },
      checklist([
        {
          title: "TOTP 二次因子",
          description: "服务器密钥登录已可用；TOTP 尚未接入，界面不提供假开关。",
          badge: humanBadge(),
        },
        {
          title: "远程会话与画质",
          description: "会话建立、审批、WebCodecs 播放属于 M4；入口保留且会明确提示。",
          badge: humanBadge(),
        },
        {
          title: "HTTPS 与反向代理",
          description: "公网部署需要 TLS；Secure Cookie 与 CSP 需在反向代理后复验。",
          badge: humanBadge(),
        },
      ]),
    ),
  );

  const diagnostics = card({
    title: "诊断",
    subtitle: "复制脱敏信息",
    actions: [
      button("复制", {
        variant: "secondary",
        icon: "copy",
        small: true,
        onClick: () => {
          const payload = {
            uiMode: "remote",
            uiVersion: uiVersion(),
            origin: window.location.origin,
            deviceName: session?.deviceName,
            expiresAtUtc: session?.expiresAtUtc,
            health,
            now: new Date().toISOString(),
          };
          void app.copy(JSON.stringify(payload, null, 2), "诊断信息");
        },
      }),
    ],
  });
  wrap.appendChild(diagnostics);
  return wrap;
}
