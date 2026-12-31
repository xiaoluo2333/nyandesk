import {
  base64Decode,
  base64UrlDecode,
  bytesEqual,
  utf8Encode,
} from "./bytes";
import { deriveDeviceCode, normalizeDeviceCode } from "./deviceCode";
import { createEphemeralIdentity, type EphemeralIdentity } from "./identity";
import {
  KernelProtocolError,
  NdHs2Handshake,
  SecureChannel,
  type DecodedSecureFrame,
} from "./ndhs2";
import {
  FrameType,
  SignalClient,
  encodeControl,
  type SignalHelloAck,
  type SignalPeerPayload,
  type WebSocketLike,
} from "./signaling";
import { WebSocketTransport, type MessageTransport } from "./transports";
import {
  DirectWebRtcAttempt,
  type RtcIceCandidateInitLike,
  type RtcPeerConnectionFactory,
  type RtcSessionDescriptionLike,
} from "./webrtc";

export type SessionPhase =
  | "idle"
  | "signaling"
  | "waiting"
  | "connecting"
  | "connected"
  | "disconnected"
  | "failed";

export type SessionMode = "direct" | "relay";

export interface RemoteSessionSnapshot {
  phase: SessionPhase;
  detail: string;
  hostDeviceCode: string;
  sessionId?: string;
  controllerDeviceCode?: string;
  mode?: SessionMode;
  sas?: string;
  signalingConnected: boolean;
  rttMs?: number;
  framesSent: number;
  framesReceived: number;
  bytesSent: number;
  bytesReceived: number;
  failureReason?: string;
}

export interface WebKernelSessionOptions {
  origin?: string;
  fetchImpl?: typeof fetch;
  webSocketFactory?: (url: string) => WebSocketLike;
  peerConnectionFactory?: RtcPeerConnectionFactory | null;
  signalTimeoutMs?: number;
  pingIntervalMs?: number;
  pingTimeoutMs?: number;
  waitTimeoutMs?: number;
  pollIntervalMs?: number;
  answerGraceMs?: number;
  directTimeoutMs?: number;
  iceGatherTimeoutMs?: number;
  handshakeTimeoutMs?: number;
  relayRetryIntervalMs?: number;
  keepaliveIntervalMs?: number;
  onLog?: (level: "info" | "warn" | "error", message: string) => void;
  onFrame?: (frame: DecodedSecureFrame) => void;
}

interface WebSessionTicket {
  sessionId: string;
  state: number;
  token: string;
  expiresAtUtc: string;
  hostOnline: boolean;
  serverTimeUtc: string;
  controllerDeviceCode: string;
  controllerDeviceCodeDisplay?: string;
  signalToken?: string;
  signalTokenExpiresAtUtc?: string;
  hostPublicKey?: string;
  hostCollisionCounter?: number;
}

interface RelayTokenInfo {
  token: string;
  relayUrl?: string | null;
  expiresAtUtc?: string;
}

interface WebSessionStateView {
  sessionId: string;
  state: number;
  hostOnline?: boolean;
}

const PHASE_ACTIVE: SessionPhase[] = ["signaling", "waiting", "connecting", "connected"];

class KernelHttpError extends Error {
  readonly status: number;
  readonly code: string;

  constructor(status: number, code: string, message: string) {
    super(message);
    this.name = "KernelHttpError";
    this.status = status;
    this.code = code;
  }
}

/**
 * Browser remote-console session state machine:
 * web-session HTTP -> /signal HELLO/PING/PONG -> direct WebRTC attempt ->
 * zero-knowledge relay fallback -> ND-HS/2 E2EE channel.
 */
export class WebKernelSession {
  private readonly options: WebKernelSessionOptions;
  private readonly listeners = new Set<(state: RemoteSessionSnapshot) => void>();
  private snapshot: RemoteSessionSnapshot = {
    phase: "idle",
    detail: "未连接",
    hostDeviceCode: "",
    signalingConnected: false,
    framesSent: 0,
    framesReceived: 0,
    bytesSent: 0,
    bytesReceived: 0,
  };

  private generation = 0;
  private identity: EphemeralIdentity | null = null;
  private sessionId = "";
  private sessionToken = "";
  private controllerDeviceCode = "";
  private signal: SignalClient | null = null;
  private direct: DirectWebRtcAttempt | null = null;
  private relayTransport: MessageTransport | null = null;
  private activeTransport: MessageTransport | null = null;
  private channel: SecureChannel | null = null;
  private expectedPeerKey: Uint8Array | null = null;
  private relayStarting = false;
  private answerApplied = false;
  private closing = false;

