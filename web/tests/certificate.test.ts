import { describe, expect, it } from "vitest";
import {
  arrayBufferToBase64,
  buildExportFileName,
  detectCertificateKind,
  formatFingerprint,
  formatSans,
  normalizeFingerprint,
  shortenFingerprint,
} from "../src/lib/certificate";
import { validateServerUrl } from "../src/lib/validation";

describe("certificate helpers", () => {
  it("normalizes and formats SHA-256 fingerprints as colon pairs", () => {
    expect(normalizeFingerprint("ab:cd 12-ef")).toBe("ABCD12EF");
    expect(formatFingerprint("abcdef")).toBe("AB:CD:EF");
    expect(formatFingerprint("")).toBe("—");
    expect(formatFingerprint(undefined)).toBe("—");
  });

  it("shortens long fingerprints without dropping the tail", () => {
    const fingerprint = "0123456789abcdef".repeat(4);
    expect(shortenFingerprint(fingerprint)).toBe("0123456789abcdef…89abcdef");
    expect(shortenFingerprint("abcd")).toBe("abcd");
    expect(shortenFingerprint("")).toBe("—");
  });

  it("detects PEM and PFX import formats from file names", () => {
    expect(detectCertificateKind("ca.pem")).toBe("pem");
    expect(detectCertificateKind("CA.CRT")).toBe("pem");
    expect(detectCertificateKind("server.cer")).toBe("pem");
    expect(detectCertificateKind("server.pfx")).toBe("pfx");
    expect(detectCertificateKind("bundle.p12")).toBe("pfx");
    expect(detectCertificateKind("notes.txt")).toBe("unknown");
  });

  it("renders SAN DNS and IP entries for dense rows", () => {
    expect(formatSans(["localhost", "desk.internal"], ["127.0.0.1", "::1", "10.0.0.5"])).toBe(
      "DNS:localhost, DNS:desk.internal, IP:127.0.0.1, IP:[::1], IP:10.0.0.5",
    );
    expect(formatSans([], [])).toBe("—");
  });

  it("encodes imported certificate bytes as base64 for the loopback bridge", () => {
    const bytes = new Uint8Array([0x2d, 0x2d, 0x2d, 0x42, 0x45, 0x47, 0x49, 0x4e]);
    expect(arrayBufferToBase64(bytes.buffer)).toBe("LS0tQkVHSU4=");
    expect(buildExportFileName("ABCDEF0123456789")).toBe("nyandesk-ca-abcdef01.crt");
    expect(buildExportFileName(undefined)).toBe("nyandesk-ca-local.crt");
  });

  it("accepts IP-based HTTPS server addresses for self-signed connections", () => {
    expect(validateServerUrl("https://10.20.30.40:8443").ok).toBe(true);
    expect(validateServerUrl("https://[::1]:8443").ok).toBe(true);
    expect(validateServerUrl("http://10.20.30.40:8443").ok).toBe(false);
  });
});
