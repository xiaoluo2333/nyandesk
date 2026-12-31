import { KernelProtocolError } from "./ndhs2";
import { DataChannelTransport, type MessageTransport, type RtcDataChannelLike } from "./transports";

export interface RtcSessionDescriptionLike {
  type: string;
  sdp: string;
}

export interface RtcIceCandidateInitLike {
  candidate: string;
  sdpMid?: string | null;
  sdpMLineIndex?: number | null;
  usernameFragment?: string | null;
}

export interface RtcPeerConnectionLike {
  signalingState: string;
  iceGatheringState: string;
  localDescription: RtcSessionDescriptionLike | null;
  remoteDescription: RtcSessionDescriptionLike | null;
  createDataChannel(label: string, options?: { ordered?: boolean }): RtcDataChannelLike;
  createOffer(): Promise<RtcSessionDescriptionLike>;
  setLocalDescription(description: RtcSessionDescriptionLike): Promise<void>;
  setRemoteDescription(description: RtcSessionDescriptionLike): Promise<void>;
  addIceCandidate(candidate: RtcIceCandidateInitLike): Promise<void>;
  close(): void;
  addEventListener(type: string, listener: (event: unknown) => void): void;
}

export type RtcPeerConnectionFactory = (configuration: {
  iceServers: unknown[];
}) => RtcPeerConnectionLike;

export interface DirectWebRtcOptions {
  peerConnectionFactory?: RtcPeerConnectionFactory | null;
  gatherTimeoutMs?: number;
  onCandidate?: (candidate: RtcIceCandidateInitLike) => void;
  onLog?: (level: "info" | "warn" | "error", message: string) => void;
}

/** Browser-side WebRTC data-channel attempt; direct P2P is always tried first. */
export class DirectWebRtcAttempt {
  readonly offer: RtcSessionDescriptionLike;
  private readonly pc: RtcPeerConnectionLike;
  private readonly channel: RtcDataChannelLike;
  private readonly transport: DataChannelTransport;
  private readonly remoteCandidates: RtcIceCandidateInitLike[] = [];
  private closed = false;

  private constructor(
    pc: RtcPeerConnectionLike,
    channel: RtcDataChannelLike,
    offer: RtcSessionDescriptionLike,
  ) {
    this.pc = pc;
    this.channel = channel;
    this.offer = offer;
    this.transport = new DataChannelTransport(channel);
  }

  static async create(options: DirectWebRtcOptions): Promise<DirectWebRtcAttempt | null> {
    const factory =
      options.peerConnectionFactory !== undefined
        ? options.peerConnectionFactory
        : typeof RTCPeerConnection !== "undefined"
          ? (configuration: { iceServers: unknown[] }) =>
              new RTCPeerConnection(configuration as RTCConfiguration) as unknown as RtcPeerConnectionLike
          : null;
    if (!factory) {
      return null;
    }

    const pc = factory({ iceServers: [] });
    let channel: RtcDataChannelLike;
    try {
      channel = pc.createDataChannel("nyandesk", { ordered: true });

      pc.addEventListener("icecandidate", (event) => {
        const candidate = (event as { candidate?: RtcIceCandidateInitLike | null })?.candidate;
        if (candidate) {
          options.onCandidate?.({
            candidate: candidate.candidate,
            sdpMid: candidate.sdpMid ?? null,
            sdpMLineIndex: candidate.sdpMLineIndex ?? null,
            usernameFragment: candidate.usernameFragment ?? null,
          });
        }
      });

      const offer = await pc.createOffer();
      await pc.setLocalDescription(offer);
      await waitForIceGathering(pc, options.gatherTimeoutMs ?? 1200);
      const local = pc.localDescription ?? offer;
      return new DirectWebRtcAttempt(pc, channel, { type: local.type, sdp: local.sdp });
    } catch (error) {
      try {
        pc.close();
      } catch {
        // Ignore close failures while unwinding a failed setup.
      }
      throw error;
    }
  }

  get messageTransport(): MessageTransport {
    return this.transport;
  }

  async applyAnswer(answer: RtcSessionDescriptionLike): Promise<void> {
    if (this.closed) {
      throw new KernelProtocolError(1004, "直连已关闭。");
    }
    await this.pc.setRemoteDescription({ type: answer.type || "answer", sdp: answer.sdp });
    for (const candidate of this.remoteCandidates.splice(0)) {
      await this.pc.addIceCandidate(candidate);
    }
  }

  async addRemoteCandidate(candidate: RtcIceCandidateInitLike): Promise<void> {
    if (this.closed) {
      return;
    }
    if (!this.pc.remoteDescription) {
      this.remoteCandidates.push(candidate);
      return;
    }
    try {
      await this.pc.addIceCandidate(candidate);
    } catch {
      // A stale candidate is harmless; ICE continues with the others.
    }
  }

  async waitOpen(timeoutMs = 5000): Promise<MessageTransport> {
    if (this.channel.readyState === "open") {
      return this.transport;
    }
    if (this.closed) {
      throw new KernelProtocolError(1004, "直连已关闭。");
    }
    const initialConnectionState = (this.pc as { connectionState?: string }).connectionState;
    if (initialConnectionState === "failed" || initialConnectionState === "closed") {
      throw new KernelProtocolError(1004, "直连失败，将回落中继。");
    }
    await new Promise<void>((resolve, reject) => {
      let settled = false;
      const finish = (error?: Error): void => {
        if (settled) {
          return;
        }
        settled = true;
        clearTimeout(timer);
        if (error) {
          reject(error);
        } else {
          resolve();
        }
      };
      const timer = setTimeout(
        () => finish(new KernelProtocolError(1013, "直连超时，将回落中继。")),
        timeoutMs,
      );
      this.channel.addEventListener("open", () => finish());
      this.channel.addEventListener("close", () => finish(new KernelProtocolError(1004, "直连数据通道已关闭。")));
      this.channel.addEventListener("error", () => finish(new KernelProtocolError(1016, "直连数据通道错误。")));
      this.pc.addEventListener("connectionstatechange", () => {
        const state = (this.pc as { connectionState?: string }).connectionState;
        if (state === "failed" || state === "closed") {
          finish(new KernelProtocolError(1004, "直连失败，将回落中继。"));
        }
      });
    });
    return this.transport;
  }

  close(): void {
    if (this.closed) {
      return;
    }
    this.closed = true;
    void this.transport.close();
    try {
      this.pc.close();
    } catch {
      // Ignore close failures on an already closed peer connection.
    }
  }
}

function waitForIceGathering(pc: RtcPeerConnectionLike, timeoutMs: number): Promise<void> {
  if (pc.iceGatheringState === "complete") {
    return Promise.resolve();
  }
  return new Promise<void>((resolve) => {
    let settled = false;
    const finish = (): void => {
      if (settled) {
        return;
      }
      settled = true;
      clearTimeout(timer);
      resolve();
    };
    const timer = setTimeout(finish, timeoutMs);
    pc.addEventListener("icegatheringstatechange", () => {
      if (pc.iceGatheringState === "complete") {
        finish();
      }
    });
    pc.addEventListener("icecandidate", (event) => {
      if (!(event as { candidate?: unknown })?.candidate) {
        finish();
      }
    });
  });
}