  private pingTimer: ReturnType<typeof setInterval> | null = null;
  private pollTimer: ReturnType<typeof setInterval> | null = null;
  private waitTimer: ReturnType<typeof setTimeout> | null = null;
  private answerGraceTimer: ReturnType<typeof setTimeout> | null = null;
  private keepaliveTimer: ReturnType<typeof setInterval> | null = null;
  private handshakeRetryTimer: ReturnType<typeof setInterval> | null = null;

  constructor(options: WebKernelSessionOptions = {}) {
    this.options = options;
  }

  getState(): RemoteSessionSnapshot {
    return { ...this.snapshot };
  }

  subscribe(listener: (state: RemoteSessionSnapshot) => void): () => void {
    this.listeners.add(listener);
    return () => {
      this.listeners.delete(listener);
    };
  }

  async connect(request: { hostDeviceCode: string; permission?: string }): Promise<void> {
    const hostCode = normalizeDeviceCode(request.hostDeviceCode);
    if (!hostCode) {
      throw new Error("设备码无效。");
    }
    if (PHASE_ACTIVE.includes(this.snapshot.phase)) {
      throw new Error("已有进行中的会话。");
    }

    const generation = ++this.generation;
    this.resetRuntime();
    this.update({
      phase: "signaling",
      detail: "正在建立信令连接",
      hostDeviceCode: hostCode,
      sessionId: undefined,
      controllerDeviceCode: undefined,
      mode: undefined,
      sas: undefined,
      signalingConnected: false,
      rttMs: undefined,
      framesSent: 0,
      framesReceived: 0,
      bytesSent: 0,
      bytesReceived: 0,
      failureReason: undefined,
    });

    try {
      let ticket: WebSessionTicket | null = null;
      for (let attempt = 0; attempt < 3; attempt++) {
        const identity = createEphemeralIdentity();
        this.identity = identity;
        try {
          ticket = await this.createWebSession(
            identity,
            hostCode,
            request.permission ?? "control",
          );
          break;
        } catch (error) {
          if (error instanceof KernelHttpError && error.status === 409 && attempt < 2) {
            continue;
          }
          throw error;
        }
      }
      if (!ticket) {
        throw new Error("无法创建远程会话。");
      }
      if (generation !== this.generation) {
        return;
      }
      const identity = this.identity;
      if (!identity) {
        throw new Error("缺少会话身份。");
      }
      if (ticket.controllerDeviceCode && ticket.controllerDeviceCode !== identity.deviceCode) {
        throw new Error("服务器返回的控制器身份不匹配。");
      }

      // Pin the host identity announced by the control plane to the 9-digit
      // device code the user typed, so the server or relay cannot substitute
      // its own key during the ND-HS/2 handshake.
      const hostKey = parsePeerKey(ticket.hostPublicKey);
      if (ticket.hostPublicKey && !hostKey) {
        throw new Error("服务器返回的主机公钥无效。");
      }
      if (hostKey) {
        const derivedHostCode = deriveDeviceCode(hostKey, ticket.hostCollisionCounter ?? 0);
        if (derivedHostCode !== hostCode) {
          throw new Error("主机公钥与设备码不匹配。");
        }
        this.expectedPeerKey = hostKey;
      }

      this.sessionId = ticket.sessionId;
      this.sessionToken = ticket.token;
      this.controllerDeviceCode = ticket.controllerDeviceCode || identity.deviceCode;
      this.update({
        sessionId: this.sessionId,
        controllerDeviceCode: this.controllerDeviceCode,
        detail: "信令连接中",
      });

      let signalToken = ticket.signalToken;
      if (!signalToken) {
        signalToken = await this.issueSignalToken(identity);
      }
      if (generation !== this.generation) {
        return;
      }

      await this.openSignal(generation, signalToken, identity);
      if (generation !== this.generation) {
        return;
      }

      this.startPingLoop(generation);
      const direct = await this.createDirectAttempt(generation);
      if (generation !== this.generation) {
        direct?.close();
        return;
      }
      this.direct = direct;

      this.sendPeer("session.request", {
        sessionId: this.sessionId,
        permission: request.permission ?? "control",
        controllerDeviceCode: this.controllerDeviceCode,
        controllerPublicKey: identity.publicKeyBase64Url,
        offer: direct?.offer ?? null,
      });

      this.update({ phase: "waiting", detail: "等待对方确认" });
      this.startPolling(generation);
      this.waitTimer = setTimeout(() => {
        if (generation === this.generation && this.snapshot.phase === "waiting") {
          this.failWith("等待对方响应超时。");
        }
      }, this.options.waitTimeoutMs ?? 60_000);
    } catch (error) {
      if (generation === this.generation) {
        this.failWith(errorMessage(error));
      }
      throw error;
    }
  }

