import { describe, expect, it } from "vitest";
import {
  formatResolution,
  loadCachedResolution,
  parseResolution,
  RESOLUTION_PRESETS,
  resolvePreviewResolution,
  sameResolution,
  saveCachedResolution,
  saveSelectedResolution,
  type StorageLike,
} from "../src/lib/preview";

function memoryStorage(): StorageLike {
  const values = new Map<string, string>();
  return {
    getItem: (key) => values.get(key) ?? null,
    setItem: (key, value) => {
      values.set(key, value);
    },
  };
}

describe("preview resolution", () => {
  it("derives the aspect ratio from the device resolution instead of a fixed 16:9", () => {
    const resolved = resolvePreviewResolution({
      connected: true,
      actual: { width: 2560, height: 1600 },
    });

    expect(resolved.source).toBe("actual");
    expect(resolved.device).toEqual({ width: 2560, height: 1600 });
    expect(resolved.aspectRatio).toBeCloseTo(1.6);
    expect(resolved.label).toBe("2560 × 1600");
  });

  it("uses the cached resolution when disconnected and marks unknown without a cache", () => {
    const cached = resolvePreviewResolution({
      connected: false,
      cached: { width: 1440, height: 900 },
    });
    expect(cached.source).toBe("cached");
    expect(cached.cached).toBe(true);
    expect(cached.label).toBe("1440 × 900");
    expect(cached.aspectRatio).toBeCloseTo(1.6);

    const unknown = resolvePreviewResolution({ connected: false });
    expect(unknown.device).toBeNull();
    expect(unknown.label).toBe("未知");
    expect(unknown.aspectRatio).toBeCloseTo(
      (RESOLUTION_PRESETS[0]?.width ?? 16) / (RESOLUTION_PRESETS[0]?.height ?? 10),
    );
  });

  it("uses the selected list resolution for the preview ratio", () => {
    const resolved = resolvePreviewResolution({
      connected: false,
      cached: { width: 1920, height: 1080 },
      selected: { width: 1366, height: 768 },
    });
    expect(resolved.ratio).toEqual({ width: 1366, height: 768 });
    expect(resolved.aspectRatio).toBeCloseTo(1366 / 768);
    expect(resolved.label).toBe("1920 × 1080");
  });

  it("parses and persists resolutions in local storage", () => {
    const storage = memoryStorage();
    expect(parseResolution("1920x1080")).toEqual({ width: 1920, height: 1080 });
    expect(parseResolution("1440 × 900")).toEqual({ width: 1440, height: 900 });
    expect(parseResolution("bad")).toBeNull();
    expect(formatResolution(null)).toBe("未知");

    saveCachedResolution({ width: 2560, height: 1600 }, storage);
    expect(loadCachedResolution(storage)).toEqual({ width: 2560, height: 1600 });
    expect(sameResolution({ width: 2560, height: 1600 }, loadCachedResolution(storage))).toBe(true);

    saveSelectedResolution({ width: 1920, height: 1080 }, storage);
    const resolved = resolvePreviewResolution({
      connected: true,
      actual: { width: 2560, height: 1600 },
      selected: { width: 1920, height: 1080 },
    });
    expect(resolved.ratio).toEqual({ width: 1920, height: 1080 });
  });
});
