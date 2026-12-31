import {
  readUInt16BE,
  readUInt24BE,
  readUInt64BE,
  toUint8Array,
  utf8Decode,
  utf8Encode,
  writeUInt16BE,
  writeUInt24BE,
  writeUInt32BE,
  writeUInt64BE,
} from "./bytes";
import { KernelProtocolError } from "./ndhs2";

export const FRAME_MAGIC = 0x4e44;
export const FRAME_HEADER_SIZE = 42;
export const FRAME_VERSION = 1;
export const PROTOCOL_VERSION = "nd/1";
export const MAX_CONTROL_PAYLOAD = 1024 * 1024;

export const FrameType = {
  Hello: 0x01,
  Signal: 0x62,
  Stats: 0x50,
  Ping: 0x51,
  Pong: 0x52,
  Disconnect: 0x60,
  Error: 0x7f,
} as const;

export interface WebSocketLike {
  binaryType: string;
  readyState: number;
  send(data: ArrayBuffer | ArrayBufferView | string): void;
  close(code?: number, reason?: string): void;
  addEventListener(type: string, listener: (event: unknown) => void): void;
  removeEventListener?(type: string, listener: (event: unknown) => void): void;
}

export interface DecodedFrame {
  type: number;
  flags: number;
  sessionId: bigint;
  sequence: bigint;
  streamId: number;
  payload: Uint8Array;
}

export interface ControlMessage {
  type: string;
  id?: string;
  replyTo?: string;
  sentAt?: string;
  payload?: unknown;
}

export interface SignalPeerPayload {
  kind: string;
  body: unknown;
  targetDeviceCode?: string;
  fromDeviceCode?: string;
  sessionId?: string;
}

export interface SignalHelloAck {
  protocol: string;
  sessionId: string;
  serverVersion: string;
  serverTimeUtc: string;
}

export function encodeFrame(
  type: number,
  payload: Uint8Array,
  sessionId = 0n,
  sequence = 0n,
  streamId = 0,
  flags = 0,
): Uint8Array {
  if (payload.length > 0xff_ffff) {
    throw new KernelProtocolError(1016, "信令帧超过长度上限。");
  }
  const frame = new Uint8Array(FRAME_HEADER_SIZE + payload.length);
  frame[0] = 0x4e;
  frame[1] = 0x44;
  frame[2] = FRAME_VERSION;
  frame[3] = type & 0xff;
  writeUInt16BE(frame, 4, flags);
  frame[6] = FRAME_HEADER_SIZE;
  writeUInt24BE(frame, 7, payload.length);
  writeUInt64BE(frame, 10, sessionId);
  writeUInt64BE(frame, 18, sequence);
  writeUInt64BE(frame, 26, BigInt(Date.now()) * 1000n);
  writeUInt32BE(frame, 34, streamId);
  writeUInt32BE(frame, 38, 0);
  frame.set(payload, FRAME_HEADER_SIZE);
  return frame;
}

export function decodeFrame(data: Uint8Array): DecodedFrame {
  if (data.length < FRAME_HEADER_SIZE) {
    throw new KernelProtocolError(1016, "帧短于协议头。");
  }
  if (data[0] !== 0x4e || data[1] !== 0x44) {
    throw new KernelProtocolError(1016, "帧魔数无效。");
  }
  if (data[2] !== FRAME_VERSION) {
    throw new KernelProtocolError(1010, "协议版本不匹配。");
  }
  if (data[6] !== FRAME_HEADER_SIZE) {
    throw new KernelProtocolError(1016, "帧头长度无效。");
  }
  const payloadLength = readUInt24BE(data, 7);
  if (data.length !== FRAME_HEADER_SIZE + payloadLength) {
    throw new KernelProtocolError(1016, "帧长度不匹配。");
  }
  return {
    type: data[3]!,
    flags: readUInt16BE(data, 4),
    sessionId: readUInt64BE(data, 10),
    sequence: readUInt64BE(data, 18),
    streamId:
      data[34]! * 0x1000000 +
      ((data[35]! << 16) | (data[36]! << 8) | data[37]!),
    payload: data.slice(FRAME_HEADER_SIZE),
  };
}

export function encodeControl(
  type: string,
  payload: unknown,
  extra: Partial<ControlMessage> = {},
): Uint8Array {
  const message: ControlMessage = {
    type,
    sentAt: new Date().toISOString(),
    payload,
    ...extra,
  };
  return utf8Encode(JSON.stringify(message));
}

export function decodeControl(payload: Uint8Array): ControlMessage {
  const parsed = JSON.parse(utf8Decode(payload)) as ControlMessage | null;
  if (!parsed || typeof parsed.type !== "string" || parsed.type.length === 0) {
    throw new KernelProtocolError(1016, "控制消息格式无效。");
  }
  return parsed;
}