  async hangup(reason = "已挂断"): Promise<void> {
    const wasActive = PHASE_ACTIVE.includes(this.snapshot.phase);
    if (!wasActive && this.snapshot.phase !== "failed" && this.snapshot.phase !== "disconnected") {
      return;
    }

    const generation = ++this.generation;
    const signal = this.signal;
    const channel = this.channel;
    const transport = this.activeTransport;
    try {
      if (signal?.isOpen) {
        signal.sendPeer(this.snapshot.hostDeviceCode, "session.hangup", {
          sessionId: this.sessionId,
          reason,
        });
      }
    } catch {
      // Signaling may already be gone.
    }
    try {
      if (channel && transport) {
        const frame = await channel.encrypt(FrameType.Disconnect, new Uint8Array(0));
        await transport.send(frame);
      }
    } catch {
      // The data channel may already be closed.
    }
    try {
      signal?.sendDisconnect();
    } catch {
      // Best effort.
    }
    if (this.sessionId && this.sessionToken) {
      await this.closeWebSession();
    }

    this.resetRuntime();
    if (generation === this.generation) {
      this.update({
        phase: "disconnected",
        detail: reason,
        signalingConnected: false,
        failureReason: undefined,
      });
    }
  }

  /** Sends one ND-HS/2 encrypted frame over the active transport. */
  async sendEncrypted(type: number, payload: Uint8Array): Promise<number> {
    const channel = this.channel;
    const transport = this.activeTransport;
    if (!channel || !transport) {
      throw new Error("会话尚未连接。");
    }
    const frame = await channel.encrypt(type, payload);
    await transport.send(frame);
    this.update({
      framesSent: this.snapshot.framesSent + 1,
      bytesSent: this.snapshot.bytesSent + frame.length,
    });
    return frame.length;
  }

  /** Waits until the session reaches one of the requested phases. */
  waitForPhase(phases: SessionPhase[], timeoutMs = 15_000): Promise<RemoteSessionSnapshot> {
    if (phases.includes(this.snapshot.phase)) {
      return Promise.resolve(this.getState());
    }
    return new Promise<RemoteSessionSnapshot>((resolve, reject) => {
      const timer = setTimeout(() => {
        unsubscribe();
        reject(new Error(`等待会话状态超时（当前：${this.snapshot.phase}）。`));
      }, timeoutMs);
      const unsubscribe = this.subscribe((state) => {
        if (phases.includes(state.phase)) {
          clearTimeout(timer);
          unsubscribe();
          resolve(state);
        }
      });
    });
  }

  private update(patch: Partial<RemoteSessionSnapshot>): void {
    this.snapshot = { ...this.snapshot, ...patch };
    const current = this.getState();
    for (const listener of [...this.listeners]) {
      try {
        listener(current);
      } catch {
        // A broken listener must not break the session loop.
      }
    }
  }

  private async createWebSession(
    identity: EphemeralIdentity,
    hostDeviceCode: string,
    permission: string,
  ): Promise<WebSessionTicket> {
    return this.requestJson<WebSessionTicket>("/api/v1/web/sessions", {
      method: "POST",
      headers: { "X-NyanDesk-Web": "1" },
      body: {
        hostDeviceCode,
        permission,
        controllerPublicKey: identity.publicKeyBase64Url,
      },
    });
  }

  private async issueSignalToken(identity: EphemeralIdentity): Promise<string> {
    const response = await this.requestJson<{ token: string }>("/api/v1/web/signal-token", {
      method: "POST",
      headers: { "X-NyanDesk-Web": "1" },
      body: { publicKey: identity.publicKeyBase64Url },
    });
    return response.token;
  }

  private async openSignal(
    generation: number,
    signalToken: string,
    identity: EphemeralIdentity,
  ): Promise<void> {
    const signal = new SignalClient({
      webSocketFactory: (url) => this.createWebSocket(url),
      onPeer: (payload) => this.handlePeer(generation, payload),
      onError: (error) => this.handleSignalError(generation, error),
      onClose: (reason) => this.handleSignalClose(generation, reason),
      onLog: (level, message) => this.options.onLog?.(level, message),
    });
    this.signal = signal;
    const url = this.buildWsUrl(
      `/signal?token=${encodeURIComponent(signalToken)}`,
    );
    await signal.connect(url, this.options.signalTimeoutMs ?? 10_000);
    const ack: SignalHelloAck = await signal.handshake(
      identity.deviceCode,
      "controller",
      identity.publicKeyBase64,
      this.options.signalTimeoutMs ?? 10_000,
    );
    if (generation !== this.generation) {
      return;
    }
    this.update({ signalingConnected: true, detail: `信令已连接（${ack.serverVersion}）` });
    const rtt = await signal.ping(this.options.pingTimeoutMs ?? 5000);
    if (generation !== this.generation) {
      return;
    }
    this.update({ rttMs: rtt, signalingConnected: true, detail: "信令已连接" });
  }

