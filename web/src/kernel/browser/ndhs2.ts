import { ed25519, x25519 } from "@noble/curves/ed25519.js";
import { expand, extract } from "@noble/hashes/hkdf.js";
import { hmac } from "@noble/hashes/hmac.js";
import { sha256 } from "@noble/hashes/sha2.js";
import {
  bytesEqual,
  concatBytes,
  isAllZero,
  randomBytes,
  readUInt16BE,
  readUInt64BE,
  utf8Encode,
  writeUInt16BE,
  writeUInt24BE,
  writeUInt32BE,
  writeUInt64BE,
} from "./bytes";
import { verifyEd25519, type EphemeralIdentity } from "./identity";

export const HANDSHAKE_VERSION = 2;
const NONCE_SIZE = 32;
const MAC_SIZE = 32;
const SIGNATURE_SIZE = 64;
const SIGNATURE_DOMAIN = utf8Encode("ND-HS/2\0");
const FINISHED_DOMAIN = utf8Encode("nd/hs2/finished");
const HEADER_SIZE = 42;
const TAG_SIZE = 16;

export type NdHs2Role = "initiator" | "responder";

export class KernelProtocolError extends Error {
  readonly code: number;

  constructor(code: number, message: string) {
    super(message);
    this.name = "KernelProtocolError";
    this.code = code;
  }
}

export interface NdHs2StepResult {
  outbound: Uint8Array[];
  completed: boolean;
}

enum HandshakeMessageType {
  ClientHello = 1,
  ServerHello = 2,
  ClientAuth = 3,
  ClientFinished = 4,
  ServerFinished = 5,
}

function encodeMessage(type: HandshakeMessageType, body: Uint8Array): Uint8Array {
  const message = new Uint8Array(3 + body.length);
  message[0] = type;
  writeUInt16BE(message, 1, body.length);
  message.set(body, 3);
  return message;
}

function readMessage(message: Uint8Array): { type: HandshakeMessageType; body: Uint8Array } {
  if (message.length < 3) {
    throw new KernelProtocolError(1016, "握手消息被截断。");
  }
  const length = readUInt16BE(message, 1);
  if (message.length !== 3 + length) {
    throw new KernelProtocolError(1016, "握手消息长度不匹配。");
  }
  const type = message[0] as HandshakeMessageType;
  if (type < HandshakeMessageType.ClientHello || type > HandshakeMessageType.ServerFinished) {
    throw new KernelProtocolError(1016, "未知握手消息类型。");
  }
  return { type, body: message.slice(3) };
}

function buildSignatureInput(domain: Uint8Array, role: string, transcript: Uint8Array): Uint8Array {
  return concatBytes(domain, utf8Encode(role), new Uint8Array([0]), transcript);
}

function finishedMac(key: Uint8Array, transcript: Uint8Array): Uint8Array {
  return hmac(sha256, key, concatBytes(FINISHED_DOMAIN, transcript));
}

/** Sliding 1024-packet replay window matching NyanDesk.Protocol.Security.ReplayWindow. */
export class ReplayWindow {
  private readonly bits: Uint8Array;
  private highest = 0n;
  private hasValue = false;

  constructor(readonly size = 1024) {
    this.bits = new Uint8Array(size);
  }

  wouldAccept(sequence: bigint): boolean {
    if (!this.hasValue || sequence > this.highest) {
      return true;
    }
    const distance = this.highest - sequence;
    if (distance >= BigInt(this.size)) {
      return false;
    }
    return this.bits[Number(distance)] === 0;
  }

  tryAccept(sequence: bigint): boolean {
    if (!this.hasValue) {
      this.hasValue = true;
      this.highest = sequence;
      this.bits[0] = 1;
      return true;
    }
    if (sequence > this.highest) {
      const shift = Number(sequence - this.highest);
      if (shift >= this.size) {
        this.bits.fill(0);
      } else {
        this.bits.copyWithin(shift, 0, this.size - shift);
        this.bits.fill(0, 0, shift);
      }
      this.highest = sequence;
      this.bits[0] = 1;
      return true;
    }
    const distance = this.highest - sequence;
    if (distance >= BigInt(this.size)) {
      return false;
    }
    const index = Number(distance);
    if (this.bits[index] !== 0) {
      return false;
    }
    this.bits[index] = 1;
    return true;
  }