export interface SignalClientOptions {
  webSocketFactory: (url: string) => WebSocketLike;
  onPeer?: (payload: SignalPeerPayload) => void;
  onError?: (error: KernelProtocolError) => void;
  onClose?: (reason: string) => void;
  onLog?: (level: "info" | "warn" | "error", message: string) => void;
}

interface PendingPing {
  resolve: (rttMs: number) => void;
  reject: (error: Error) => void;
  timer: ReturnType<typeof setTimeout>;
  sentAt: number;
}

export class SignalClient {
  private readonly options: SignalClientOptions;
  private socket: WebSocketLike | null = null;
  private sequence = 0n;
  private sessionId = 0n;
  private sessionIdHex = "";
  private opened = false;
  private closed = false;
  private helloPending: {
    resolve: (ack: SignalHelloAck) => void;
    reject: (error: Error) => void;
    timer: ReturnType<typeof setTimeout>;
  } | null = null;
  private readonly pings = new Map<number, PendingPing>();
  private pingNonce = 0;

  constructor(options: SignalClientOptions) {
    this.options = options;
  }

  get signalSessionId(): string {
    return this.sessionIdHex;
  }

  get isOpen(): boolean {
    return this.opened && !this.closed;
  }

  async connect(url: string, timeoutMs = 10_000): Promise<void> {
    if (this.socket) {
      throw new Error("信令连接已创建。");
    }
    const socket = this.options.webSocketFactory(url);
    this.socket = socket;
    socket.binaryType = "arraybuffer";
    socket.addEventListener("message", (event) => {
      void this.handleMessage(event);
    });
    socket.addEventListener("close", (event) => {
      this.handleClose(event);
    });
    socket.addEventListener("error", () => {
      this.options.onLog?.("warn", "信令连接发生错误。");
    });

    await new Promise<void>((resolve, reject) => {
      let settled = false;
      const timer = setTimeout(() => {
        if (!settled) {
          settled = true;
          reject(new KernelProtocolError(1013, "信令连接超时。"));
        }
      }, timeoutMs);
      socket.addEventListener("open", () => {
        if (!settled) {
          settled = true;
          clearTimeout(timer);
          this.opened = true;
          resolve();
        }
      });
      socket.addEventListener("close", () => {
        if (!settled) {
          settled = true;
          clearTimeout(timer);
          reject(new KernelProtocolError(1004, "无法连接信令服务器。"));
        }
      });
      socket.addEventListener("error", () => {
        if (!settled) {
          settled = true;
          clearTimeout(timer);
          reject(new KernelProtocolError(1004, "无法连接信令服务器。"));
        }
      });
    });
  }

  async handshake(
    deviceCode: string,
    role: string,
    publicKeyBase64: string,
    timeoutMs = 10_000,
  ): Promise<SignalHelloAck> {
    const payload = encodeControl("signal.hello", {
      protocol: PROTOCOL_VERSION,
      deviceCode,
      role,
      publicKeyBase64,
    });
    this.sendFrame(FrameType.Hello, payload, 0n);
    const ack = await new Promise<SignalHelloAck>((resolve, reject) => {
      const timer = setTimeout(() => {
        this.helloPending = null;
        reject(new KernelProtocolError(1013, "信令握手超时。"));
      }, timeoutMs);
      this.helloPending = { resolve, reject, timer };
    });
    if (ack.protocol !== PROTOCOL_VERSION) {
      throw new KernelProtocolError(1010, "服务器协议版本不兼容。");
    }
    this.sessionIdHex = ack.sessionId;
    this.sessionId = BigInt(`0x${ack.sessionId || "0"}`);
    return ack;
  }

  async ping(timeoutMs = 5_000): Promise<number> {
    const nonce = this.nextNonce();
    const sentAt = Date.now();
    const promise = new Promise<number>((resolve, reject) => {
      const timer = setTimeout(() => {
        this.pings.delete(nonce);
        reject(new KernelProtocolError(1013, "信令心跳超时。"));
      }, timeoutMs);
      this.pings.set(nonce, { resolve, reject, timer, sentAt });
    });
    this.sendFrame(
      FrameType.Ping,
      encodeControl("signal.ping", { nonce }),
    );
    return promise;
  }

  sendPeer(targetDeviceCode: string, kind: string, body: unknown, sessionId?: string): void {
    const payload = encodeControl("signal.peer", {
      kind,
      body,
      targetDeviceCode,
      sessionId: sessionId ?? null,
    });
    this.sendFrame(FrameType.Signal, payload);
  }

