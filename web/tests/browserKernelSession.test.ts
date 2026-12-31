import { describe, expect, it } from "vitest";
import { base64Decode, base64UrlDecode, base64UrlEncode } from "../src/kernel/browser/bytes";
import { deriveDeviceCode } from "../src/kernel/browser/deviceCode";
import { createEphemeralIdentity, type EphemeralIdentity } from "../src/kernel/browser/identity";
import { NdHs2Handshake, type DecodedSecureFrame, type SecureChannel } from "../src/kernel/browser/ndhs2";
import { WebKernelSession, type WebKernelSessionOptions } from "../src/kernel/browser/session";
import {
  decodeControl,
  decodeFrame,
  encodeControl,
  encodeFrame,
  FrameType,
  type WebSocketLike,
} from "../src/kernel/browser/signaling";
import type { RtcDataChannelLike } from "../src/kernel/browser/transports";
import type {
  RtcIceCandidateInitLike,
  RtcPeerConnectionLike,
  RtcSessionDescriptionLike,
} from "../src/kernel/browser/webrtc";

async function waitUntil(predicate: () => boolean, timeoutMs = 2000): Promise<void> {
  const started = Date.now();
  while (!predicate()) {
    if (Date.now() - started > timeoutMs) {
      throw new Error("waitUntil timeout");
    }
    await new Promise((resolve) => setTimeout(resolve, 5));
  }
}

class FakeSocket implements WebSocketLike {
  binaryType = "arraybuffer";
  readyState = 0;
  readonly url: string;
  readonly sent: Uint8Array[] = [];
  onSend?: (bytes: Uint8Array, socket: FakeSocket) => void;
  private readonly listeners = new Map<string, Array<(event: unknown) => void>>();

  constructor(url: string) {
    this.url = url;
  }

  send(data: ArrayBuffer | ArrayBufferView | string): void {
    const bytes =
      typeof data === "string"
        ? new TextEncoder().encode(data)
        : data instanceof ArrayBuffer
          ? new Uint8Array(data)
          : new Uint8Array(data.buffer, data.byteOffset, data.byteLength);
    const copy = bytes.slice();
    this.sent.push(copy);
    this.onSend?.(copy, this);
  }

  close(): void {
    if (this.readyState === 3) {
      return;
    }
    this.readyState = 3;
    this.dispatch("close", { code: 1000 });
  }

  addEventListener(type: string, listener: (event: unknown) => void): void {
    const list = this.listeners.get(type) ?? [];
    list.push(listener);
    this.listeners.set(type, list);
  }

  dispatch(type: string, event: unknown): void {
    for (const listener of [...(this.listeners.get(type) ?? [])]) {
      listener(event);
    }
  }

  open(): void {
    this.readyState = 1;
    this.dispatch("open", {});
  }

  receive(bytes: Uint8Array): void {
    this.dispatch("message", { data: bytes.slice().buffer });
  }
}

interface RecordedPeerMessage {
  kind: string;
  body: Record<string, unknown>;
  targetDeviceCode?: string;
  sessionId?: string;
}

class FakeWebConsole {
  readonly hostIdentity: EphemeralIdentity;
  readonly signalSockets: FakeSocket[] = [];
  readonly relaySockets: FakeSocket[] = [];
  readonly peerMessages: RecordedPeerMessage[] = [];
  readonly fetchCalls: Array<{ method: string; url: string; body: unknown }> = [];
  relayTokenCalls = 0;
  closeCalls = 0;
  sessionState = 0;
  pings = 0;
  disconnectFrames = 0;
  signalHello: Record<string, unknown> | null = null;
  currentSessionId = "0123456789abcdef";
  ticketHostPublicKey?: string;
  ticketHostCollisionCounter = 0;
  signalToken = "signal-token";
  sessionToken = "session-token";
  relayToken = "relay-token";
  controllerDeviceCode = "";
  controllerPublicKey = "";
  onRelay?: (socket: FakeSocket) => void;
  onSignalPeer?: (message: RecordedPeerMessage) => void;
  private closed = false;

  constructor(hostIdentity: EphemeralIdentity) {
    this.hostIdentity = hostIdentity;
  }

