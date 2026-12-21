// NyanDesk browser kernel entry (pure Web deployment only).
// Loaded from the versioned Cache Storage package; Linux desktop never loads it.

export const apiVersion = 1;
export const runtime = "browser";

export const capabilities = Object.freeze({
  localExecution: true,
  dataPlane: "webrtc",
  directFirst: true,
  relayFallback: true,
  zeroKnowledgeRelay: true,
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
  });
}
