/** Shared types mirroring the host bridge and the NyanDesk server JSON contracts. */

export type UiMode = "host" | "remote";

export interface HostBootstrap {
  mode: "host";
  token: string;
  version: string;
  uiVersion: string;
  apiBase: string;
}

export interface DeviceIdentityView {
  deviceCode: string;
  deviceCodeDisplay: string;
  fingerprint: string;
  collisionCounter: number;
}

export interface ServiceState {
  connected: boolean;
  error?: string;
  identity?: DeviceIdentityView;
}

export interface ServerLoginState {
  loggedIn: boolean;
  serverUrl?: string;
  keyMasked?: string;
  keyFingerprint?: string;
  updatedAtUtc?: string;
}

export interface ServerHealth {
  url: string;
  reachable: boolean;
  product?: string;
  version?: string;
  protocol?: string;
  serverTimeUtc?: string;
  dataPlaneTransport?: string;
  quicSupported?: boolean;
  quicReason?: string;
  error?: string;
}

export interface HostAppInfo {
  version: string;
  platform: string;
  uiVersion: string;
  dataDirectory: string;
  socketPath: string;
  webRoot: string;
}

export interface HostStatus {
  app: HostAppInfo;
  service: ServiceState;
  login: ServerLoginState;
  health: ServerHealth | null;
}

export interface DeviceSummary {
  deviceCode: string;
  deviceCodeDisplay: string;
  deviceName: string;
  platform: string;
  fingerprint: string;
  registeredAtUtc: string;
}

export interface DeviceList {
  count: number;
  devices: DeviceSummary[];
}

export interface WebSession {
  authenticated: boolean;
  deviceName: string;
  expiresAtUtc: string;
  serverVersion: string;
}

export interface ActivityEntry {
  at: Date;
  level: "info" | "ok" | "warn" | "err";
  message: string;
}

export class ApiError extends Error {
  readonly status: number;
  readonly code: string;

  constructor(status: number, code: string, message: string) {
    super(message);
    this.name = "ApiError";
    this.status = status;
    this.code = code;
  }
}

/** Loopback bridge exposed by the Linux host process. */
export interface HostClient {
  readonly mode: "host";
  status(): Promise<HostStatus>;
  checkHealth(url: string): Promise<ServerHealth>;
  login(url: string, serverKey: string): Promise<ServerLoginState>;
  logout(): Promise<ServerLoginState>;
  openExternal(url: string): Promise<void>;
}

/** Same-origin control-plane API exposed by NyanDesk.Server under /app/. */
export interface RemoteClient {
  readonly mode: "remote";
  session(): Promise<WebSession | null>;
  login(deviceName: string, serverKey: string): Promise<WebSession>;
  logout(): Promise<void>;
  devices(): Promise<DeviceList>;
  health(): Promise<ServerHealth>;
}

export type NyanDeskClient = HostClient | RemoteClient;