  readonly options: WebKernelSessionOptions = {
    origin: "https://console.test",
    fetchImpl: ((input: RequestInfo | URL, init?: RequestInit) =>
      this.fetchImpl(input, init)) as typeof fetch,
    webSocketFactory: (url: string) => this.createSocket(url),
    waitTimeoutMs: 5000,
    pollIntervalMs: 15,
    answerGraceMs: 20,
    directTimeoutMs: 120,
    iceGatherTimeoutMs: 10,
    handshakeTimeoutMs: 2000,
    relayRetryIntervalMs: 20,
    pingIntervalMs: 100000,
    keepaliveIntervalMs: 0,
    signalTimeoutMs: 1000,
    pingTimeoutMs: 1000,
  };

  sendPeer(
    kind: string,
    body: Record<string, unknown>,
    fromDeviceCode = this.hostIdentity.deviceCode,
  ): void {
    const socket = this.signalSockets.at(-1);
    if (!socket) {
      throw new Error("No signaling socket");
    }
    const payload = encodeControl("signal.peer", {
      kind,
      body,
      fromDeviceCode,
      sessionId: this.currentSessionId,
    });
    socket.receive(encodeFrame(FrameType.Signal, payload, 1n, 9n));
  }

  async waitForPeer(kind: string, timeoutMs = 2000): Promise<RecordedPeerMessage> {
    await waitUntil(() => this.peerMessages.some((message) => message.kind === kind), timeoutMs);
    return this.peerMessages.find((message) => message.kind === kind)!;
  }

  private createSocket(url: string): FakeSocket {
    const socket = new FakeSocket(url);
    if (url.includes("/relay")) {
      this.relaySockets.push(socket);
      this.onRelay?.(socket);
      queueMicrotask(() => socket.open());
      return socket;
    }
    this.signalSockets.push(socket);
    socket.onSend = (bytes, self) => this.handleSignalFrame(bytes, self);
    queueMicrotask(() => socket.open());
    return socket;
  }

  private handleSignalFrame(bytes: Uint8Array, socket: FakeSocket): void {
    const frame = decodeFrame(bytes);
    if (frame.type === FrameType.Hello) {
      const message = decodeControl(frame.payload);
      this.signalHello = message.payload as Record<string, unknown>;
      const payload = encodeControl("signal.hello_ack", {
        protocol: "nd/1",
        sessionId: "0000000000000001",
        serverVersion: "test-server",
        serverTimeUtc: new Date().toISOString(),
      });
      socket.receive(encodeFrame(FrameType.Hello, payload, 1n, 1n));
      return;
    }
    if (frame.type === FrameType.Ping) {
      const message = decodeControl(frame.payload);
      const nonce = (message.payload as { nonce: number }).nonce;
      this.pings++;
      const payload = encodeControl("signal.pong", {
        nonce,
        serverTimeUtc: new Date().toISOString(),
      });
      socket.receive(encodeFrame(FrameType.Pong, payload, 1n, 2n));
      return;
    }
    if (frame.type === FrameType.Signal) {
      const message = decodeControl(frame.payload);
      if (message.type === "signal.peer") {
        const payload = message.payload as RecordedPeerMessage;
        this.peerMessages.push(payload);
        this.onSignalPeer?.(payload);
      }
      return;
    }
    if (frame.type === FrameType.Disconnect) {
      this.disconnectFrames++;
    }
  }

