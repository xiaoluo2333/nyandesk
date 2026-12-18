import { describe, expect, it } from "vitest";
import {
  normalizeDeviceName,
  validateDeviceCode,
  validateDeviceName,
  validateServerKey,
  validateServerUrl,
} from "../src/lib/validation";

const VALID_KEY = "Ab3!" + "x".repeat(110);

describe("validateServerUrl", () => {
  it("accepts https", () => {
    expect(validateServerUrl("https://desk.example.com").ok).toBe(true);
  });

  it("accepts plain http only on loopback", () => {
    expect(validateServerUrl("http://127.0.0.1:8787").ok).toBe(true);
    expect(validateServerUrl("http://localhost:8787").ok).toBe(true);
    expect(validateServerUrl("http://desk.example.com").ok).toBe(false);
  });

  it("rejects non-http schemes, credentials and query strings", () => {
    expect(validateServerUrl("ftp://desk.example.com").ok).toBe(false);
    expect(validateServerUrl("https://user:pass@desk.example.com").ok).toBe(false);
    expect(validateServerUrl("https://desk.example.com/?a=1").ok).toBe(false);
  });

  it("rejects garbage", () => {
    expect(validateServerUrl("").ok).toBe(false);
    expect(validateServerUrl("not a url").ok).toBe(false);
  });
});

describe("validateServerKey", () => {
  it("accepts a 114-character printable key", () => {
    expect(VALID_KEY).toHaveLength(114);
    expect(validateServerKey(VALID_KEY).ok).toBe(true);
  });

  it("rejects short, oversized and whitespace keys", () => {
    expect(validateServerKey("abc").ok).toBe(false);
    expect(validateServerKey("a".repeat(257)).ok).toBe(false);
    expect(validateServerKey(`${VALID_KEY.slice(0, 113)} `).ok).toBe(false);
  });

  it("rejects non-ASCII characters", () => {
    expect(validateServerKey(`${VALID_KEY.slice(0, 113)}喵`).ok).toBe(false);
  });
});

describe("validateDeviceName", () => {
  it("accepts the documented bootstrap name", () => {
    expect(validateDeviceName("xiaoluo114514QAQ").ok).toBe(true);
  });

  it("rejects empty and oversized names", () => {
    expect(validateDeviceName("   ").ok).toBe(false);
    expect(validateDeviceName("x".repeat(65)).ok).toBe(false);
  });

  it("collapses whitespace", () => {
    expect(normalizeDeviceName("  My   Desk  ")).toBe("My Desk");
  });
});

describe("validateDeviceCode", () => {
  it("accepts grouped and compact codes", () => {
    expect(validateDeviceCode("785-854-727").ok).toBe(true);
    expect(validateDeviceCode("785854727").ok).toBe(true);
  });

  it("rejects wrong lengths", () => {
    expect(validateDeviceCode("78585472").ok).toBe(false);
    expect(validateDeviceCode("").ok).toBe(false);
  });
});
