import { ApiError } from "../types";
import type {
  DeviceList,
  LoginRequest,
  NyanDeskTransport,
  Port80Policy,
  RemoteSessionSnapshot,
  ServerHealth,
  ServerTlsActionResult,
  ServerTlsImportRequest,
  ServerTlsStatus,
  TransportStatus,
  WebKernelModule,
  WebKernelSessionRuntime,
  WebSession,
} from "../types";
import { requestJson, withNetworkError } from "./http";
import { DIRECT_FIRST_CONNECTION_PLAN } from "./connectionPlan";
import { uiVersion } from "../lib/version";

interface SessionResponse {
  authenticated: boolean;
  deviceName?: string;
  expiresAtUtc?: string;
  serverVersion?: string;
}

interface LoginResponse {
  deviceName: string;
  expiresAtUtc: string;
  serverVersion: string;
}

interface HealthResponse {
  product: string;
  version: string;
  protocol: string;
  serverTimeUtc: string;
  dataPlane?: { transport: string; quicSupported: boolean; quicReason: string };
}

const CSRF_HEADER = { "X-NyanDesk-Web": "1" };

async function fetchSession(): Promise<WebSession | null> {
  try {
    const response = await withNetworkError(() =>
      requestJson<SessionResponse>("/api/v1/web/session", {
        headers: CSRF_HEADER,
      }),
    );
    if (!response.authenticated) {
      return null;
    }
    return {
      authenticated: true,
      deviceName: response.deviceName ?? "",
      expiresAtUtc: response.expiresAtUtc ?? "",
      serverVersion: response.serverVersion ?? "",
    };
  } catch (error) {
    if (error instanceof ApiError && error.status === 401) {
      return null;
    }
    throw error;
  }
}

function fetchHealth(): Promise<ServerHealth> {
  return withNetworkError(async () => {
    const response = await requestJson<HealthResponse>("/api/v1/health");
    return {
      url: window.location.origin,
      reachable: true,
      product: response.product,
      version: response.version,
      protocol: response.protocol,
      serverTimeUtc: response.serverTimeUtc,
      dataPlaneTransport: response.dataPlane?.transport,
      quicSupported: response.dataPlane?.quicSupported,
      quicReason: response.dataPlane?.quicReason,
    } satisfies ServerHealth;
  });
}

function buildStatus(session: WebSession | null, health: ServerHealth | null): TransportStatus {
  return {
    app: {
      version: health?.version ?? session?.serverVersion ?? "—",
      platform: "web",
      uiVersion: uiVersion(),
      dataDirectory: "—",
      socketPath: "—",
      webRoot: window.location.origin,
    },
    service: {
      connected: session !== null,
      error: session === null ? "尚未登录远程服务器。" : undefined,
    },
    login: {
      loggedIn: session !== null,
      serverUrl: session ? `${window.location.origin}/` : undefined,
      updatedAtUtc: session?.expiresAtUtc,
    },
    session,
    health,
    capture: null,
  };
}

/** Transport adapter for the browser remote console hosted by NyanDesk.Server. */
export function createRemoteTransport(): NyanDeskTransport {
  let runtime: WebKernelSessionRuntime | null = null;
  const sessionListeners = new Set<(state: RemoteSessionSnapshot) => void>();

  const ensureRuntime = (): WebKernelSessionRuntime => {
    if (runtime) {
      return runtime;
    }
    const module = window.__NYANDESK_WEB_KERNEL__?.module as unknown as WebKernelModule | undefined;
    if (!module || typeof module.createSessionRuntime !== "function") {
      throw new ApiError(0, "kernel_unavailable", "Web 内核尚未加载，请刷新页面后重试。");
    }
    runtime = module.createSessionRuntime({ origin: window.location.origin });
    runtime.subscribe((state) => {
      for (const listener of [...sessionListeners]) {
        listener(state);
      }
    });
    return runtime;
  };

  const getStatus = async (): Promise<TransportStatus> => {
    const session = await fetchSession();
    if (!session) {
      return buildStatus(null, null);
    }

    try {
      return buildStatus(session, await fetchHealth());
    } catch (error) {
      const health: ServerHealth = {
        url: window.location.origin,
        reachable: false,
        error: error instanceof Error ? error.message : "服务器健康检查失败。",
      };
      return buildStatus(session, health);
    }
  };

  return {
    kind: "remote",
    requiresWebKernel: true,
    connectionPlan: DIRECT_FIRST_CONNECTION_PLAN,

    getStatus,

    checkHealth: () => fetchHealth(),

    async login(request: LoginRequest) {
      const response = await withNetworkError(() =>
        requestJson<LoginResponse>("/api/v1/auth/web-login", {
          method: "POST",
          headers: CSRF_HEADER,
          body: { deviceName: request.deviceName, serverKey: request.serverKey },
        }),
      );
      const session: WebSession = {
        authenticated: true,
        deviceName: response.deviceName,
        expiresAtUtc: response.expiresAtUtc,
        serverVersion: response.serverVersion,
      };
      let health: ServerHealth | null = null;
      try {
        health = await fetchHealth();
      } catch {
        // The session is valid even when the follow-up health probe fails.
      }
      return buildStatus(session, health);
    },

    async logout() {
      if (runtime) {
        await runtime.hangup("已退出登录").catch(() => {});
      }
      await withNetworkError(() =>
        requestJson<unknown>("/api/v1/auth/web-logout", {
          method: "POST",
          headers: CSRF_HEADER,
          body: {},
        }),
      );
      return buildStatus(null, null);
    },

    getDevices: () => withNetworkError(() => requestJson<DeviceList>("/api/v1/devices")),

    async getLogs() {
      return { available: false, count: 0, lines: [] };
    },

    async openExternal(url) {
      window.open(url, "_blank", "noopener,noreferrer");
    },

    getRemoteSession: () => runtime?.getState() ?? null,

    subscribeRemoteSession(listener) {
      sessionListeners.add(listener);
      if (runtime) {
        listener(runtime.getState());
      }
      return () => {
        sessionListeners.delete(listener);
      };
    },

    async startRemoteSession(hostDeviceCode, permission = "control") {
      const sessionRuntime = ensureRuntime();
      await sessionRuntime.connect({ hostDeviceCode, permission });
    },

    async hangupRemoteSession(reason = "已挂断") {
      if (runtime) {
        await runtime.hangup(reason);
      }
    },

    getServerTls(): Promise<ServerTlsStatus> {
      return withNetworkError(() =>
        requestJson<ServerTlsStatus>("/api/v1/web/tls", { headers: CSRF_HEADER }),
      );
    },

    importServerCertificate(request: ServerTlsImportRequest): Promise<ServerTlsActionResult> {
      return withNetworkError(() =>
        requestJson<ServerTlsActionResult>("/api/v1/web/tls/import", {
          method: "POST",
          headers: CSRF_HEADER,
          body: request,
        }),
      );
    },

    setServerCertificateMode(mode: "self_signed"): Promise<ServerTlsActionResult> {
      return withNetworkError(() =>
        requestJson<ServerTlsActionResult>("/api/v1/web/tls/mode", {
          method: "POST",
          headers: CSRF_HEADER,
          body: { mode },
        }),
      );
    },

    setPort80Policy(policy: Port80Policy): Promise<ServerTlsStatus> {
      return withNetworkError(() =>
        requestJson<ServerTlsStatus>("/api/v1/web/tls/port80", {
          method: "POST",
          headers: CSRF_HEADER,
          body: { policy },
        }),
      );
    },
  };
}