  private startPingLoop(generation: number): void {
    if (this.pingTimer) {
      clearInterval(this.pingTimer);
    }
    const interval = this.options.pingIntervalMs ?? 15_000;
    this.pingTimer = setInterval(() => {
      const signal = this.signal;
      if (!signal?.isOpen) {
        return;
      }
      void signal
        .ping(this.options.pingTimeoutMs ?? 5000)
        .then((rtt) => {
          if (generation === this.generation) {
            this.update({ rttMs: rtt });
          }
        })
        .catch(() => {
          if (generation === this.generation && this.snapshot.phase !== "connected") {
            this.failWith("信令心跳超时。");
          }
        });
    }, interval);
  }

  private async createDirectAttempt(generation: number): Promise<DirectWebRtcAttempt | null> {
    try {
      const attempt = await DirectWebRtcAttempt.create({
        peerConnectionFactory: this.options.peerConnectionFactory,
        gatherTimeoutMs: this.options.iceGatherTimeoutMs ?? 1200,
        onCandidate: (candidate) => {
          if (generation !== this.generation || !this.signal?.isOpen) {
            return;
          }
          try {
            this.sendPeer("session.candidate", {
              sessionId: this.sessionId,
              candidate,
            });
          } catch {
            // Trickle candidates are optional.
          }
        },
        onLog: (level, message) => this.options.onLog?.(level, message),
      });
      return attempt;
    } catch (error) {
      this.options.onLog?.(
        "warn",
        `WebRTC 直连初始化失败：${errorMessage(error)}`,
      );
      return null;
    }
  }

  private sendPeer(kind: string, body: unknown): void {
    const signal = this.signal;
    if (!signal?.isOpen) {
      throw new KernelProtocolError(1004, "信令连接未打开。");
    }
    signal.sendPeer(this.snapshot.hostDeviceCode, kind, body, this.sessionId);
  }

  private handlePeer(generation: number, payload: SignalPeerPayload): void {
    if (generation !== this.generation || this.closing) {
      return;
    }
    if (payload.fromDeviceCode && payload.fromDeviceCode !== this.snapshot.hostDeviceCode) {
      return;
    }
    const body = parseBody(payload.body);
    switch (payload.kind) {
      case "session.accept":
      case "session.answer": {
        const announced = parsePeerKey(body.hostPublicKey ?? body.publicKey);
        if (announced) {
          if (this.expectedPeerKey && !bytesEqual(this.expectedPeerKey, announced)) {
            this.failWith("对方身份公钥不匹配。");
            return;
          }
          if (!this.expectedPeerKey) {
            this.expectedPeerKey = announced;
          }
        }
        void this.handleAccepted(generation, extractAnswer(body));
        break;
      }
      case "session.reject": {
        const reason = typeof body.reason === "string" && body.reason ? `：${body.reason}` : "";
        this.failWith(`对方已拒绝${reason}`);
        break;
      }
      case "session.hangup": {
        const reason = typeof body.reason === "string" && body.reason ? `（${body.reason}）` : "";
        this.remoteHangup(`对方已挂断${reason}`);
        break;
      }
      case "session.candidate": {
        const candidate = parseCandidate(body.candidate ?? body);
        if (candidate && this.direct) {
          void this.direct.addRemoteCandidate(candidate).catch(() => {});
        }
        break;
      }
      default:
        break;
    }
  }

  private async handleAccepted(
    generation: number,
    answer: RtcSessionDescriptionLike | null,
  ): Promise<void> {
    if (generation !== this.generation || this.closing) {
      return;
    }
    if (this.snapshot.phase !== "waiting" && this.snapshot.phase !== "connecting") {
      return;
    }
    if (this.waitTimer) {
      clearTimeout(this.waitTimer);
      this.waitTimer = null;
    }
    if (this.snapshot.phase === "waiting") {
      this.update({ phase: "connecting", detail: "连接中（直连优先）" });
    }

    if (answer) {
      this.answerApplied = true;
      if (this.answerGraceTimer) {
        clearTimeout(this.answerGraceTimer);
        this.answerGraceTimer = null;
      }
      const direct = this.direct;
      if (!direct) {
        void this.fallbackToRelay(generation);
        return;
      }
      try {
        await direct.applyAnswer(answer);
        if (generation !== this.generation) {
          return;
        }
        const transport = await direct.waitOpen(this.options.directTimeoutMs ?? 5000);
        if (generation !== this.generation) {
          return;
        }
        await this.establish(generation, transport, "direct", direct);
      } catch (error) {
        if (generation !== this.generation) {
          return;
        }
        this.options.onLog?.("warn", `WebRTC 直连失败：${errorMessage(error)}`);
        direct.close();
        this.direct = null;
        void this.fallbackToRelay(generation);
      }
      return;
    }

    if (!this.direct) {
      void this.fallbackToRelay(generation);
      return;
    }
    if (this.answerGraceTimer) {
      clearTimeout(this.answerGraceTimer);
    }
    this.answerGraceTimer = setTimeout(() => {
      if (generation !== this.generation || this.answerApplied) {
        return;
      }
      if (this.snapshot.phase === "connecting") {
        this.direct?.close();
        this.direct = null;
        void this.fallbackToRelay(generation);
      }
    }, this.options.answerGraceMs ?? 500);
  }

