import { ApiError } from "../types";
import type {
  DeviceList,
  RemoteClient,
  ServerHealth,
  WebSession,
} from "../types";
import { requestJson, withNetworkError } from "./http";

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

export function createRemoteClient(): RemoteClient {
  return {
    mode: "remote",

    async session() {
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
        } satisfies WebSession;
      } catch (error) {
        if (error instanceof ApiError && error.status === 401) {
          return null;
        }
        throw error;
      }
    },

    login(deviceName, serverKey) {
      return withNetworkError(async () => {
        const response = await requestJson<LoginResponse>("/api/v1/auth/web-login", {
          method: "POST",
          headers: CSRF_HEADER,
          body: { deviceName, serverKey },
        });
        return {
          authenticated: true,
          deviceName: response.deviceName,
          expiresAtUtc: response.expiresAtUtc,
          serverVersion: response.serverVersion,
        } satisfies WebSession;
      });
    },

    async logout() {
      await withNetworkError(() =>
        requestJson<unknown>("/api/v1/auth/web-logout", {
          method: "POST",
          headers: CSRF_HEADER,
          body: {},
        }),
      );
    },

    devices: () => withNetworkError(() => requestJson<DeviceList>("/api/v1/devices")),

    health() {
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
    },
  };
}