  private async fetchImpl(input: RequestInfo | URL, init?: RequestInit): Promise<Response> {
    const url = typeof input === "string" ? input : input instanceof URL ? input.toString() : input.url;
    const target = new URL(url, "https://console.test");
    const method = init?.method ?? "GET";
    const headers = (init?.headers ?? {}) as Record<string, string>;
    let body: unknown = null;
    if (typeof init?.body === "string" && init.body.length > 0) {
      body = JSON.parse(init.body) as unknown;
    }
    this.fetchCalls.push({ method, url: target.pathname + target.search, body });

    if (target.pathname === "/api/v1/web/sessions" && method === "POST") {
      const request = body as { controllerPublicKey?: string };
      const publicKey = base64UrlDecode(request.controllerPublicKey ?? "");
      const controllerCode = deriveDeviceCode(publicKey);
      this.controllerDeviceCode = controllerCode;
      this.controllerPublicKey = request.controllerPublicKey ?? "";
      return jsonResponse(200, {
        sessionId: this.currentSessionId,
        state: 0,
        token: this.sessionToken,
        expiresAtUtc: "2099-01-01T00:00:00Z",
        hostOnline: true,
        serverTimeUtc: new Date().toISOString(),
        controllerDeviceCode: controllerCode,
        controllerDeviceCodeDisplay: controllerCode,
        signalToken: this.signalToken,
        signalTokenExpiresAtUtc: "2099-01-01T00:00:00Z",
        hostPublicKey: this.ticketHostPublicKey ?? base64UrlEncode(this.hostIdentity.publicKey),
        hostCollisionCounter: this.ticketHostCollisionCounter,
      });
    }

    if (target.pathname === "/api/v1/web/signal-token" && method === "POST") {
      return jsonResponse(200, {
        token: "derived-signal-token",
        expiresAtUtc: "2099-01-01T00:00:00Z",
        deviceCode: deriveDeviceCode(base64UrlDecode((this.signalHello?.publicKeyBase64 as string) ?? "")),
        deviceCodeDisplay: "",
      });
    }

    if (target.pathname.startsWith("/api/v1/sessions/") && target.pathname.endsWith("/close") && method === "POST") {
      if (headers.Authorization !== `Bearer ${this.sessionToken}`) {
        return jsonResponse(401, { error: { code: "unauthorized", message: "unauthorized" } });
      }
      this.closed = true;
      this.closeCalls++;
      return new Response(null, { status: 204 });
    }

    if (target.pathname === `/api/v1/sessions/${this.currentSessionId}` && method === "GET") {
      if (headers.Authorization !== `Bearer ${this.sessionToken}` || this.closed) {
        return jsonResponse(401, { error: { code: "authentication_failed", message: "authentication failed" } });
      }
      return jsonResponse(200, {
        sessionId: this.currentSessionId,
        state: this.sessionState,
        hostOnline: true,
      });
    }

    if (target.pathname === "/api/v1/relay/token" && method === "POST") {
      if (headers.Authorization !== `Bearer ${this.sessionToken}`) {
        return jsonResponse(401, { error: { code: "authentication_failed", message: "authentication failed" } });
      }
      if (this.sessionState !== 1 && this.sessionState !== 2) {
        return jsonResponse(409, { error: { code: "session_state_conflict", message: "session state conflict" } });
      }
      this.relayTokenCalls++;
      return jsonResponse(200, {
        token: this.relayToken,
        relayUrl: null,
        expiresAtUtc: "2099-01-01T00:00:00Z",
      });
    }

    return jsonResponse(404, { error: { code: "not_found", message: "not found" } });
  }
}

function jsonResponse(status: number, payload: unknown): Response {
  return new Response(JSON.stringify(payload), {
    status,
    headers: { "Content-Type": "application/json" },
  });
}

class FakeRelayHost {
  readonly responder: NdHs2Handshake;
  channel: SecureChannel | null = null;
  readonly received: Uint8Array[] = [];
  readonly errors: unknown[] = [];
  private socket: FakeSocket | null = null;

  constructor(hostIdentity: EphemeralIdentity) {
    this.responder = NdHs2Handshake.createResponder(hostIdentity);
  }

  attach(socket: FakeSocket): void {
    this.socket = socket;
    socket.onSend = (bytes) => {
      this.handle(bytes, socket);
    };
  }

  send(bytes: Uint8Array): void {
    this.socket?.receive(bytes);
  }

  private handle(bytes: Uint8Array, socket: FakeSocket): void {
    try {
      if (!this.responder.complete) {
        const step = this.responder.accept(bytes);
        if (step.completed) {
          this.channel = this.responder.takeChannel();
        }
        for (const outbound of step.outbound) {
          socket.receive(outbound);
        }
        return;
      }
      this.received.push(bytes);
    } catch (error) {
      this.errors.push(error);
    }
  }
}

class FakeDataChannel implements RtcDataChannelLike {
  readyState = "connecting";
  binaryType = "arraybuffer";
  onSend?: (bytes: Uint8Array) => void;
  private readonly listeners = new Map<string, Array<(event: unknown) => void>>();
  private closed = false;

  send(data: ArrayBuffer | ArrayBufferView | string): void {
    const bytes =
      typeof data === "string"
        ? new TextEncoder().encode(data)
        : data instanceof ArrayBuffer
          ? new Uint8Array(data)
          : new Uint8Array(data.buffer, data.byteOffset, data.byteLength);
    this.onSend?.(bytes.slice());
  }

  close(): void {
    if (this.closed) {
      return;
    }
    this.closed = true;
    this.readyState = "closed";
    this.dispatch("close", {});
  }

