import { ed25519 } from "@noble/curves/ed25519.js";
import { base64Encode, base64UrlEncode, randomBytes } from "./bytes";
import { deriveDeviceCode } from "./deviceCode";

/** Ephemeral browser identity kept only in memory for one console session. */
export interface EphemeralIdentity {
  readonly seed: Uint8Array;
  readonly publicKey: Uint8Array;
  readonly deviceCode: string;
  readonly publicKeyBase64Url: string;
  readonly publicKeyBase64: string;
  sign(message: Uint8Array): Uint8Array;
}

export function createEphemeralIdentity(): EphemeralIdentity {
  const seed = randomBytes(32);
  const publicKey = ed25519.getPublicKey(seed);
  return {
    seed,
    publicKey,
    deviceCode: deriveDeviceCode(publicKey),
    publicKeyBase64Url: base64UrlEncode(publicKey),
    publicKeyBase64: base64Encode(publicKey),
    sign(message: Uint8Array): Uint8Array {
      return ed25519.sign(message, seed);
    },
  };
}

export function verifyEd25519(
  publicKey: Uint8Array,
  message: Uint8Array,
  signature: Uint8Array,
): boolean {
  try {
    return ed25519.verify(signature, message, publicKey);
  } catch {
    return false;
  }
}
