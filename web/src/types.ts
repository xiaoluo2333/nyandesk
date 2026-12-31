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
  hostName?: string;
  debug?: boolean;
}

export interface LogFileSnapshot {
  available: boolean;
  path?: string;
  count: number;
  lines: string[];
  debug?: boolean;
}

export interface HostStatus {
  app: HostAppInfo;
  service: ServiceState;
  login: ServerLoginState;
  health: ServerHealth | null;
  capture: CaptureStatusView;
}

export type CaptureState = "ready" | "headless_frames" | "no_frames";

export interface CaptureDisplayView {
  index: number;
  outputName: string;
  adapterName: string;
  width: number;
  height: number;
  left: number;
  top: number;
  primary: boolean;
  virtual: boolean;
}

export interface CaptureSourceView {
  kind: string;
  sourceId: string;
  label: string;
  available: boolean;
  reason: string;
  reasonText: string;
  detail?: string;
  displayCount: number;
  displays: CaptureDisplayView[];
  windowsVerificationPending: boolean;
}

export interface InputBackendView {
  kind: string;
  backendId: string;
  label: string;
  available: boolean;
  reason: string;
  reasonText: string;
  detail?: string;
  windowsVerificationPending: boolean;
}

export interface InputStatusView {
  available: boolean;
  label: string;
  reasonCode?: string;
  reasonText?: string;
  selected?: InputBackendView;
  backends: InputBackendView[];
  windowsVerificationPending: boolean;
}

export interface DriverAdapterView {
  adapterId: string;
  kind: string;
  displayName: string;
  state: string;
  detail?: string;
  bundledInInstaller: boolean;
  requiresUserInstall: boolean;
  licensePolicy: string;
}

export interface HostDriversView {
  bundledInInstaller: boolean;
  requiresUserInstall: boolean;
  licensePolicy: string;
  adapters: DriverAdapterView[];
}

export interface CaptureStatusView {
  state: CaptureState;
  label: string;
  reasonCode?: string;
  reasonText?: string;
  selected?: CaptureSourceView;
  sources: CaptureSourceView[];
  physicalDisplayCount: number;
  displays: CaptureDisplayView[];
  input: InputStatusView;
  drivers: HostDriversView;
  windowsVerificationPending: boolean;
}

export interface CertificateInfoView {
  subject: string;
  issuer: string;
  serialNumber: string;
  sha256Fingerprint: string;
  notBeforeUtc: string;
  notAfterUtc: string;
  isCertificateAuthority: boolean;
  dnsNames: string[];
  ipAddresses: string[];
  keyAlgorithm: string;
}

export interface CertificateBundleView {
  authorityCertificatePath: string;
  authorityKeyPath: string;
  serverCertificatePath: string;
  serverPrivateKeyPath: string;
  authorityFingerprint: string;
  serverFingerprint: string;
  subject: string;
  sans: string;
}

export interface CertificateState {
  hasTrustedAuthority: boolean;
  trustedAuthority?: CertificateInfoView;
  trustedAtUtc?: string;
  trustedSource?: string;
  hasGeneratedBundle: boolean;
  generatedBundle?: CertificateBundleView;
  trustStorePath: string;
  generatedDirectory: string;
  exportDirectory: string;
  platform: string;
  windowsVerificationPending: boolean;
}

export interface CertificateActionResult {
  state: CertificateState;
  message: string;
  previousFingerprint?: string;
  replaced: boolean;
}

export interface CertificateExportResult {
  path: string;
  fingerprint: string;
  source: string;
  pem: string;
  message: string;
}

export interface ServerCertificateView {
  caFingerprint: string;
  caSubject: string;
  serverFingerprint: string;
  serverSubject: string;
  serverIssuer: string;
  serverNotBeforeUtc: string;
  serverNotAfterUtc: string;
  serialNumber: string;
  dnsNames: string[];
  ipAddresses: string[];
  caDownloadPath: string;
}

