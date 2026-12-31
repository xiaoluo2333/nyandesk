import { sha256 } from "@noble/hashes/sha2.js";
import { readUInt64BE, utf8Encode, writeUInt32BE } from "./bytes";

const DERIVATION_DOMAIN = utf8Encode("NyanDesk/device-code/v1");
const MODULUS = 1_000_000_000n;
const UINT64_MAX = (1n << 64n) - 1n;
const REJECTION_LIMIT = UINT64_MAX - (UINT64_MAX % MODULUS);

/**
 * Derives the same 9-digit device code as NyanDesk.Core.DeviceCode.Derive so
 * browser ephemeral identities interoperate with the .NET control plane.
 */
export function deriveDeviceCode(publicKey: Uint8Array, collisionCounter = 0): string {
  if (publicKey.length !== 32) {
    throw new Error("设备公钥必须为 32 字节。");
  }

  const input = new Uint8Array(DERIVATION_DOMAIN.length + 1 + 32 + 4 + 1);
  input.set(DERIVATION_DOMAIN, 0);
  input[DERIVATION_DOMAIN.length] = 0;
  input.set(publicKey, DERIVATION_DOMAIN.length + 1);
  writeUInt32BE(input, DERIVATION_DOMAIN.length + 1 + 32, collisionCounter);

  for (let attempt = 0; attempt < 256; attempt++) {
    input[input.length - 1] = attempt;
    const digest = sha256(input);
    const candidate = readUInt64BE(digest, 0);
    if (candidate < REJECTION_LIMIT) {
      return (candidate % MODULUS).toString().padStart(9, "0");
    }
  }

  throw new Error("设备码派生失败。");
}

export function formatDeviceCode(compact: string): string {
  if (!/^\d{9}$/u.test(compact)) {
    return compact;
  }
  return `${compact.slice(0, 3)}-${compact.slice(3, 6)}-${compact.slice(6)}`;
}

export function normalizeDeviceCode(value: string): string | null {
  const trimmed = value.trim();
  const digits = trimmed.replace(/\D/gu, "");
  if (digits.length !== 9) {
    return null;
  }
  if (trimmed.length !== 9 && !(trimmed.length === 11 && trimmed[3] === "-" && trimmed[7] === "-")) {
    return null;
  }
  return digits;
}
