import { describe, expect, it } from "vitest";
import {
  buildWebRemoteUrl,
  compactDeviceCode,
  formatCountdown,
  formatDeviceCode,
  shortenFingerprint,
} from "../src/lib/format";

describe("formatDeviceCode", () => {
  it("groups nine digits into 3-3-3", () => {
    expect(formatDeviceCode("785854727")).toBe("785-854-727");
  });

  it("keeps already formatted input readable", () => {
    expect(formatDeviceCode("785-854-727")).toBe("785-854-727");
  });

  it("falls back to a placeholder for empty and partial values", () => {
    expect(formatDeviceCode("")).toBe("— — — — — — — — —");
    expect(formatDeviceCode("7858")).toBe("7858");
  });
});

describe("compactDeviceCode", () => {
  it("strips separators and truncates to nine digits", () => {
    expect(compactDeviceCode("785-854-727 999")).toBe("785854727");
  });
});

describe("shortenFingerprint", () => {
  it("keeps a short fingerprint intact", () => {
    expect(shortenFingerprint("abcd")).toBe("abcd");
  });

  it("shortens long fingerprints with a middle ellipsis", () => {
    const value = "0123456789abcdef0123456789abcdef";
    expect(shortenFingerprint(value)).toBe("0123456789abcdef…cdef");
  });

  it("renders a dash for missing values", () => {
    expect(shortenFingerprint(undefined)).toBe("—");
  });
});

describe("formatCountdown", () => {
  const now = new Date("2026-01-01T00:00:00Z");

  it("never goes negative", () => {
    expect(formatCountdown("2025-12-31T23:00:00Z", now)).toBe("00:00:00");
  });

  it("formats hours, minutes and seconds", () => {
    expect(formatCountdown("2026-01-01T03:59:59Z", now)).toBe("03:59:59");
  });

  it("handles invalid input", () => {
    expect(formatCountdown("not-a-date", now)).toBe("—");
    expect(formatCountdown(undefined, now)).toBe("—");
  });
});

describe("buildWebRemoteUrl", () => {
  it("appends /app/ to a bare origin", () => {
    expect(buildWebRemoteUrl("http://127.0.0.1:8787")).toBe("http://127.0.0.1:8787/app/");
  });

  it("preserves a deployment prefix", () => {
    expect(buildWebRemoteUrl("https://desk.example.com/nyandesk/")).toBe(
      "https://desk.example.com/nyandesk/app/",
    );
  });

  it("drops query and fragment", () => {
    expect(buildWebRemoteUrl("https://desk.example.com?x=1#y")).toBe(
      "https://desk.example.com/app/",
    );
  });

  it("returns an empty string for invalid input", () => {
    expect(buildWebRemoteUrl("not a url")).toBe("");
    expect(buildWebRemoteUrl("")).toBe("");
  });
});