  reset(): void {
    this.bits.fill(0);
    this.highest = 0n;
    this.hasValue = false;
  }
}

export interface DecodedSecureFrame {
  type: number;
  flags: number;
  sessionId: bigint;
  sequence: bigint;
  streamId: number;
  payload: Uint8Array;
}

/** AES-256-GCM data channel established by ND-HS/2. */
export class SecureChannel {
  private sendKey: Uint8Array;
  private receiveKey: Uint8Array;
  private readonly sendSalt: Uint8Array;
  private readonly receiveSalt: Uint8Array;
  private readonly isInitiator: boolean;
  private sendCryptoKey: CryptoKey | null = null;
  private receiveCryptoKey: CryptoKey | null = null;
  private sendSequence = 0n;
  private readonly replayWindow = new ReplayWindow();

  constructor(
    clientToServerKey: Uint8Array,
    serverToClientKey: Uint8Array,
    clientNonceSalt: Uint8Array,
    serverNonceSalt: Uint8Array,
    isInitiator: boolean,
  ) {
    this.isInitiator = isInitiator;
    this.sendKey = isInitiator ? clientToServerKey : serverToClientKey;
    this.receiveKey = isInitiator ? serverToClientKey : clientToServerKey;
    this.sendSalt = isInitiator ? clientNonceSalt : serverNonceSalt;
    this.receiveSalt = isInitiator ? serverNonceSalt : clientNonceSalt;
  }

  get initiator(): boolean {
    return this.isInitiator;
  }

  get sendCounter(): bigint {
    return this.sendSequence;
  }

  async encrypt(
    type: number,
    payload: Uint8Array,
    sessionId = 0n,
    streamId = 0,
    flags = 0,
  ): Promise<Uint8Array> {
    if (payload.length > 0xff_ffff - TAG_SIZE) {
      throw new KernelProtocolError(1016, "载荷超过安全帧上限。");
    }
    const sequence = this.sendSequence;
    const header = new Uint8Array(HEADER_SIZE);
    header[0] = 0x4e;
    header[1] = 0x44;
    header[2] = 1;
    header[3] = type & 0xff;
    writeUInt16BE(header, 4, flags);
    header[6] = HEADER_SIZE;
    writeUInt24BE(header, 7, payload.length + TAG_SIZE);
    writeUInt64BE(header, 10, sessionId);
    writeUInt64BE(header, 18, sequence);
    writeUInt64BE(header, 26, BigInt(Math.floor(nowMicroseconds())));
    writeUInt32BE(header, 34, streamId);
    writeUInt32BE(header, 38, 0);

    const nonce = new Uint8Array(12);
    nonce.set(this.sendSalt, 0);
    writeUInt64BE(nonce, 4, sequence);

    const key = await this.getKey("send");
    const encrypted = new Uint8Array(
      await crypto.subtle.encrypt(
        { name: "AES-GCM", iv: nonce, additionalData: header, tagLength: TAG_SIZE * 8 },
        key,
        toBufferSource(payload),
      ),
    );
    this.sendSequence++;
    return concatBytes(header, encrypted);
  }

