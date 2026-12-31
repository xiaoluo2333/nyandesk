import { describe, expect, it } from "vitest";
import { deriveDeviceCode } from "../src/kernel/browser/deviceCode";
import { createEphemeralIdentity } from "../src/kernel/browser/identity";
import {
  KernelProtocolError,
  NdHs2Handshake,
  SecureChannel,
} from "../src/kernel/browser/ndhs2";

describe("browser kernel crypto", () => {
  it("derives a deterministic 9-digit device code", () => {
    const identity = createEphemeralIdentity();
    expect(identity.deviceCode).toMatch(/^\d{9}$/u);
    expect(deriveDeviceCode(identity.publicKey)).toBe(identity.deviceCode);
    expect(deriveDeviceCode(identity.publicKey, 1)).toMatch(/^\d{9}$/u);
  });

  it("runs ND-HS/2 and encrypts both directions", async () => {
    const controller = createEphemeralIdentity();
    const host = createEphemeralIdentity();
    const initiator = NdHs2Handshake.createInitiator(controller);
    const responder = NdHs2Handshake.createResponder(host);

    const clientHello = initiator.start();
    const serverStep = responder.accept(clientHello);
    expect(serverStep.outbound).toHaveLength(1);
    const serverHello = serverStep.outbound[0]!;

    const clientStep = initiator.accept(serverHello);
    expect(clientStep.outbound).toHaveLength(2);
    const [clientAuth, clientFinished] = clientStep.outbound;

    const authStep = responder.accept(clientAuth!);
    expect(authStep.outbound).toHaveLength(0);
    const finishStep = responder.accept(clientFinished!);
    expect(finishStep.completed).toBe(true);
    const serverFinished = finishStep.outbound[0]!;

    const finalStep = initiator.accept(serverFinished);
    expect(finalStep.completed).toBe(true);
    expect(initiator.complete).toBe(true);
    expect(initiator.sasCode).toBe(responder.sasCode);
    expect(initiator.sasCode).toMatch(/^\d{6}$/u);
    expect(initiator.peerPublicKey).toEqual(host.publicKey);
    expect(responder.peerPublicKey).toEqual(controller.publicKey);

    const sender = initiator.takeChannel();
    const receiver = responder.takeChannel();
    const frame = await sender.encrypt(0x13, new Uint8Array([1, 2, 3, 4]));
    const decoded = await receiver.decrypt(frame);
    expect(decoded.type).toBe(0x13);
    expect(Array.from(decoded.payload)).toEqual([1, 2, 3, 4]);

    const reply = await receiver.encrypt(0x50, new Uint8Array([9, 8, 7]));
    const decodedReply = await sender.decrypt(reply);
    expect(decodedReply.type).toBe(0x50);
    expect(Array.from(decodedReply.payload)).toEqual([9, 8, 7]);

    await expect(receiver.decrypt(frame)).rejects.toMatchObject({ code: 1011 });

    const tampered = await sender.encrypt(0x13, new Uint8Array([5, 6, 7]));
    tampered[tampered.length - 1] = (tampered[tampered.length - 1]! ^ 0xff) & 0xff;
    await expect(receiver.decrypt(tampered)).rejects.toBeInstanceOf(KernelProtocolError);
  });

  it("rejects an invalid server signature", async () => {
    const controller = createEphemeralIdentity();
    const host = createEphemeralIdentity();
    const initiator = NdHs2Handshake.createInitiator(controller);
    const responder = NdHs2Handshake.createResponder(host);
    const clientHello = initiator.start();
    const serverHello = responder.accept(clientHello).outbound[0]!;
    const corrupted = serverHello.slice();
    corrupted[corrupted.length - 1] = (corrupted[corrupted.length - 1]! ^ 0x01) & 0xff;
    expect(() => initiator.accept(corrupted)).toThrow(KernelProtocolError);
  });

  it("enforces the replay window on an established channel", async () => {
    const key = new Uint8Array(32).fill(7);
    const salt = new Uint8Array(4).fill(1);
    const sender = new SecureChannel(key, key, salt, salt, true);
    const receiver = new SecureChannel(key, key, salt, salt, false);
    const first = await sender.encrypt(0x13, new Uint8Array([1]));
    const second = await sender.encrypt(0x13, new Uint8Array([2]));
    await receiver.decrypt(second);
    await receiver.decrypt(first);
    await expect(receiver.decrypt(first)).rejects.toMatchObject({ code: 1011 });
  });
});
