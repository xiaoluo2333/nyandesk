/** Resolution helpers shared by the device preview and capture-parameter panel. */

export interface Resolution {
  width: number;
  height: number;
}

export type ResolutionSource = "actual" | "cached" | "selected" | "preset";

export interface PreviewResolution {
  /** Resolution reported/remembered for the device itself, or null when unknown. */
  device: Resolution | null;
  /** Resolution used to compute the preview aspect ratio. */
  ratio: Resolution;
  /** Numeric width / height ratio used by CSS. */
  aspectRatio: number;
  /** Human-readable device resolution, or "未知". */
  label: string;
  /** Human-readable ratio source resolution. */
  ratioLabel: string;
  source: ResolutionSource;
  cached: boolean;
}

export interface StorageLike {
  getItem(key: string): string | null;
  setItem(key: string, value: string): void;
}

export const RESOLUTION_PRESETS: readonly Resolution[] = [
  { width: 2560, height: 1600 },
  { width: 1920, height: 1200 },
  { width: 1920, height: 1080 },
  { width: 2560, height: 1440 },
  { width: 3840, height: 2160 },
  { width: 1680, height: 1050 },
  { width: 1366, height: 768 },
  { width: 1280, height: 800 },
];

const CACHED_RESOLUTION_KEY = "nyandesk.preview.resolution";
const SELECTED_RESOLUTION_KEY = "nyandesk.preview.selectedResolution";

export function isValidResolution(value: unknown): value is Resolution {
  if (!value || typeof value !== "object") {
    return false;
  }
  const candidate = value as Partial<Resolution>;
  if (
    typeof candidate.width !== "number" ||
    typeof candidate.height !== "number" ||
    !Number.isFinite(candidate.width) ||
    !Number.isFinite(candidate.height)
  ) {
    return false;
  }
  if (candidate.width < 320 || candidate.height < 200) {
    return false;
  }
  const ratio = candidate.width / candidate.height;
  return ratio >= 0.5 && ratio <= 4;
}

export function parseResolution(raw: string | null | undefined): Resolution | null {
  if (!raw) {
    return null;
  }
  const match = raw.trim().match(/^(\d+)\s*[x×*]\s*(\d+)$/i);
  if (!match) {
    return null;
  }
  const resolution = { width: Number(match[1]), height: Number(match[2]) };
  return isValidResolution(resolution) ? resolution : null;
}

export function formatResolution(value: Resolution | null | undefined): string {
  return value ? `${value.width} × ${value.height}` : "未知";
}

export function resolutionKey(value: Resolution): string {
  return `${value.width}x${value.height}`;
}

export function sameResolution(a: Resolution | null | undefined, b: Resolution | null | undefined): boolean {
  return Boolean(a && b && a.width === b.width && a.height === b.height);
}

function defaultStorage(): StorageLike | null {
  if (typeof window === "undefined") {
    return null;
  }
  try {
    return window.localStorage ?? null;
  } catch {
    return null;
  }
}

function readStoredResolution(key: string, storage: StorageLike | null): Resolution | null {
  if (!storage) {
    return null;
  }
  try {
    return parseResolution(storage.getItem(key));
  } catch {
    return null;
  }
}

function writeStoredResolution(key: string, value: Resolution | null, storage: StorageLike | null): void {
  if (!storage) {
    return;
  }
  try {
    if (value) {
      storage.setItem(key, resolutionKey(value));
    } else {
      storage.setItem(key, "");
    }
  } catch {
    // Storage can be unavailable in hardened WebViews.
  }
}

/** Last known device resolution cached locally for offline previews. */
export function loadCachedResolution(storage: StorageLike | null = defaultStorage()): Resolution | null {
  return readStoredResolution(CACHED_RESOLUTION_KEY, storage);
}

export function saveCachedResolution(
  value: Resolution | null,
  storage: StorageLike | null = defaultStorage(),
): void {
  writeStoredResolution(CACHED_RESOLUTION_KEY, value, storage);
}

/** Resolution explicitly picked from the resolution list. */
export function loadSelectedResolution(storage: StorageLike | null = defaultStorage()): Resolution | null {
  return readStoredResolution(SELECTED_RESOLUTION_KEY, storage);
}

export function saveSelectedResolution(
  value: Resolution | null,
  storage: StorageLike | null = defaultStorage(),
): void {
  writeStoredResolution(SELECTED_RESOLUTION_KEY, value, storage);
}

/** Physical screen resolution reported by the current display, when available. */
export function detectScreenResolution(): Resolution | null {
  if (typeof window === "undefined" || !window.screen) {
    return null;
  }
  const dpr = window.devicePixelRatio > 0 ? window.devicePixelRatio : 1;
  const resolution = {
    width: Math.round(window.screen.width * dpr),
    height: Math.round(window.screen.height * dpr),
  };
  return isValidResolution(resolution) ? resolution : null;
}

export interface PreviewResolutionInput {
  connected: boolean;
  actual?: Resolution | null;
  cached?: Resolution | null;
  selected?: Resolution | null;
  resolutions?: readonly Resolution[];
}

/**
 * Resolves the preview aspect ratio from the device resolution and the resolution
 * list. Never assumes a fixed 16:9 frame: connected devices use their actual
 * resolution, disconnected devices fall back to the cached value (or "未知"), and
 * the ratio itself is always derived from width / height.
 */
export function resolvePreviewResolution(input: PreviewResolutionInput): PreviewResolution {
  const presets = input.resolutions && input.resolutions.length > 0 ? input.resolutions : RESOLUTION_PRESETS;
  const actual = isValidResolution(input.actual) ? input.actual : null;
  const cached = isValidResolution(input.cached) ? input.cached : null;
  const selected = isValidResolution(input.selected) ? input.selected : null;

  let device: Resolution | null = null;
  let source: ResolutionSource;
  let cachedUsed = false;

  if (input.connected && actual) {
    device = actual;
    source = "actual";
  } else if (cached) {
    device = cached;
    source = "cached";
    cachedUsed = !input.connected;
  } else {
    source = selected ? "selected" : "preset";
  }

  // The user-selected resolution wins for the frame ratio; otherwise use the
  // device resolution (actual/cached), and only then the first list entry.
  const ratio = selected ?? device ?? presets[0] ?? { width: 16, height: 10 };
  const aspectRatio = ratio.width / ratio.height;

  return {
    device,
    ratio,
    aspectRatio,
    label: formatResolution(device),
    ratioLabel: formatResolution(ratio),
    source,
    cached: cachedUsed,
  };
}

export function cssResolutionRatio(value: Resolution | null | undefined): string {
  if (!value) {
    return "auto";
  }
  return `${value.width} / ${value.height}`;
}

export function ratioText(value: Resolution | null | undefined): string {
  if (!value) {
    return "未知";
  }
  const divisor = greatestCommonDivisor(value.width, value.height);
  return `${value.width / divisor}:${value.height / divisor}`;
}

function greatestCommonDivisor(a: number, b: number): number {
  let x = Math.abs(Math.round(a));
  let y = Math.abs(Math.round(b));
  while (y > 0) {
    const remainder = x % y;
    x = y;
    y = remainder;
  }
  return x || 1;
}