  async decrypt(frameBytes: Uint8Array): Promise<DecodedSecureFrame> {
    if (frameBytes.length < HEADER_SIZE) {
      throw new KernelProtocolError(1016, "安全帧短于头部。");
    }
    if (frameBytes[0] !== 0x4e || frameBytes[1] !== 0x44) {
      throw new KernelProtocolError(1016, "安全帧魔数无效。");
    }
    if (frameBytes[2] !== 1) {
      throw new KernelProtocolError(1010, "协议版本不匹配。");
    }
    if (frameBytes[6] !== HEADER_SIZE) {
      throw new KernelProtocolError(1016, "安全帧头长度无效。");
    }
    const payloadLength = (frameBytes[7]! << 16) | (frameBytes[8]! << 8) | frameBytes[9]!;
    if (payloadLength < TAG_SIZE || frameBytes.length !== HEADER_SIZE + payloadLength) {
      throw new KernelProtocolError(1016, "安全帧长度不匹配。");
    }

    const type = frameBytes[3]!;
    const flags = readUInt16BE(frameBytes, 4);
    const sessionId = readUInt64BE(frameBytes, 10);
    const sequence = readUInt64BE(frameBytes, 18);
    const streamId = ((frameBytes[34]! * 0x1000000) +
      (((frameBytes[35]! << 16) | (frameBytes[36]! << 8) | frameBytes[37]!)));

    if (!this.replayWindow.wouldAccept(sequence)) {
      throw new KernelProtocolError(1011, "检测到重放或过期帧。");
    }

    const nonce = new Uint8Array(12);
    nonce.set(this.receiveSalt, 0);
    writeUInt64BE(nonce, 4, sequence);
    const header = frameBytes.subarray(0, HEADER_SIZE);
    const cipherText = frameBytes.subarray(HEADER_SIZE);
    let plaintext: Uint8Array;
    try {
      const key = await this.getKey("receive");
      plaintext = new Uint8Array(
        await crypto.subtle.decrypt(
          { name: "AES-GCM", iv: nonce, additionalData: toBufferSource(header), tagLength: TAG_SIZE * 8 },
          key,
          toBufferSource(cipherText),
        ),
      );
    } catch {
      throw new KernelProtocolError(1012, "密文校验失败。");
    }

    if (!this.replayWindow.tryAccept(sequence)) {
      throw new KernelProtocolError(1011, "检测到重放帧。");
    }

    return { type, flags, sessionId, sequence, streamId, payload: plaintext };
  }

  dispose(): void {
    this.sendKey.fill(0);
    this.receiveKey.fill(0);
    this.sendCryptoKey = null;
    this.receiveCryptoKey = null;
  }

  private async getKey(direction: "send" | "receive"): Promise<CryptoKey> {
    if (direction === "send") {
      if (!this.sendCryptoKey) {
        this.sendCryptoKey = await crypto.subtle.importKey(
          "raw",
          toBufferSource(this.sendKey),
          "AES-GCM",
          false,
          ["encrypt"],
        );
      }
      return this.sendCryptoKey;
    }
    if (!this.receiveCryptoKey) {
      this.receiveCryptoKey = await crypto.subtle.importKey(
        "raw",
        toBufferSource(this.receiveKey),
        "AES-GCM",
        false,
        ["decrypt"],
      );
    }
    return this.receiveCryptoKey;
  }
}

function toBufferSource(bytes: Uint8Array): ArrayBuffer {
  return bytes.slice().buffer as ArrayBuffer;
}

function nowMicroseconds(): number {
  if (typeof performance !== "undefined" && typeof performance.now === "function") {
    return Math.floor(performance.now() * 1000);
  }
  return Date.now() * 1000;
}

/**
 * ND-HS/2 handshake mirroring NyanDesk.Protocol.Security.NdHs2Handshake.
 * Initiator is the controller, responder is the host.
 */
export class NdHs2Handshake {
  private readonly role: NdHs2Role;
  private readonly identity: EphemeralIdentity;
  private readonly transcript: Uint8Array[] = [];
  private readonly ephemeralSecret: Uint8Array;
  private readonly ephemeralPublic: Uint8Array;
  private readonly localRandom: Uint8Array;

  private sharedSecret: Uint8Array | null = null;
  private clientRandom: Uint8Array | null = null;
  private serverRandom: Uint8Array | null = null;
  private peerPublicKeyBytes: Uint8Array | null = null;
  private clientFinishedKey = new Uint8Array(0);
  private serverFinishedKey = new Uint8Array(0);
  private channel: SecureChannel | null = null;
  private state = "created";
  private sas: string | null = null;