  addEventListener(type: string, listener: (event: unknown) => void): void {
    const list = this.listeners.get(type) ?? [];
    list.push(listener);
    this.listeners.set(type, list);
  }

  dispatch(type: string, event: unknown): void {
    for (const listener of [...(this.listeners.get(type) ?? [])]) {
      listener(event);
    }
  }

  open(): void {
    if (this.closed) {
      return;
    }
    this.readyState = "open";
    this.dispatch("open", {});
  }

  receive(bytes: Uint8Array): void {
    this.dispatch("message", { data: bytes.slice().buffer });
  }
}

class FakePeerConnection implements RtcPeerConnectionLike {
  signalingState = "stable";
  iceGatheringState = "complete";
  localDescription: RtcSessionDescriptionLike | null = null;
  remoteDescription: RtcSessionDescriptionLike | null = null;
  connectionState = "new";
  autoOpen = true;
  readonly channel = new FakeDataChannel();
  readonly addedCandidates: RtcIceCandidateInitLike[] = [];
  private readonly listeners = new Map<string, Array<(event: unknown) => void>>();

  createDataChannel(): RtcDataChannelLike {
    return this.channel;
  }

  async createOffer(): Promise<RtcSessionDescriptionLike> {
    return { type: "offer", sdp: "v=0\r\nbrowser-offer" };
  }

  async setLocalDescription(description: RtcSessionDescriptionLike): Promise<void> {
    this.localDescription = description;
    this.dispatch("icecandidate", {
      candidate: {
        candidate: "candidate:1 1 udp 1 127.0.0.1 5000 typ host",
        sdpMid: "0",
        sdpMLineIndex: 0,
        usernameFragment: null,
      },
    });
  }

  async setRemoteDescription(description: RtcSessionDescriptionLike): Promise<void> {
    this.remoteDescription = description;
    if (this.autoOpen) {
      queueMicrotask(() => this.channel.open());
    }
  }

  async addIceCandidate(candidate: RtcIceCandidateInitLike): Promise<void> {
    this.addedCandidates.push(candidate);
  }

  close(): void {
    this.connectionState = "closed";
    this.channel.close();
  }

  addEventListener(type: string, listener: (event: unknown) => void): void {
    const list = this.listeners.get(type) ?? [];
    list.push(listener);
    this.listeners.set(type, list);
  }

  dispatch(type: string, event: unknown): void {
    for (const listener of [...(this.listeners.get(type) ?? [])]) {
      listener(event);
    }
  }
}

