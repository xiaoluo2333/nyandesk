import type {
  HostClient,
  HostStatus,
  ServerHealth,
  ServerLoginState,
} from "../types";
import { requestJson, withNetworkError } from "./http";

const TIMEOUT_MS = 10_000;

function bridge(): NonNullable<Window["__NYANDESK_HOST__"]> {
  const value = window.__NYANDESK_HOST__;
  if (!value) {
    throw new Error("Host bridge bootstrap is missing.");
  }
  return value;
}

async function call<T>(path: string, body?: unknown): Promise<T> {
  const boot = bridge();
  const controller = new AbortController();
  const timer = window.setTimeout(() => controller.abort(), TIMEOUT_MS);
  try {
    return await requestJson<T>(`${boot.apiBase}${path}`, {
      method: body === undefined ? "GET" : "POST",
      headers: { "X-NyanDesk-Host-Token": boot.token },
      ...(body === undefined ? {} : { body }),
      signal: controller.signal,
    });
  } finally {
    window.clearTimeout(timer);
  }
}

export function createHostClient(): HostClient {
  return {
    mode: "host",
    status: () => withNetworkError(() => call<HostStatus>("/status")),
    checkHealth: (url) =>
      withNetworkError(() => call<ServerHealth>("/server/health", { url })),
    login: (url, serverKey) =>
      withNetworkError(() => call<ServerLoginState>("/login", { url, serverKey })),
    logout: () => withNetworkError(() => call<ServerLoginState>("/logout", {})),
    async openExternal(url) {
      await withNetworkError(() => call<{ opened: boolean }>("/open-external", { url }));
    },
  };
}