  constructor(identity: EphemeralIdentity, role: NdHs2Role) {
    this.identity = identity;
    this.role = role;
    this.ephemeralSecret = randomBytes(32);
    this.ephemeralPublic = x25519.getPublicKey(this.ephemeralSecret);
    this.localRandom = randomBytes(NONCE_SIZE);
  }

  static createInitiator(identity: EphemeralIdentity): NdHs2Handshake {
    return new NdHs2Handshake(identity, "initiator");
  }

  static createResponder(identity: EphemeralIdentity): NdHs2Handshake {
    return new NdHs2Handshake(identity, "responder");
  }

  get isInitiator(): boolean {
    return this.role === "initiator";
  }

  get stateName(): string {
    return this.state;
  }

  get complete(): boolean {
    return this.state === "complete";
  }

  get sasCode(): string | null {
    return this.sas;
  }

  get peerPublicKey(): Uint8Array | null {
    return this.peerPublicKeyBytes;
  }

  start(): Uint8Array {
    if (this.role !== "initiator") {
      throw new KernelProtocolError(1016, "只有发起方可以开始握手。");
    }
    if (this.state !== "created") {
      throw new KernelProtocolError(1016, "握手已经开始。");
    }
    this.clientRandom = this.localRandom;
    const body = new Uint8Array(1 + 4 + NONCE_SIZE + 32 + 32);
    body[0] = HANDSHAKE_VERSION;
    writeUInt32BE(body, 1, 0);
    body.set(this.localRandom, 5);
    body.set(this.ephemeralPublic, 5 + NONCE_SIZE);
    body.set(this.identity.publicKey, 5 + NONCE_SIZE + 32);
    const message = encodeMessage(HandshakeMessageType.ClientHello, body);
    this.transcript.push(message);
    this.state = "awaiting_server_hello";
    return message;
  }

  accept(message: Uint8Array): NdHs2StepResult {
    try {
      const { type, body } = readMessage(message);
      if (this.role === "responder") {
        if ((this.state === "created" || this.state === "awaiting_client_hello") &&
            type === HandshakeMessageType.ClientHello) {
          return this.acceptClientHello(body);
        }
        if (this.state === "awaiting_client_auth" && type === HandshakeMessageType.ClientAuth) {
          return this.acceptClientAuth(body);
        }
        if (this.state === "awaiting_client_finished" && type === HandshakeMessageType.ClientFinished) {
          return this.acceptClientFinished(body);
        }
      } else {
        if (this.state === "awaiting_server_hello" && type === HandshakeMessageType.ServerHello) {
          return this.acceptServerHello(body);
        }
        if (this.state === "awaiting_server_finished" && type === HandshakeMessageType.ServerFinished) {
          return this.acceptServerFinished(body);
        }
      }
      throw new KernelProtocolError(1012, `状态 ${this.state} 收到意外的握手消息 ${type}。`);
    } catch (error) {
      this.state = "failed";
      throw error;
    }
  }

  takeChannel(): SecureChannel {
    if (!this.channel) {
      throw new KernelProtocolError(1016, "握手尚未完成。");
    }
    const channel = this.channel;
    this.channel = null;
    return channel;
  }