export interface CertificateProbeResult {
  url: string;
  reachable: boolean;
  trusted: boolean;
  caMatches: boolean;
  serverCertificate?: ServerCertificateView;
  presentedCertificate?: CertificateInfoView;
  trustedCaFingerprint?: string;
  serverCaFingerprint?: string;
  error?: string;
}

export interface TrustInstallResult {
  installed: boolean;
  requiresElevation: boolean;
  platform: string;
  scope: string;
  method?: string;
  message?: string;
  commands: string[];
  targetPath?: string;
}

export type ServerCertificateMode = "self_signed" | "public_ip" | "public_domain";

export type Port80Policy = "redirect" | "off";

export interface ServerTlsCertificateView {
  serverSubject: string;
  serverIssuer: string;
  serverFingerprint: string;
  serialNumber: string;
  notBeforeUtc: string;
  notAfterUtc: string;
  dnsNames: string[];
  ipAddresses: string[];
  chainFingerprints: string[];
  chainComplete: boolean;
  rootTrustedByOs: boolean;
}

export interface ServerAcmeReservedView {
  enabled: boolean;
  email?: string;
  domains: string[];
  directoryUrl?: string;
  challenge?: string;
}

export interface ServerTlsStatus {
  mode: ServerCertificateMode;
  port80Policy: Port80Policy;
  tlsActive: boolean;
  currentHost: string;
  certificate?: ServerTlsCertificateView;
  selfSignedAvailable: boolean;
  privateCaFingerprint?: string;
  browserTrust: {
    caDownloadPath: string;
    caFingerprint?: string;
  };
  acme: ServerAcmeReservedView;
  port80Listening: boolean;
  lastReloadAtUtc?: string;
  lastError?: string;
}

export interface ServerTlsActionResult {
  status: ServerTlsStatus;
  message: string;
  previousFingerprint?: string;
  reloaded: boolean;
}