  private async fallbackToRelay(generation: number): Promise<void> {
    if (generation !== this.generation || this.closing || this.relayStarting) {
      return;
    }
    if (this.snapshot.phase === "connected" || this.snapshot.phase === "failed" || this.snapshot.phase === "disconnected") {
      return;
    }
    this.relayStarting = true;
    if (this.answerGraceTimer) {
      clearTimeout(this.answerGraceTimer);
      this.answerGraceTimer = null;
    }
    this.direct?.close();
    this.direct = null;
    this.update({ detail: "直连不可用，切换零知识中继" });

    try {
      const info = await this.requestJson<RelayTokenInfo>(
        `/api/v1/relay/token?sessionId=${encodeURIComponent(this.sessionId)}`,
        {
          method: "POST",
          authorization: this.sessionToken,
        },
      );
      if (generation !== this.generation) {
        return;
      }
      const url = this.buildRelayUrl(info.relayUrl ?? null, info.token);
      const transport = await WebSocketTransport.connect(
        url,
        (target) => this.createWebSocket(target),
        "websocket/relay",
        this.options.signalTimeoutMs ?? 10_000,
      );
      if (generation !== this.generation) {
        await transport.close();
        return;
      }
      this.relayTransport = transport;
      this.update({ mode: "relay", detail: "连接中（零知识中继）" });
      await this.establish(generation, transport, "relay");
    } catch (error) {
      if (generation === this.generation) {
        this.failWith(`中继连接失败：${errorMessage(error)}`);
      }
    }
  }

  private async establish(
    generation: number,
    transport: MessageTransport,
    mode: SessionMode,
    directAttempt?: DirectWebRtcAttempt,
  ): Promise<void> {
    this.activeTransport = transport;
    try {
      const { channel, sas } = await this.runHandshake(generation, transport, mode === "relay");
      if (generation !== this.generation) {
        channel.dispose();
        return;
      }
      this.channel = channel;
      if (this.pollTimer) {
        clearInterval(this.pollTimer);
        this.pollTimer = null;
      }
      if (this.waitTimer) {
        clearTimeout(this.waitTimer);
        this.waitTimer = null;
      }
      if (this.answerGraceTimer) {
        clearTimeout(this.answerGraceTimer);
        this.answerGraceTimer = null;
      }
      this.update({
        phase: "connected",
        mode,
        sas,
        detail: mode === "direct" ? "已连接（P2P 直连）" : "已连接（零知识中继）",
        failureReason: undefined,
      });
      this.startKeepalive(generation);
      void this.receiveLoop(generation, transport, channel);
    } catch (error) {
      if (generation !== this.generation) {
        return;
      }
      if (mode === "direct") {
        directAttempt?.close();
        this.direct = null;
        await transport.close();
        this.activeTransport = null;
        this.options.onLog?.("warn", `直连握手失败：${errorMessage(error)}`);
        this.relayStarting = false;
        await this.fallbackToRelay(generation);
        return;
      }
      this.failWith(`端到端握手失败：${errorMessage(error)}`);
    }
  }

  private async runHandshake(
    generation: number,
    transport: MessageTransport,
    retryFirst: boolean,
  ): Promise<{ channel: SecureChannel; sas: string }> {
    const identity = this.identity;
    if (!identity) {
      throw new KernelProtocolError(1012, "缺少会话身份。");
    }
    const handshake = NdHs2Handshake.createInitiator(identity);
    const first = handshake.start();
    await transport.send(first);

    let receivedFirst = false;
    if (retryFirst) {
      this.handshakeRetryTimer = setInterval(() => {
        if (receivedFirst || generation !== this.generation) {
          return;
        }
        void transport.send(first).catch(() => {});
      }, this.options.relayRetryIntervalMs ?? 600);
    }

    const timeoutMs = this.options.handshakeTimeoutMs ?? 15_000;
    let timeoutHandle: ReturnType<typeof setTimeout> | null = null;
    const timeout = new Promise<never>((_, reject) => {
      timeoutHandle = setTimeout(() => {
        reject(new KernelProtocolError(1013, "端到端握手超时。"));
      }, timeoutMs);
    });

    try {
      while (!handshake.complete) {
        const message = await Promise.race([transport.receive(), timeout]);
        if (generation !== this.generation) {
          throw new KernelProtocolError(1004, "会话已结束。");
        }
        if (!message) {
          throw new KernelProtocolError(1004, "数据通道已关闭。");
        }
        receivedFirst = true;
        if (this.handshakeRetryTimer) {
          clearInterval(this.handshakeRetryTimer);
          this.handshakeRetryTimer = null;
        }
        const step = handshake.accept(message);
        for (const outbound of step.outbound) {
          await transport.send(outbound);
        }
        if (step.completed) {
          break;
        }
      }
    } finally {
      if (timeoutHandle) {
        clearTimeout(timeoutHandle);
      }
      if (this.handshakeRetryTimer) {
        clearInterval(this.handshakeRetryTimer);
        this.handshakeRetryTimer = null;
      }
    }

    if (this.expectedPeerKey && handshake.peerPublicKey &&
        !bytesEqual(this.expectedPeerKey, handshake.peerPublicKey)) {
      throw new KernelProtocolError(1012, "对端身份公钥不匹配。");
    }
    const channel = handshake.takeChannel();
    const sas = handshake.sasCode;
    if (!sas) {
      throw new KernelProtocolError(1012, "握手未产生 SAS。");
    }
    return { channel, sas };
  }