  private acceptClientHello(body: Uint8Array): NdHs2StepResult {
    const expected = 1 + 4 + NONCE_SIZE + 32 + 32;
    if (body.length !== expected || body[0] !== HANDSHAKE_VERSION) {
      throw new KernelProtocolError(1010, "不支持的 ClientHello。");
    }
    this.clientRandom = body.slice(5, 5 + NONCE_SIZE);
    const clientEphemeral = body.slice(5 + NONCE_SIZE, 5 + NONCE_SIZE + 32);
    this.peerPublicKeyBytes = body.slice(5 + NONCE_SIZE + 32, 5 + NONCE_SIZE + 32 + 32);

    const clientHello = encodeMessage(HandshakeMessageType.ClientHello, body);
    this.transcript.push(clientHello);
    this.sharedSecret = this.agree(clientEphemeral);
    this.serverRandom = this.localRandom;

    const unsignedLength = 1 + 4 + NONCE_SIZE + 32 + 32;
    const serverHelloBody = new Uint8Array(unsignedLength + SIGNATURE_SIZE);
    serverHelloBody[0] = HANDSHAKE_VERSION;
    writeUInt32BE(serverHelloBody, 1, 0);
    serverHelloBody.set(this.serverRandom, 5);
    serverHelloBody.set(this.ephemeralPublic, 5 + NONCE_SIZE);
    serverHelloBody.set(this.identity.publicKey, 5 + NONCE_SIZE + 32);
    const signedData = concatBytes(this.transcriptBytes(), serverHelloBody.subarray(0, unsignedLength));
    const signature = ed25519.sign(
      buildSignatureInput(SIGNATURE_DOMAIN, "server", signedData),
      this.identity.seed,
    );
    serverHelloBody.set(signature, unsignedLength);

    const serverHello = encodeMessage(HandshakeMessageType.ServerHello, serverHelloBody);
    this.transcript.push(serverHello);
    this.state = "awaiting_client_auth";
    return { outbound: [serverHello], completed: false };
  }

  private acceptServerHello(body: Uint8Array): NdHs2StepResult {
    const unsignedLength = 1 + 4 + NONCE_SIZE + 32 + 32;
    if (body.length !== unsignedLength + SIGNATURE_SIZE || body[0] !== HANDSHAKE_VERSION) {
      throw new KernelProtocolError(1010, "不支持的 ServerHello。");
    }
    this.serverRandom = body.slice(5, 5 + NONCE_SIZE);
    const serverEphemeral = body.slice(5 + NONCE_SIZE, 5 + NONCE_SIZE + 32);
    this.peerPublicKeyBytes = body.slice(5 + NONCE_SIZE + 32, unsignedLength);
    const signature = body.slice(unsignedLength, unsignedLength + SIGNATURE_SIZE);

    const signedData = concatBytes(this.transcriptBytes(), body.subarray(0, unsignedLength));
    if (!verifyEd25519(
      this.peerPublicKeyBytes,
      buildSignatureInput(SIGNATURE_DOMAIN, "server", signedData),
      signature,
    )) {
      throw new KernelProtocolError(1012, "ServerHello 签名无效。");
    }

    const serverHello = encodeMessage(HandshakeMessageType.ServerHello, body);
    this.transcript.push(serverHello);
    this.sharedSecret = this.agree(serverEphemeral);

    const transcript = this.transcriptBytes();
    const clientSignature = ed25519.sign(
      buildSignatureInput(SIGNATURE_DOMAIN, "client", transcript),
      this.identity.seed,
    );
    const clientAuth = encodeMessage(HandshakeMessageType.ClientAuth, clientSignature);
    this.transcript.push(clientAuth);

    this.deriveKeys(this.transcriptBytes());
    const finished = finishedMac(this.clientFinishedKey, this.transcriptBytes());
    const clientFinished = encodeMessage(HandshakeMessageType.ClientFinished, finished);
    this.transcript.push(clientFinished);

    this.state = "awaiting_server_finished";
    return { outbound: [clientAuth, clientFinished], completed: false };
  }

  private acceptClientAuth(body: Uint8Array): NdHs2StepResult {
    if (body.length !== SIGNATURE_SIZE) {
      throw new KernelProtocolError(1016, "ClientAuth 格式无效。");
    }
    const transcript = this.transcriptBytes();
    if (!verifyEd25519(
      this.peerPublicKeyBytes ?? new Uint8Array(),
      buildSignatureInput(SIGNATURE_DOMAIN, "client", transcript),
      body,
    )) {
      throw new KernelProtocolError(1012, "ClientAuth 签名无效。");
    }

    const clientAuth = encodeMessage(HandshakeMessageType.ClientAuth, body);
    this.transcript.push(clientAuth);
    this.deriveKeys(this.transcriptBytes());
    this.state = "awaiting_client_finished";
    return { outbound: [], completed: false };
  }

