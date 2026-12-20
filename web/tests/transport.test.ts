import { describe, expect, it, vi } from "vitest";
import { createTransport } from "../src/api/transport";

describe("createTransport", () => {
  it("selects the local bridge adapter when the host bootstrap is injected", () => {
    vi.stubGlobal("window", {
      __NYANDESK_HOST__: {
        mode: "host",
        token: "a".repeat(64),
        version: "0.4.1-test",
        uiVersion: "0.4.1-test",
        apiBase: "/host/api",
      },
    });

    try {
      const transport = createTransport();
      expect(transport.kind).toBe("host");
      expect(transport.requiresWebKernel).toBe(false);
      expect(transport.connectionPlan.candidates.map((item) => item.mode)).toEqual(["direct", "relay"]);
    } finally {
      vi.unstubAllGlobals();
    }
  });

  it("selects the remote HTTP adapter in a plain browser", () => {
    vi.stubGlobal("window", { location: { origin: "https://desk.example.com" } });

    try {
      const transport = createTransport();
      expect(transport.kind).toBe("remote");
      expect(transport.requiresWebKernel).toBe(true);
      expect(transport.connectionPlan.directFirst).toBe(true);
      expect(transport.connectionPlan.relayFallback).toBe(true);
      expect(transport.connectionPlan.candidates[0]?.mode).toBe("direct");
      expect(transport.connectionPlan.candidates[1]?.mode).toBe("relay");
      expect(transport.connectionPlan.candidates[1]?.zeroKnowledge).toBe(true);
    } finally {
      vi.unstubAllGlobals();
    }
  });
});
