import { toUint8Array } from "./bytes";
import { KernelProtocolError } from "./ndhs2";
import type { WebSocketLike } from "./signaling";

/** Message-oriented transport used for ND-HS/2 handshake and encrypted frames. */
export interface MessageTransport {
  readonly kind: string;
  send(message: Uint8Array): Promise<void>;
  receive(): Promise<Uint8Array | null>;
  close(): Promise<void>;
}

abstract class QueueTransport implements MessageTransport {
  readonly kind: string;
  protected readonly queue: Uint8Array[] = [];
  protected readonly waiters: Array<(value: Uint8Array | null) => void> = [];
  protected closed = false;

  protected constructor(kind: string) {
    this.kind = kind;
  }

  abstract send(message: Uint8Array): Promise<void>;

  abstract close(): Promise<void>;

  receive(): Promise<Uint8Array | null> {
    const queued = this.queue.shift();
    if (queued) {
      return Promise.resolve(queued);
    }
    if (this.closed) {
      return Promise.resolve(null);
    }
    return new Promise<Uint8Array | null>((resolve) => {
      this.waiters.push(resolve);
    });
  }

  protected pushInbound(bytes: Uint8Array): void {
    const waiter = this.waiters.shift();
    if (waiter) {
      waiter(bytes);
      return;
    }
    this.queue.push(bytes);
  }

  protected markClosed(): void {
    if (this.closed) {
      return;
    }
    this.closed = true;
    for (const waiter of this.waiters.splice(0)) {
      waiter(null);
    }
  }
}

function normalizeBinaryData(data: unknown): Uint8Array | null {
  if (!data) {
    return null;
  }
  if (data instanceof ArrayBuffer || ArrayBuffer.isView(data)) {
    return toUint8Array(data as ArrayBuffer | ArrayBufferView);
  }
  return null;
}

export class WebSocketTransport extends QueueTransport {
  private readonly socket: WebSocketLike;

  private constructor(socket: WebSocketLike, kind: string) {
    super(kind);
    this.socket = socket;
    socket.binaryType = "arraybuffer";
    socket.addEventListener("message", (event) => {
      const bytes = normalizeBinaryData((event as { data?: unknown })?.data);
      if (bytes) {
        this.pushInbound(bytes.slice());
      }
    });
    socket.addEventListener("close", () => this.markClosed());
    socket.addEventListener("error", () => this.markClosed());
  }

  static async connect(
    url: string,
    factory: (url: string) => WebSocketLike,
    kind: string,
    timeoutMs = 10_000,
  ): Promise<WebSocketTransport> {
    const socket = factory(url);
    const transport = new WebSocketTransport(socket, kind);
    try {
      await new Promise<void>((resolve, reject) => {
        let settled = false;
        const timer = setTimeout(() => {
          if (!settled) {
            settled = true;
            reject(new KernelProtocolError(1013, "数据通道连接超时。"));
          }
        }, timeoutMs);
        socket.addEventListener("open", () => {
          if (!settled) {
            settled = true;
            clearTimeout(timer);
            resolve();
          }
        });
        socket.addEventListener("close", () => {
          if (!settled) {
            settled = true;
            clearTimeout(timer);
            reject(new KernelProtocolError(1004, "数据通道连接已关闭。"));
          }
        });
        socket.addEventListener("error", () => {
          if (!settled) {
            settled = true;
            clearTimeout(timer);
            reject(new KernelProtocolError(1004, "无法连接数据通道。"));
          }
        });
      });
    } catch (error) {
      await transport.close();
      throw error;
    }
    return transport;
  }

  async send(message: Uint8Array): Promise<void> {
    if (this.closed || this.socket.readyState !== 1) {
      throw new KernelProtocolError(1004, "数据通道未打开。");
    }
    this.socket.send(message.slice().buffer);
  }

  async close(): Promise<void> {
    if (this.closed) {
      return;
    }
    this.markClosed();
    try {
      this.socket.close(1000, "bye");
    } catch {
      // Ignore close failures on an already broken socket.
    }
  }
}

export interface RtcDataChannelLike {
  readyState: string;
  binaryType?: string;
  send(data: ArrayBuffer | ArrayBufferView | string): void;
  close(): void;
  addEventListener(type: string, listener: (event: unknown) => void): void;
}

export class DataChannelTransport extends QueueTransport {
  private readonly channel: RtcDataChannelLike;

  constructor(channel: RtcDataChannelLike) {
    super("webrtc/datachannel");
    this.channel = channel;
    channel.binaryType = "arraybuffer";
    channel.addEventListener("message", (event) => {
      const bytes = normalizeBinaryData((event as { data?: unknown })?.data);
      if (bytes) {
        this.pushInbound(bytes.slice());
      }
    });
    channel.addEventListener("close", () => this.markClosed());
    channel.addEventListener("error", () => this.markClosed());
  }

  async send(message: Uint8Array): Promise<void> {
    if (this.closed || this.channel.readyState !== "open") {
      throw new KernelProtocolError(1004, "WebRTC 数据通道未打开。");
    }
    this.channel.send(message.slice().buffer);
  }

  async close(): Promise<void> {
    if (this.closed) {
      return;
    }
    this.markClosed();
    try {
      this.channel.close();
    } catch {
      // Ignore close failures on an already closed channel.
    }
  }
}
