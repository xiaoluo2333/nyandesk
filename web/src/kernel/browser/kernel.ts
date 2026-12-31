// NyanDesk browser kernel entry (pure Web deployment only).
// Loaded from the versioned Cache Storage package; Linux desktop never loads it.

import { WebKernelSession, type WebKernelSessionOptions } from "./session";

export const apiVersion = 1;
export const runtime = "browser";

export const capabilities = Object.freeze({
  localExecution: true,
  dataPlane: "webrtc",
  directFirst: true,
  relayFallback: true,
  zeroKnowledgeRelay: true,
  signaling: "/signal",
  e2ee: "nd-hs/2",
});

export function describeKernel() {
  return Object.freeze({
    apiVersion,
    runtime,
    localExecution: capabilities.localExecution,
    dataPlane: capabilities.dataPlane,
    directFirst: capabilities.directFirst,
    relayFallback: capabilities.relayFallback,
    zeroKnowledgeRelay: capabilities.zeroKnowledgeRelay,
    signaling: capabilities.signaling,
    e2ee: capabilities.e2ee,
  });
}

export function createSessionRuntime(options: WebKernelSessionOptions = {}): WebKernelSession {
  return new WebKernelSession(options);
}

export type { WebKernelSession, WebKernelSessionOptions };