  private startKeepalive(generation: number): void {
    if (this.keepaliveTimer) {
      clearInterval(this.keepaliveTimer);
    }
    const interval = this.options.keepaliveIntervalMs ?? 15_000;
    if (interval <= 0) {
      return;
    }
    this.keepaliveTimer = setInterval(() => {
      if (generation !== this.generation || this.snapshot.phase !== "connected") {
        return;
      }
      const payload = utf8Encode(JSON.stringify({ kind: "web.keepalive", at: new Date().toISOString() }));
      void this.sendEncrypted(FrameType.Stats, payload).catch(() => {});
    }, interval);
  }

  private async receiveLoop(
    generation: number,
    transport: MessageTransport,
    channel: SecureChannel,
  ): Promise<void> {
    while (generation === this.generation && !this.closing) {
      const message = await transport.receive();
      if (generation !== this.generation || this.closing) {
        return;
      }
      if (!message) {
        this.remoteHangup("连接已断开。");
        return;
      }
      let frame: DecodedSecureFrame;
      try {
        frame = await channel.decrypt(message);
      } catch (error) {
        this.failWith(`密文校验失败：${errorMessage(error)}`);
        return;
      }
      if (generation !== this.generation) {
        return;
      }
      this.update({
        framesReceived: this.snapshot.framesReceived + 1,
        bytesReceived: this.snapshot.bytesReceived + message.length,
      });
      if (frame.type === FrameType.Disconnect) {
        this.remoteHangup("对方已断开。");
        return;
      }
      if (frame.type === FrameType.Ping) {
        void this.sendEncrypted(FrameType.Pong, frame.payload).catch(() => {});
      }
      this.options.onFrame?.(frame);
    }
  }

  private startPolling(generation: number): void {
    if (this.pollTimer) {
      clearInterval(this.pollTimer);
    }
    this.pollTimer = setInterval(() => {
      void this.pollSession(generation);
    }, this.options.pollIntervalMs ?? 1000);
  }

  private async pollSession(generation: number): Promise<void> {
    if (generation !== this.generation || !this.sessionId || !this.sessionToken) {
      return;
    }
    if (this.snapshot.phase !== "waiting" && this.snapshot.phase !== "connecting") {
      return;
    }
    try {
      const view = await this.requestJson<WebSessionStateView>(
        `/api/v1/sessions/${encodeURIComponent(this.sessionId)}`,
        { method: "GET", authorization: this.sessionToken },
      );
      if (generation !== this.generation) {
        return;
      }
      if (view.state === 1 || view.state === 2) {
        if (this.snapshot.phase === "waiting") {
          void this.handleAccepted(generation, null);
        }
      } else if (view.state === 3) {
        this.failWith("对方已拒绝。");
      } else if (view.state === 4) {
        this.remoteHangup("会话已关闭。");
      } else if (view.state === 5) {
        this.failWith("会话已过期。");
      }
    } catch (error) {
      if (error instanceof KernelHttpError && (error.status === 401 || error.status === 404)) {
        this.failWith("会话已失效。");
      }
    }
  }

  private handleSignalError(generation: number, error: KernelProtocolError): void {
    if (generation !== this.generation || this.closing) {
      return;
    }
    if (this.snapshot.phase === "connected") {
      this.options.onLog?.("warn", `信令错误：${error.message}`);
      return;
    }
    if (error.code === 1004) {
      this.failWith("目标设备离线。");
      return;
    }
    if (error.code === 1005) {
      this.failWith("信令路由被拒绝。");
      return;
    }
    if (error.code === 1012) {
      this.failWith("信令认证失败。");
      return;
    }
    this.failWith(`信令错误：${error.message}`);
  }