export interface ServerTlsImportRequest {
  mode: "public_ip" | "public_domain";
  fileName: string;
  contentBase64: string;
  privateKeyFileName?: string;
  privateKeyContentBase64?: string;
  password?: string;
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

export type RemoteSessionPhase =
  | "idle"
  | "signaling"
  | "waiting"
  | "connecting"
  | "connected"
  | "disconnected"
  | "failed";

export interface RemoteSessionSnapshot {
  phase: RemoteSessionPhase;
  detail: string;
  hostDeviceCode: string;
  sessionId?: string;
  controllerDeviceCode?: string;
  mode?: "direct" | "relay";
  sas?: string;
  signalingConnected: boolean;
  rttMs?: number;
  framesSent: number;
  framesReceived: number;
  bytesSent: number;
  bytesReceived: number;
  failureReason?: string;
}

/** Browser kernel runtime interface exposed by the versioned kernel package. */
export interface WebKernelSessionRuntime {
  getState(): RemoteSessionSnapshot;
  subscribe(listener: (state: RemoteSessionSnapshot) => void): () => void;
  connect(request: { hostDeviceCode: string; permission?: string }): Promise<void>;
  hangup(reason?: string): Promise<void>;
}

export interface WebKernelModule {
  describeKernel(): Record<string, unknown>;
  createSessionRuntime(options?: { origin?: string }): WebKernelSessionRuntime;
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

/** Where the shared web UI is deployed. Only the transport adapter changes. */
export type DeploymentKind = "host" | "remote";

/** Credentials for the unified server-key login operation. */
export interface LoginRequest {
  serverKey: string;
  /** Server URL used by the local host bridge. */
  serverUrl?: string;
  /** Device name used by the browser remote console. */
  deviceName?: string;
}

/** Data-plane path for a remote session. Direct P2P is always attempted first. */
export type DataPlaneMode = "direct" | "relay";

export interface DataPlaneCandidate {
  mode: DataPlaneMode;
  /** Relay only forwards ciphertext and never decrypts payloads. */
  zeroKnowledge: boolean;
  label: string;
}

/** Ordered connection plan shared by every deployment: direct first, relay fallback. */
export interface ConnectionPlan {
  candidates: readonly DataPlaneCandidate[];
  directFirst: true;
  relayFallback: true;
}

/** Unified backend snapshot returned by both transport adapters. */
export interface TransportStatus {
  app: HostAppInfo;
  service: ServiceState;
  login: ServerLoginState;
  session: WebSession | null;
  health: ServerHealth | null;
  capture: CaptureStatusView | null;
}

/**
 * Single boundary between the shared UI and its backend. The local host adapter
 * talks to the loopback bridge (which in turn calls the .NET service over IPC),
 * while the browser adapter talks to the remote server over same-origin HTTP.
 * No page or component is allowed to call fetch directly.
 */
export interface NyanDeskTransport {
  readonly kind: DeploymentKind;
  /** Browser deployments download the web-language kernel package; the local host does not. */
  readonly requiresWebKernel: boolean;
  /** Session data-plane path: direct P2P first, zero-knowledge relay only on fallback. */
  readonly connectionPlan: ConnectionPlan;
  /** Reads the current deployment status. */
  getStatus(): Promise<TransportStatus>;
  /** Probes server health; the host adapter uses serverUrl, the browser adapter its own origin. */
  checkHealth(serverUrl?: string): Promise<ServerHealth>;
  /** Logs in with the server key; host persists via local service, browser creates a session. */
  login(request: LoginRequest): Promise<TransportStatus>;
  /** Logs out of the server key (host) or web session (browser). */
  logout(): Promise<TransportStatus>;
  /** Lists registered devices for the remote console (the host reports its local device). */
  getDevices(): Promise<DeviceList>;
  /** Reads recent lines from the local log file (host only; browsers report unavailable). */
  getLogs(limit?: number): Promise<LogFileSnapshot>;
  /** Opens an external URL using the deployment-appropriate mechanism. */
  openExternal(url: string): Promise<void>;
  /** Current browser-kernel remote session snapshot (pure Web only). */
  getRemoteSession?(): RemoteSessionSnapshot | null;
  /** Subscribes to remote session state changes (pure Web only). */
  subscribeRemoteSession?(listener: (state: RemoteSessionSnapshot) => void): () => void;
  /** Starts a remote session through the browser kernel (pure Web only). */
  startRemoteSession?(hostDeviceCode: string, permission?: string): Promise<void>;
  /** Hangs up the active browser-kernel session (pure Web only). */
  hangupRemoteSession?(reason?: string): Promise<void>;
  /** Reads local certificate trust state (local host only). */
  getCertificateState?(): Promise<CertificateState>;
  /** Generates a local CA and server certificate bundle (local host only). */
  generateCertificate?(hostname?: string): Promise<CertificateActionResult>;
  /** Imports a CA certificate from PEM or PFX (local host only). */
  importCertificate?(request: {
    fileName: string;
    contentBase64: string;
    password?: string;
  }): Promise<CertificateActionResult>;
  /** Exports the trusted (or generated) CA certificate to a file (local host only). */
  exportCertificate?(): Promise<CertificateExportResult>;
  /** Probes a server certificate using the imported private CA (local host only). */
  probeCertificate?(serverUrl: string): Promise<CertificateProbeResult>;
  /** Installs the trusted CA into the OS trust store (local host only). */
  installSystemTrust?(): Promise<TrustInstallResult>;
  /** Reads server TLS/port-80 settings (browser remote console only). */
  getServerTls?(): Promise<ServerTlsStatus>;
  /** Imports a public server certificate and hot reloads it (browser remote console only). */
  importServerCertificate?(request: ServerTlsImportRequest): Promise<ServerTlsActionResult>;
  /** Switches the server web track back to self-signed (browser remote console only). */
  setServerCertificateMode?(mode: "self_signed"): Promise<ServerTlsActionResult>;
  /** Updates the server port-80 redirect policy (browser remote console only). */
  setPort80Policy?(policy: Port80Policy): Promise<ServerTlsStatus>;
}