  private acceptClientFinished(body: Uint8Array): NdHs2StepResult {
    if (body.length !== MAC_SIZE) {
      throw new KernelProtocolError(1016, "ClientFinished 格式无效。");
    }
    const expected = finishedMac(this.clientFinishedKey, this.transcriptBytes());
    if (!bytesEqual(expected, body)) {
      throw new KernelProtocolError(1012, "ClientFinished MAC 无效。");
    }

    this.transcript.push(encodeMessage(HandshakeMessageType.ClientFinished, body));
    const serverFinished = finishedMac(this.serverFinishedKey, this.transcriptBytes());
    const message = encodeMessage(HandshakeMessageType.ServerFinished, serverFinished);
    this.transcript.push(message);
    this.state = "complete";
    return { outbound: [message], completed: true };
  }

  private acceptServerFinished(body: Uint8Array): NdHs2StepResult {
    if (body.length !== MAC_SIZE) {
      throw new KernelProtocolError(1016, "ServerFinished 格式无效。");
    }
    const expected = finishedMac(this.serverFinishedKey, this.transcriptBytes());
    if (!bytesEqual(expected, body)) {
      throw new KernelProtocolError(1012, "ServerFinished MAC 无效。");
    }
    this.transcript.push(encodeMessage(HandshakeMessageType.ServerFinished, body));
    this.state = "complete";
    return { outbound: [], completed: true };
  }

  private agree(peerPublicKey: Uint8Array): Uint8Array {
    let shared: Uint8Array;
    try {
      shared = x25519.getSharedSecret(this.ephemeralSecret, peerPublicKey);
    } catch {
      throw new KernelProtocolError(1012, "X25519 协商失败。");
    }
    if (isAllZero(shared)) {
      throw new KernelProtocolError(1012, "X25519 协商产生低阶点。");
    }
    return shared;
  }

  private deriveKeys(transcript: Uint8Array): void {
    if (!this.sharedSecret || !this.clientRandom || !this.serverRandom) {
      throw new KernelProtocolError(1016, "握手状态不完整。");
    }
    const salt = concatBytes(
      utf8Encode("NyanDesk-ND-HS-2\0"),
      this.clientRandom,
      this.serverRandom,
    );
    const prk = extract(sha256, this.sharedSecret, salt);
    const transcriptHash = sha256(transcript);
    const info = (label: string) => concatBytes(utf8Encode(label), transcriptHash);

    const clientToServerKey = expand(sha256, prk, info("nd/hs2/c2s\0"), 32);
    const serverToClientKey = expand(sha256, prk, info("nd/hs2/s2c\0"), 32);
    const clientNonceSalt = expand(sha256, prk, info("nd/hs2/nc\0"), 4);
    const serverNonceSalt = expand(sha256, prk, info("nd/hs2/ns\0"), 4);
    this.clientFinishedKey = expand(sha256, prk, info("nd/hs2/fc\0"), 32);
    this.serverFinishedKey = expand(sha256, prk, info("nd/hs2/fs\0"), 32);
    const sasBytes = expand(sha256, prk, info("nd/hs2/sas\0"), 8);
    this.sas = (readUInt64BE(sasBytes, 0) % 1_000_000n).toString().padStart(6, "0");

    this.channel = new SecureChannel(
      clientToServerKey,
      serverToClientKey,
      clientNonceSalt,
      serverNonceSalt,
      this.isInitiator,
    );
    prk.fill(0);
    this.sharedSecret.fill(0);
    this.sharedSecret = null;
  }

  private transcriptBytes(): Uint8Array {
    return concatBytes(...this.transcript);
  }
}
