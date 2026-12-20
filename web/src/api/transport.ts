import type { NyanDeskTransport } from "../types";
import { createHostTransport } from "./host";
import { createRemoteTransport } from "./remote";

/**
 * Selects the transport for this deployment. Both deployments load the exact same
 * built bundle; only the adapter chosen here differs.
 */
export function createTransport(): NyanDeskTransport {
  return window.__NYANDESK_HOST__ !== undefined
    ? createHostTransport()
    : createRemoteTransport();
}