  private handleSignalClose(generation: number, reason: string): void {
    if (generation !== this.generation || this.closing) {
      return;
    }
    if (this.snapshot.phase === "connected") {
      this.update({ signalingConnected: false });
      this.options.onLog?.("warn", reason);
      return;
    }
    if (PHASE_ACTIVE.includes(this.snapshot.phase)) {
      this.failWith(reason);
    }
  }

  private remoteHangup(reason: string): void {
    if (this.closing) {
      return;
    }
    this.closing = true;
    this.generation++;
    this.closeSessionQuietly();
    this.resetRuntime();
    this.update({
      phase: "disconnected",
      detail: reason,
      signalingConnected: false,
      failureReason: undefined,
    });
    this.closing = false;
  }

  private failWith(reason: string): void {
    if (this.closing) {
      return;
    }
    this.closing = true;
    this.generation++;
    this.closeSessionQuietly();
    this.resetRuntime();
    this.update({
      phase: "failed",
      detail: reason,
      failureReason: reason,
      signalingConnected: false,
    });
    this.closing = false;
  }

  private closeSessionQuietly(): void {
    const sessionId = this.sessionId;
    const token = this.sessionToken;
    if (!sessionId || !token) {
      return;
    }
    void this.requestJson<unknown>(
      `/api/v1/sessions/${encodeURIComponent(sessionId)}/close`,
      { method: "POST", authorization: token },
    ).catch(() => {
      // Best effort cleanup; the session also expires server-side.
    });
  }

  private resetRuntime(): void {
    for (const timer of [this.pingTimer, this.pollTimer, this.keepaliveTimer, this.handshakeRetryTimer]) {
      if (timer) {
        clearInterval(timer);
      }
    }
    for (const timer of [this.waitTimer, this.answerGraceTimer]) {
      if (timer) {
        clearTimeout(timer);
      }
    }
    this.pingTimer = null;
    this.pollTimer = null;
    this.keepaliveTimer = null;
    this.handshakeRetryTimer = null;
    this.waitTimer = null;
    this.answerGraceTimer = null;

    this.direct?.close();
    this.direct = null;
    const transports = [this.activeTransport, this.relayTransport];
    this.activeTransport = null;
    this.relayTransport = null;
    for (const transport of transports) {
      if (transport) {
        void transport.close();
      }
    }
    this.channel?.dispose();
    this.channel = null;
    this.signal?.close();
    this.signal = null;
    this.relayStarting = false;
    this.answerApplied = false;
    this.expectedPeerKey = null;
    if (this.identity) {
      this.identity.seed.fill(0);
      this.identity = null;
    }
    this.sessionId = "";
    this.sessionToken = "";
    this.controllerDeviceCode = "";
  }

  private async closeWebSession(): Promise<void> {
    try {
      await this.requestJson<unknown>(
        `/api/v1/sessions/${encodeURIComponent(this.sessionId)}/close`,
        { method: "POST", authorization: this.sessionToken },
      );
    } catch {
      // The session may already be closed or expired.
    }
  }

  private async requestJson<T>(
    path: string,
    options: {
      method: "GET" | "POST";
      headers?: Record<string, string>;
      body?: unknown;
      authorization?: string;
    },
  ): Promise<T> {
    const fetchImpl = this.options.fetchImpl ?? (typeof fetch !== "undefined" ? fetch : null);
    if (!fetchImpl) {
      throw new Error("当前环境缺少 fetch。");
    }
    const headers: Record<string, string> = {
      Accept: "application/json",
      ...(options.headers ?? {}),
    };
    if (options.body !== undefined) {
      headers["Content-Type"] = "application/json";
    }
    if (options.authorization) {
      headers.Authorization = `Bearer ${options.authorization}`;
    }
    const response = await fetchImpl(this.buildHttpUrl(path), {
      method: options.method,
      credentials: "same-origin",
      cache: "no-store",
      redirect: "error",
      headers,
      ...(options.body === undefined ? {} : { body: JSON.stringify(options.body) }),
    });
    const text = await response.text();
    let payload: unknown = null;
    if (text) {
      try {
        payload = JSON.parse(text) as unknown;
      } catch {
        payload = null;
      }
    }
    if (!response.ok) {
      const error = (payload as { error?: { code?: string; message?: string } } | null)?.error;
      throw new KernelHttpError(
        response.status,
        error?.code ?? `http_${response.status}`,
        error?.message ?? `请求失败（HTTP ${response.status}）。`,
      );
    }
    return payload as T;
  }

  private resolveOrigin(): string {
    const configured = this.options.origin?.trim();
    if (configured) {
      return configured.replace(/\/+$/u, "");
    }
    if (typeof location !== "undefined" && location.origin) {
      return location.origin;
    }
    throw new Error("缺少服务器地址。");
  }

  private buildHttpUrl(path: string): string {
    if (/^https?:\/\//u.test(path)) {
      return path;
    }
    return `${this.resolveOrigin()}${path.startsWith("/") ? path : `/${path}`}`;
  }

