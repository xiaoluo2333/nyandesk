/** Formatting helpers shared by every page. */

export function formatDeviceCode(compact: string): string {
  const digits = compact.replace(/\D/g, "");
  if (digits.length !== 9) {
    return compact || "— — — — — — — — —";
  }
  return `${digits.slice(0, 3)}-${digits.slice(3, 6)}-${digits.slice(6, 9)}`;
}

export function compactDeviceCode(value: string): string {
  return value.replace(/\D/g, "").slice(0, 9);
}

export function shortenFingerprint(value: string | undefined, head = 16, tail = 4): string {
  if (!value) {
    return "—";
  }
  if (value.length <= head + tail + 1) {
    return value;
  }
  return `${value.slice(0, head)}…${value.slice(-tail)}`;
}

export function formatDateTime(value: string | Date | undefined): string {
  if (!value) {
    return "—";
  }
  const date = value instanceof Date ? value : new Date(value);
  if (Number.isNaN(date.getTime())) {
    return "—";
  }
  const pad = (part: number): string => part.toString().padStart(2, "0");
  return (
    `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())} ` +
    `${pad(date.getHours())}:${pad(date.getMinutes())}`
  );
}

export function formatClock(value: Date): string {
  const pad = (part: number): string => part.toString().padStart(2, "0");
  return `${pad(value.getHours())}:${pad(value.getMinutes())}:${pad(value.getSeconds())}`;
}

/** Absolute remaining time for the 4-hour remote session (never negative). */
export function formatCountdown(target: string | Date | undefined, now: Date = new Date()): string {
  if (!target) {
    return "—";
  }
  const end = target instanceof Date ? target : new Date(target);
  if (Number.isNaN(end.getTime())) {
    return "—";
  }
  const totalSeconds = Math.max(0, Math.floor((end.getTime() - now.getTime()) / 1000));
  const hours = Math.floor(totalSeconds / 3600);
  const minutes = Math.floor((totalSeconds % 3600) / 60);
  const seconds = totalSeconds % 60;
  const pad = (part: number): string => part.toString().padStart(2, "0");
  return `${pad(hours)}:${pad(minutes)}:${pad(seconds)}`;
}

export function describePlatform(value: string | undefined): string {
  const raw = (value ?? "").trim();
  if (!raw) {
    return "未知平台";
  }
  const normalized = raw.toLowerCase();
  if (normalized.startsWith("win")) {
    return "Windows";
  }
  if (normalized.includes("android")) {
    return "Android";
  }
  if (normalized.includes("linux")) {
    return "Linux";
  }
  if (normalized.includes("web")) {
    return "Web";
  }
  return raw;
}

/** Builds `<server>/app/` without duplicating slashes; used by the web remote entry. */
export function buildWebRemoteUrl(serverUrl: string): string {
  const trimmed = serverUrl.trim();
  if (!trimmed) {
    return "";
  }
  try {
    const url = new URL(trimmed);
    const path = url.pathname.replace(/\/+$/, "");
    url.pathname = `${path}/app/`.replace(/\/{2,}/g, "/");
    url.search = "";
    url.hash = "";
    return url.toString();
  } catch {
    return "";
  }
}
