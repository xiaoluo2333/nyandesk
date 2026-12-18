import type { HostBootstrap } from "./types";

declare global {
  interface Window {
    /** Injected by the Linux host when serving the bundled UI over loopback. */
    __NYANDESK_HOST__?: HostBootstrap;
  }
}

export {};