  sendDisconnect(): void {
    if (!this.socket || !this.opened || this.closed) {
      return;
    }
    try {
      this.sendFrame(FrameType.Disconnect, new Uint8Array(0));
    } catch {
      // Closing a broken signaling socket is best effort.
    }
  }

  close(): void {
    if (this.closed) {
      return;
    }
    this.closed = true;
    this.opened = false;
    this.rejectPending(new KernelProtocolError(1004, "信令连接已关闭。"));
    const socket = this.socket;
    if (socket) {
      try {
        socket.close(1000, "bye");
      } catch {
        // Ignore close failures on an already broken socket.
      }
    }
  }

  private sendFrame(type: number, payload: Uint8Array, sessionIdOverride?: bigint): void {
    const socket = this.socket;
    if (!socket || !this.opened || this.closed) {
      throw new KernelProtocolError(1004, "信令连接未打开。");
    }
    const sequence = this.sequence++;
    const frame = encodeFrame(type, payload, sessionIdOverride ?? this.sessionId, sequence);
    socket.send(frame.slice().buffer);
  }

  private async handleMessage(event: unknown): Promise<void> {
    try {
      const data = (event as { data?: unknown })?.data;
      const bytes = await normalizeSocketData(data);
      if (!bytes) {
        return;
      }
      const frame = decodeFrame(bytes);
      if (frame.payload.length > MAX_CONTROL_PAYLOAD) {
        throw new KernelProtocolError(1016, "控制消息超过大小上限。");
      }
      const message = decodeControl(frame.payload);
      if (message.type === "signal.hello_ack") {
        const payload = message.payload as SignalHelloAck | undefined;
        if (!payload || typeof payload.sessionId !== "string") {
          throw new KernelProtocolError(1016, "hello_ack 载荷无效。");
        }
        const pending = this.helloPending;
        this.helloPending = null;
        if (pending) {
          clearTimeout(pending.timer);
          pending.resolve(payload);
        }
        return;
      }
      if (message.type === "signal.pong") {
        const payload = message.payload as { nonce?: number } | undefined;
        if (typeof payload?.nonce === "number") {
          const pending = this.pings.get(payload.nonce);
          if (pending) {
            this.pings.delete(payload.nonce);
            clearTimeout(pending.timer);
            pending.resolve(Math.max(0, Date.now() - pending.sentAt));
          }
        }
        return;
      }
      if (message.type === "signal.peer") {
        const payload = message.payload as SignalPeerPayload | undefined;
        if (payload && typeof payload.kind === "string") {
          this.options.onPeer?.(payload);
        }
        return;
      }
      if (message.type === "signal.error") {
        const payload = message.payload as { code?: number; message?: string } | undefined;
        const error = new KernelProtocolError(
          typeof payload?.code === "number" ? payload.code : 1016,
          typeof payload?.message === "string" ? payload.message : "信令错误。",
        );
        const pending = this.helloPending;
        if (pending) {
          this.helloPending = null;
          clearTimeout(pending.timer);
          pending.reject(error);
          return;
        }
        this.options.onError?.(error);
      }
    } catch (error) {
      this.options.onError?.(
        error instanceof KernelProtocolError
          ? error
          : new KernelProtocolError(1016, "无法解析信令帧。"),
      );
    }
  }

  private handleClose(event: unknown): void {
    if (this.closed) {
      return;
    }
    this.closed = true;
    this.opened = false;
    const code = (event as { code?: number })?.code;
    this.rejectPending(new KernelProtocolError(1004, "信令连接已断开。"));
    this.options.onClose?.(typeof code === "number" ? `信令连接已断开（${code}）。` : "信令连接已断开。");
  }

  private rejectPending(error: Error): void {
    if (this.helloPending) {
      const pending = this.helloPending;
      this.helloPending = null;
      clearTimeout(pending.timer);
      pending.reject(error);
    }
    for (const pending of this.pings.values()) {
      clearTimeout(pending.timer);
      pending.reject(error);
    }
    this.pings.clear();
  }

  private nextNonce(): number {
    this.pingNonce = (this.pingNonce + 1) % 0x7fffffff;
    return Date.now() * 1000 + this.pingNonce;
  }
}

async function normalizeSocketData(data: unknown): Promise<Uint8Array | null> {
  if (!data) {
    return null;
  }
  if (data instanceof ArrayBuffer || ArrayBuffer.isView(data)) {
    return toUint8Array(data as ArrayBuffer | ArrayBufferView);
  }
  if (typeof Blob !== "undefined" && data instanceof Blob) {
    return new Uint8Array(await data.arrayBuffer());
  }
  if (typeof data === "string") {
    return utf8Encode(data);
  }
  return null;
}