describe("browser kernel session chain", () => {
  it("signals, attempts direct, falls back to the zero-knowledge relay and hangs up", async () => {
    const host = createEphemeralIdentity();
    const fake = new FakeWebConsole(host);
    const relayHost = new FakeRelayHost(host);
    fake.onRelay = (socket) => relayHost.attach(socket);

    const frames: DecodedSecureFrame[] = [];
    const phases: string[] = [];
    const session = new WebKernelSession({
      ...fake.options,
      peerConnectionFactory: null,
      onFrame: (frame) => frames.push(frame),
    });
    session.subscribe((snapshot) => phases.push(snapshot.phase));

    await session.connect({ hostDeviceCode: host.deviceCode, permission: "control" });
    const request = await fake.waitForPeer("session.request");
    expect(request.body.permission).toBe("control");
    expect(request.body.offer).toBeNull();
    expect(fake.pings).toBeGreaterThan(0);
    expect(request.targetDeviceCode).toBe(host.deviceCode);
    expect(fake.signalHello).toMatchObject({
      protocol: "nd/1",
      role: "controller",
      deviceCode: fake.controllerDeviceCode,
    });
    expect(fake.signalSockets[0]!.url).toMatch(/^wss:\/\/console\.test\/signal\?/u);
    const helloKey = base64Decode(fake.signalHello?.publicKeyBase64 as string);
    expect(base64UrlEncode(helloKey)).toBe(fake.controllerPublicKey);
    expect(deriveDeviceCode(helloKey)).toBe(fake.controllerDeviceCode);
    expect(request.body.controllerPublicKey).toBe(fake.controllerPublicKey);
    expect(session.getState()).toMatchObject({
      phase: "waiting",
      signalingConnected: true,
      hostDeviceCode: host.deviceCode,
    });
    expect(typeof session.getState().rttMs).toBe("number");

    fake.sessionState = 1;
    fake.sendPeer("session.accept", {
      sessionId: fake.currentSessionId,
      hostPublicKey: base64UrlEncode(host.publicKey),
      webrtc: false,
    });

    const connected = await session.waitForPhase(["connected"], 3000);
    expect(connected.mode).toBe("relay");
    expect(connected.detail).toBe("已连接（零知识中继）");
    expect(connected.sas).toMatch(/^\d{6}$/u);
    expect(connected.sas).toBe(relayHost.responder.sasCode);
    expect(relayHost.errors).toEqual([]);
    expect(fake.relaySockets).toHaveLength(1);
    expect(fake.relaySockets[0]!.url).toMatch(/^wss:\/\/console\.test\/relay\?token=relay-token/u);

    const hostFrame = await relayHost.channel!.encrypt(0x13, new Uint8Array([1, 2, 3, 4]));
    relayHost.send(hostFrame);
    await waitUntil(() => frames.length === 1);
    expect(frames[0]!.type).toBe(0x13);
    expect(Array.from(frames[0]!.payload)).toEqual([1, 2, 3, 4]);

    await session.sendEncrypted(0x12, new Uint8Array([9, 8, 7]));
    await waitUntil(() => relayHost.received.length === 1);
    const decoded = await relayHost.channel!.decrypt(relayHost.received[0]!);
    expect(decoded.type).toBe(0x12);
    expect(Array.from(decoded.payload)).toEqual([9, 8, 7]);

    const active = session.getState();
    expect(active.framesSent).toBe(1);
    expect(active.framesReceived).toBe(1);
    expect(active.bytesSent).toBeGreaterThan(0);
    expect(active.bytesReceived).toBeGreaterThan(0);

    await session.hangup("测试挂断");
    expect(fake.closeCalls).toBe(1);
    expect(fake.peerMessages.some((message) => message.kind === "session.hangup")).toBe(true);
    expect(session.getState()).toMatchObject({
      phase: "disconnected",
      detail: "测试挂断",
      signalingConnected: false,
    });
    expect(phases).toContain("waiting");
    expect(phases).toContain("connecting");
    expect(phases).toContain("connected");
    expect(phases.at(-1)).toBe("disconnected");
  });

  it("rejects plain HTTP origins for browser WebSocket connections", async () => {
    const host = createEphemeralIdentity();
    const fake = new FakeWebConsole(host);
    const session = new WebKernelSession({
      ...fake.options,
      origin: "http://insecure.example",
      peerConnectionFactory: null,
    });

    await expect(session.connect({ hostDeviceCode: host.deviceCode })).rejects.toThrow("HTTPS");
  });

  it("uses a direct WebRTC data channel when the host answers with SDP", async () => {
    const host = createEphemeralIdentity();
    const fake = new FakeWebConsole(host);
    const peer = new FakePeerConnection();
    const session = new WebKernelSession({
      ...fake.options,
      peerConnectionFactory: () => peer,
    });

    await session.connect({ hostDeviceCode: host.deviceCode, permission: "control" });
    const request = await fake.waitForPeer("session.request");
    expect(request.body.offer).toEqual({ type: "offer", sdp: "v=0\r\nbrowser-offer" });
    const candidate = await fake.waitForPeer("session.candidate");
    expect((candidate.body.candidate as Record<string, unknown>).candidate).toContain("candidate:1");

    const responder = NdHs2Handshake.createResponder(host);
    let hostChannel: SecureChannel | null = null;
    const errors: unknown[] = [];
    peer.channel.onSend = (bytes) => {
      try {
        if (!responder.complete) {
          const step = responder.accept(bytes);
          if (step.completed) {
            hostChannel = responder.takeChannel();
          }
          for (const outbound of step.outbound) {
            peer.channel.receive(outbound);
          }
        }
      } catch (error) {
        errors.push(error);
      }
    };

    fake.sessionState = 1;
    fake.sendPeer("session.accept", {
      sessionId: fake.currentSessionId,
      hostPublicKey: base64UrlEncode(host.publicKey),
      answer: { type: "answer", sdp: "v=0\r\nhost-answer" },
    });

    const connected = await session.waitForPhase(["connected"], 3000);
    expect(connected.mode).toBe("direct");
    expect(connected.detail).toBe("已连接（P2P 直连）");
    expect(connected.sas).toBe(responder.sasCode);
    expect(peer.remoteDescription?.sdp).toContain("host-answer");
    expect(errors).toEqual([]);
    expect(hostChannel).not.toBeNull();
    expect(fake.relayTokenCalls).toBe(0);
    expect(fake.relaySockets).toHaveLength(0);

    await session.hangup();
    expect(hostChannel!.sendCounter >= 0n).toBe(true);
  });

  it("falls back to the relay when the direct data channel never opens", async () => {
    const host = createEphemeralIdentity();
    const fake = new FakeWebConsole(host);
    const relayHost = new FakeRelayHost(host);
    fake.onRelay = (socket) => relayHost.attach(socket);
    const peer = new FakePeerConnection();
    peer.autoOpen = false;

    const session = new WebKernelSession({
      ...fake.options,
      peerConnectionFactory: () => peer,
      directTimeoutMs: 80,
    });
    await session.connect({ hostDeviceCode: host.deviceCode });
    await fake.waitForPeer("session.request");

    fake.sessionState = 1;
    fake.sendPeer("session.accept", {
      sessionId: fake.currentSessionId,
      hostPublicKey: base64UrlEncode(host.publicKey),
      answer: { type: "answer", sdp: "v=0\r\nhost-answer" },
    });

    const connected = await session.waitForPhase(["connected"], 3000);
    expect(connected.mode).toBe("relay");
    expect(connected.detail).toBe("已连接（零知识中继）");
    expect(peer.connectionState).toBe("closed");
    expect(fake.relayTokenCalls).toBe(1);
    expect(fake.relaySockets).toHaveLength(1);
    expect(connected.sas).toBe(relayHost.responder.sasCode);

    await session.hangup();
  });

  it("pins the host key to the requested device code and reports host rejection", async () => {
    const host = createEphemeralIdentity();
    const other = createEphemeralIdentity();
    const fake = new FakeWebConsole(host);
    fake.ticketHostPublicKey = base64UrlEncode(other.publicKey);

    const mismatch = new WebKernelSession({ ...fake.options, peerConnectionFactory: null });
    await expect(mismatch.connect({ hostDeviceCode: host.deviceCode })).rejects.toThrow(
      "主机公钥与设备码不匹配。",
    );
    expect(mismatch.getState()).toMatchObject({
      phase: "failed",
      failureReason: "主机公钥与设备码不匹配。",
    });
    expect(fake.signalSockets).toHaveLength(0);

    const rejectedFake = new FakeWebConsole(host);
    const rejected = new WebKernelSession({
      ...rejectedFake.options,
      peerConnectionFactory: null,
    });
    await rejected.connect({ hostDeviceCode: host.deviceCode });
    await rejectedFake.waitForPeer("session.request");
    rejectedFake.sendPeer("session.reject", {
      sessionId: rejectedFake.currentSessionId,
      reason: "正在使用中",
    });
    const failed = await rejected.waitForPhase(["failed"], 2000);
    expect(failed.failureReason).toContain("正在使用中");
    expect(failed.detail).toContain("对方已拒绝");
    await waitUntil(() => rejectedFake.closeCalls === 1);
  });

  it("observes host rejection through session polling and remote hangup frames", async () => {
    const host = createEphemeralIdentity();
    const fake = new FakeWebConsole(host);
    const session = new WebKernelSession({
      ...fake.options,
      peerConnectionFactory: null,
    });
    await session.connect({ hostDeviceCode: host.deviceCode });
    await fake.waitForPeer("session.request");
    fake.sessionState = 3;
    const failed = await session.waitForPhase(["failed"], 2000);
    expect(failed.detail).toBe("对方已拒绝。");
    expect(failed.failureReason).toBe("对方已拒绝。");

    const remoteFake = new FakeWebConsole(host);
    const remote = new WebKernelSession({
      ...remoteFake.options,
      peerConnectionFactory: null,
    });
    await remote.connect({ hostDeviceCode: host.deviceCode });
    await remoteFake.waitForPeer("session.request");
    remoteFake.sendPeer("session.hangup", {
      sessionId: remoteFake.currentSessionId,
      reason: "本机用户挂断",
    });
    const disconnected = await remote.waitForPhase(["disconnected"], 2000);
    expect(disconnected.detail).toContain("对方已挂断");
    expect(disconnected.detail).toContain("本机用户挂断");
  });
});
