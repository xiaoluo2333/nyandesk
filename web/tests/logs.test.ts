import { describe, expect, it } from "vitest";
import { matchesLogLevelFilter, parseLogLine } from "../src/lib/logs";

describe("log formatting", () => {
  it("parses host and server log lines by level", () => {
    const info = parseLogLine("2026-12-27T12:00:00.000Z [INF] NyanDesk.Host: ready");
    expect(info.level).toBe("info");
    expect(info.timestamp).toBe("2026-12-27T12:00:00.000Z");
    expect(info.message).toBe("NyanDesk.Host: ready");

    const debug = parseLogLine("2026-12-27T12:00:00.000Z [DBG] NyanDesk.Host: request");
    expect(debug.level).toBe("debug");
    expect(debug.levelLabel).toBe("DBG");

    const warn = parseLogLine("2026-12-27T12:00:00.000Z [WRN] NyanDesk.Host: slow");
    expect(warn.level).toBe("warn");

    const error = parseLogLine("2026-12-27T12:00:00.000Z [ERR] NyanDesk.Host: failed");
    expect(error.level).toBe("error");
  });

  it("falls back for plain lines and filters by minimum level", () => {
    expect(parseLogLine("plain line").level).toBe("unknown");
    expect(parseLogLine("warn: something happened").level).toBe("warn");

    expect(matchesLogLevelFilter("debug", "all")).toBe(true);
    expect(matchesLogLevelFilter("debug", "info")).toBe(false);
    expect(matchesLogLevelFilter("info", "info")).toBe(true);
    expect(matchesLogLevelFilter("error", "warn")).toBe(true);
    expect(matchesLogLevelFilter("warn", "error")).toBe(false);
  });
});