  private buildWsUrl(pathWithQuery: string): string {
    if (/^wss?:\/\//u.test(pathWithQuery)) {
      this.assertSecureWebSocket(pathWithQuery);
      return pathWithQuery;
    }
    const base = new URL(this.resolveOrigin());
    this.applySecureWsProtocol(base);
    const target = new URL(pathWithQuery, base);
    target.protocol = base.protocol;
    return target.toString();
  }

  private buildRelayUrl(relayUrl: string | null, token: string): string {
    if (!relayUrl) {
      return this.buildWsUrl(`/relay?token=${encodeURIComponent(token)}`);
    }
    const url = new URL(relayUrl, this.resolveOrigin());
    if (url.protocol === "https:") {
      url.protocol = "wss:";
    } else if (url.protocol === "http:") {
      if (!isLoopbackHost(url.hostname)) {
        throw new Error("浏览器端必须使用 HTTPS + WSS 加密连接。");
      }

      url.protocol = "ws:";
    } else {
      this.assertSecureWebSocket(url.toString());
    }

    url.searchParams.set("token", token);
    return url.toString();
  }

  private applySecureWsProtocol(url: URL): void {
    if (url.protocol === "https:") {
      url.protocol = "wss:";
      return;
    }

    if (url.protocol === "http:") {
      if (!isLoopbackHost(url.hostname)) {
        throw new Error("浏览器端必须使用 HTTPS + WSS 加密连接。");
      }

      url.protocol = "ws:";
      return;
    }

    throw new Error("浏览器端必须使用 HTTPS + WSS 加密连接。");
  }

  private assertSecureWebSocket(rawUrl: string): void {
    const url = new URL(rawUrl);
    if (url.protocol === "ws:" && !isLoopbackHost(url.hostname)) {
      throw new Error("浏览器端必须使用 WSS 加密 WebSocket。");
    }

    if (url.protocol !== "ws:" && url.protocol !== "wss:") {
      throw new Error("WebSocket 地址无效。");
    }
  }

  private createWebSocket(url: string): WebSocketLike {
    if (this.options.webSocketFactory) {
      return this.options.webSocketFactory(url);
    }
    if (typeof WebSocket === "undefined") {
      throw new Error("当前环境不支持 WebSocket。");
    }
    return new WebSocket(url) as unknown as WebSocketLike;
  }
}

function isLoopbackHost(hostname: string): boolean {
  const host = hostname.toLowerCase();
  return host === "localhost" || host === "127.0.0.1" || host === "::1" || host === "[::1]";
}

function errorMessage(error: unknown): string {
  if (error instanceof Error) {
    return error.message;
  }
  return "发生未知错误。";
}

function parseBody(body: unknown): Record<string, unknown> {
  if (typeof body === "string") {
    try {
      const parsed = JSON.parse(body) as unknown;
      return parsed && typeof parsed === "object" ? (parsed as Record<string, unknown>) : {};
    } catch {
      return {};
    }
  }
  return body && typeof body === "object" ? (body as Record<string, unknown>) : {};
}

function extractAnswer(body: Record<string, unknown>): RtcSessionDescriptionLike | null {
  const raw = body.answer ?? body.sdp ?? null;
  if (!raw) {
    return null;
  }
  if (typeof raw === "string") {
    return { type: "answer", sdp: raw };
  }
  if (typeof raw === "object") {
    const candidate = raw as { type?: unknown; sdp?: unknown };
    if (typeof candidate.sdp === "string" && candidate.sdp.length > 0) {
      return {
        type: typeof candidate.type === "string" ? candidate.type : "answer",
        sdp: candidate.sdp,
      };
    }
  }
  return null;
}

function parseCandidate(raw: unknown): RtcIceCandidateInitLike | null {
  if (!raw) {
    return null;
  }
  if (typeof raw === "string") {
    return { candidate: raw };
  }
  if (typeof raw === "object") {
    const candidate = raw as { candidate?: unknown; sdpMid?: unknown; sdpMLineIndex?: unknown };
    if (typeof candidate.candidate === "string" && candidate.candidate.length > 0) {
      return {
        candidate: candidate.candidate,
        sdpMid: typeof candidate.sdpMid === "string" ? candidate.sdpMid : null,
        sdpMLineIndex: typeof candidate.sdpMLineIndex === "number" ? candidate.sdpMLineIndex : null,
      };
    }
  }
  return null;
}

function parsePeerKey(raw: unknown): Uint8Array | null {
  if (typeof raw !== "string" || raw.length === 0) {
    return null;
  }
  try {
    const decoded = raw.length === 43 ? base64UrlDecode(raw) : base64Decode(raw);
    return decoded.length === 32 ? decoded : null;
  } catch {
    return null;
  }
}
