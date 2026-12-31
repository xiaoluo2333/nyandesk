import type {
  CertificateActionResult,
  CertificateExportResult,
  CertificateProbeResult,
  CertificateState,
  DeviceList,
  HostStatus,
  LogFileSnapshot,
  LoginRequest,
  NyanDeskTransport,
  ServerHealth,
  TransportStatus,
  TrustInstallResult,
} from "../types";
import { requestJson, withNetworkError } from "./http";
import { DIRECT_FIRST_CONNECTION_PLAN } from "./connectionPlan";

const TIMEOUT_MS = 10_000;

function bridge(): NonNullable<Window["__NYANDESK_HOST__"]> {
  const value = window.__NYANDESK_HOST__;
  if (!value) {
    throw new Error("Host bridge bootstrap is missing.");
  }
  return value;
}

async function call<T>(path: string, body?: unknown, timeoutMs = TIMEOUT_MS): Promise<T> {
  const boot = bridge();
  const controller = new AbortController();
  const timer = window.setTimeout(() => controller.abort(), timeoutMs);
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

function toStatus(status: HostStatus): TransportStatus {
  return {
    app: status.app,
    service: status.service,
    login: status.login,
    session: null,
    health: status.health,
    capture: status.capture ?? null,
  };
}

/** Transport adapter for the Linux desktop host's loopback bridge. */
export function createHostTransport(): NyanDeskTransport {
  const getStatus = (): Promise<TransportStatus> =>
    withNetworkError(async () => toStatus(await call<HostStatus>("/status")));

  return {
    kind: "host",
    requiresWebKernel: false,
    connectionPlan: DIRECT_FIRST_CONNECTION_PLAN,

    getStatus,

    checkHealth(serverUrl) {
      if (!serverUrl) {
        return Promise.reject(new Error("缺少服务器地址。"));
      }
      return withNetworkError(() => call<ServerHealth>("/server/health", { url: serverUrl }));
    },

    async login(request: LoginRequest) {
      if (!request.serverUrl) {
        throw new Error("缺少服务器地址。");
      }
      await withNetworkError(() => call("/login", {
        url: request.serverUrl,
        serverKey: request.serverKey,
      }));
      return getStatus();
    },

    async logout() {
      await withNetworkError(() => call("/logout", {}));
      return getStatus();
    },

    async getDevices(): Promise<DeviceList> {
      const status = await getStatus();
      const identity = status.service.identity;
      if (!identity) {
        return { count: 0, devices: [] };
      }
      return {
        count: 1,
        devices: [
          {
            deviceCode: identity.deviceCode,
            deviceCodeDisplay: identity.deviceCodeDisplay,
            deviceName: "本机",
            platform: status.app.platform,
            fingerprint: identity.fingerprint,
            registeredAtUtc: "",
          },
        ],
      };
    },

    async getLogs(limit = 500): Promise<LogFileSnapshot> {
      const safeLimit = Math.max(1, Math.min(1000, Math.trunc(limit)));
      const snapshot = await withNetworkError(() =>
        call<LogFileSnapshot>(`/logs?limit=${safeLimit}`),
      );
      return {
        available: snapshot.available ?? true,
        path: snapshot.path,
        count: snapshot.count,
        lines: snapshot.lines ?? [],
        debug: snapshot.debug,
      };
    },

    async openExternal(url) {
      await withNetworkError(() => call("/open-external", { url }));
    },

    getCertificateState(): Promise<CertificateState> {
      return withNetworkError(() => call<CertificateState>("/certificate"));
    },

    generateCertificate(hostname) {
      return withNetworkError(() =>
        call<CertificateActionResult>("/certificate/generate", { hostname: hostname?.trim() || null }, 20_000),
      );
    },

    importCertificate(request) {
      return withNetworkError(() =>
        call<CertificateActionResult>("/certificate/import", request, 20_000),
      );
    },

    exportCertificate(): Promise<CertificateExportResult> {
      return withNetworkError(() => call<CertificateExportResult>("/certificate/export", {}));
    },

    probeCertificate(serverUrl: string): Promise<CertificateProbeResult> {
      return withNetworkError(() =>
        call<CertificateProbeResult>("/certificate/probe", { url: serverUrl }, 20_000),
      );
    },

    installSystemTrust(): Promise<TrustInstallResult> {
      return withNetworkError(() =>
        call<TrustInstallResult>("/certificate/trust/install", {}, 30_000),
      );
    },
  };
}
