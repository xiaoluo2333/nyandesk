/** Certificate formatting and import helpers shared by the settings UI and tests. */

export function normalizeFingerprint(raw: string | undefined | null): string {
  return (raw ?? "").replace(/[^0-9a-fA-F]/g, "").toUpperCase();
}

/** Formats a hexadecimal SHA-256 fingerprint as colon-separated byte pairs. */
export function formatFingerprint(raw: string | undefined | null): string {
  const normalized = normalizeFingerprint(raw);
  if (!normalized) {
    return "—";
  }
  const groups: string[] = [];
  for (let index = 0; index < normalized.length; index += 2) {
    groups.push(normalized.slice(index, index + 2));
  }
  return groups.join(":");
}

/** Shortens a fingerprint for compact rows: first 8 bytes … last 4 bytes. */
export function shortenFingerprint(raw: string | undefined | null, head = 16, tail = 8): string {
  const normalized = normalizeFingerprint(raw).toLowerCase();
  if (!normalized) {
    return "—";
  }
  if (normalized.length <= head + tail) {
    return normalized;
  }
  return `${normalized.slice(0, head)}…${normalized.slice(-tail)}`;
}

/** Detects the import kind from a file name or extension. */
export function detectCertificateKind(fileName: string): "pem" | "pfx" | "unknown" {
  const lower = fileName.trim().toLowerCase();
  if (lower.endsWith(".pfx") || lower.endsWith(".p12")) {
    return "pfx";
  }
  if (lower.endsWith(".pem") || lower.endsWith(".crt") || lower.endsWith(".cer") || lower.endsWith(".ca")) {
    return "pem";
  }
  return "unknown";
}

/** Formats SAN DNS names and IP addresses for compact display. */
export function formatSans(dnsNames?: readonly string[], ipAddresses?: readonly string[]): string {
  const parts = [
    ...(dnsNames ?? []).map((name) => `DNS:${name}`),
    ...(ipAddresses ?? []).map((ip) => (ip.includes(":") ? `IP:[${ip}]` : `IP:${ip}`)),
  ];
  return parts.length === 0 ? "—" : parts.join(", ");
}

/** Encodes a binary file as base64 for the loopback bridge. */
export function arrayBufferToBase64(buffer: ArrayBuffer): string {
  const bytes = new Uint8Array(buffer);
  const chunkSize = 0x8000;
  let binary = "";
  for (let offset = 0; offset < bytes.length; offset += chunkSize) {
    const chunk = bytes.subarray(offset, Math.min(offset + chunkSize, bytes.length));
    binary += String.fromCharCode(...chunk);
  }
  return btoa(binary);
}

/** Builds a stable export file name for a CA fingerprint. */
export function buildExportFileName(fingerprint: string | undefined | null): string {
  const normalized = normalizeFingerprint(fingerprint).toLowerCase();
  const short = normalized ? normalized.slice(0, 8) : "local";
  return `nyandesk-ca-${short}.crt`;
}
