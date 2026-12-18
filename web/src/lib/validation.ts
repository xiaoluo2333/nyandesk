/**
 * Client-side validation that mirrors NyanDesk.Core (ServerEndpoint /
 * ServerKeyPolicy). The host and the server still validate authoritatively.
 */

export interface ValidationResult {
  ok: boolean;
  message?: string;
}

const LOOPBACK_HOSTS = new Set(["127.0.0.1", "::1", "localhost"]);

export function validateServerUrl(raw: string): ValidationResult {
  const value = raw.trim();
  if (!value) {
    return { ok: false, message: "请输入服务器地址。" };
  }

  let url: URL;
  try {
    url = new URL(value);
  } catch {
    return { ok: false, message: "服务器地址格式无效。" };
  }

  if (url.protocol !== "https:" && url.protocol !== "http:") {
    return { ok: false, message: "服务器地址必须使用 HTTPS（本机调试可用 http://127.0.0.1）。" };
  }
  if (url.protocol === "http:" && !LOOPBACK_HOSTS.has(url.hostname)) {
    return { ok: false, message: "非本机地址必须使用 HTTPS。" };
  }
  if (url.username || url.password) {
    return { ok: false, message: "服务器地址不能包含用户名或密码。" };
  }
  if (url.search || url.hash) {
    return { ok: false, message: "服务器地址不能包含查询参数或片段。" };
  }
  return { ok: true };
}

export function validateServerKey(raw: string): ValidationResult {
  if (raw !== raw.trim()) {
    return { ok: false, message: "服务器密钥不能包含前后空格。" };
  }
  const value = raw;
  if (!value) {
    return { ok: false, message: "请输入服务器密钥。" };
  }
  if (value.length < 32) {
    return { ok: false, message: "服务器密钥过短（至少 32 个字符）。" };
  }
  if (value.length > 256) {
    return { ok: false, message: "服务器密钥过长（最多 256 个字符）。" };
  }
  for (const char of value) {
    const code = char.codePointAt(0) ?? 0;
    if (code < 0x21 || code > 0x7e) {
      return { ok: false, message: "服务器密钥只能包含可打印 ASCII 字符，且不含空格。" };
    }
  }
  return { ok: true };
}

export function validateDeviceName(raw: string): ValidationResult {
  const value = raw.trim();
  if (!value) {
    return { ok: false, message: "请输入设备名。" };
  }
  if (value.length > 64) {
    return { ok: false, message: "设备名最多 64 个字符。" };
  }
  return { ok: true };
}

export function validateDeviceCode(raw: string): ValidationResult {
  const digits = raw.replace(/\D/g, "");
  if (digits.length !== 9) {
    return { ok: false, message: "设备码为 9 位数字。" };
  }
  return { ok: true };
}

/** Display-only shorthand for a device name typed into the remote login form. */
export function normalizeDeviceName(raw: string): string {
  return raw.trim().replace(/\s+/g, " ");
}
