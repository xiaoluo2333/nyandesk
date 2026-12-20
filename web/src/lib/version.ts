const FALLBACK_UI_VERSION = "0.4.1-alpha";

/** UI version reported by the host bootstrap, or the bundled fallback. */
export function uiVersion(): string {
  return window.__NYANDESK_HOST__?.uiVersion ?? FALLBACK_UI_VERSION;
}
