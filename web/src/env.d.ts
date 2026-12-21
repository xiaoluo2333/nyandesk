import type { HostBootstrap } from "./types";

declare global {
  interface WebKernelRuntime {
    version: string;
    metadata: Record<string, unknown> | null;
    module: Record<string, unknown>;
  }

  interface Window {
    /** Injected by the Linux host when serving the bundled UI over loopback. */
    __NYANDESK_HOST__?: HostBootstrap;
    /** Loaded from the versioned Cache Storage package in the pure Web deployment. */
    __NYANDESK_WEB_KERNEL__?: WebKernelRuntime;
  }
}

export {};
