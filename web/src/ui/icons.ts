/** Hand-drawn 24px stroke icons; no icon font and no external assets. */

const OPEN = '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">';
const CLOSE = "</svg>";

export const ICONS: Record<string, string> = {
  logo:
    OPEN +
    '<path d="M5.5 10.5c0-3 2.7-5.5 6.5-5.5s6.5 2.5 6.5 5.5c0 1.2-.5 2.2-1.3 3.1"/>' +
    '<path d="M8.2 14.6c-1.2.9-2 2.2-2 3.6 0 .7.5 1.3 1.2 1.3h9.2c.7 0 1.2-.6 1.2-1.3 0-1.4-.8-2.7-2-3.6"/>' +
    '<path d="M9.8 11.4h.01M14.2 11.4h.01"/>' +
    '<path d="M10.6 13.6c.8.5 2 .5 2.8 0"/>' +
    CLOSE,
  home: OPEN + '<path d="M4 10.5 12 4l8 6.5V19a1.5 1.5 0 0 1-1.5 1.5h-13A1.5 1.5 0 0 1 4 19z"/><path d="M9.5 20.5v-6h5v6"/>' + CLOSE,
  devices:
    OPEN +
    '<rect x="3.5" y="5" width="12" height="9" rx="1.6"/><path d="M7 17.5h5"/>' +
    '<rect x="17" y="9" width="3.5" height="8" rx="1.2"/>' +
    CLOSE,
  settings:
    OPEN +
    '<circle cx="12" cy="12" r="3"/>' +
    '<path d="M19.4 15a1.6 1.6 0 0 0 .3 1.8l.1.1a2 2 0 1 1-2.8 2.8l-.1-.1a1.6 1.6 0 0 0-1.8-.3 1.6 1.6 0 0 0-1 1.5V21a2 2 0 1 1-4 0v-.2a1.6 1.6 0 0 0-1-1.5 1.6 1.6 0 0 0-1.8.3l-.1.1a2 2 0 1 1-2.8-2.8l.1-.1a1.6 1.6 0 0 0 .3-1.8 1.6 1.6 0 0 0-1.5-1H3a2 2 0 1 1 0-4h.2a1.6 1.6 0 0 0 1.5-1 1.6 1.6 0 0 0-.3-1.8l-.1-.1a2 2 0 1 1 2.8-2.8l.1.1a1.6 1.6 0 0 0 1.8.3H9a1.6 1.6 0 0 0 1-1.5V3a2 2 0 1 1 4 0v.2a1.6 1.6 0 0 0 1 1.5 1.6 1.6 0 0 0 1.8-.3l.1-.1a2 2 0 1 1 2.8 2.8l-.1.1a1.6 1.6 0 0 0-.3 1.8V9a1.6 1.6 0 0 0 1.5 1H21a2 2 0 1 1 0 4h-.2a1.6 1.6 0 0 0-1.4 1z"/>' +
    CLOSE,
  info: OPEN + '<circle cx="12" cy="12" r="8.5"/><path d="M12 11v5.5"/><path d="M12 8h.01"/>' + CLOSE,
  copy: OPEN + '<rect x="9" y="9" width="10" height="10" rx="2"/><path d="M15 9V6a2 2 0 0 0-2-2H6a2 2 0 0 0-2 2v7a2 2 0 0 0 2 2h3"/>' + CLOSE,
  refresh: OPEN + '<path d="M20 11a8 8 0 1 0-2.3 6"/><path d="M20 5v6h-6"/>' + CLOSE,
  check: OPEN + '<path d="m5 12.5 4.5 4.5L19 7.5"/>' + CLOSE,
  alert: OPEN + '<path d="M12 4 3 20h18z"/><path d="M12 10v4.5"/><path d="M12 17.5h.01"/>' + CLOSE,
  external: OPEN + '<path d="M14 4h6v6"/><path d="M20 4 11 13"/><path d="M18 14v4.5A1.5 1.5 0 0 1 16.5 20h-11A1.5 1.5 0 0 1 4 18.5v-11A1.5 1.5 0 0 1 5.5 6H10"/>' + CLOSE,
  search: OPEN + '<circle cx="11" cy="11" r="6.5"/><path d="m16 16 4 4"/>' + CLOSE,
  logout: OPEN + '<path d="M14 4h4a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2h-4"/><path d="m9 15 3-3-3-3"/><path d="M12 12H3"/>' + CLOSE,
  server: OPEN + '<rect x="3.5" y="4.5" width="17" height="6" rx="1.8"/><rect x="3.5" y="13.5" width="17" height="6" rx="1.8"/><path d="M7 7.5h.01M7 16.5h.01"/>' + CLOSE,
  shield: OPEN + '<path d="M12 3.5 5 6v5.5c0 4.2 2.9 7.4 7 9 4.1-1.6 7-4.8 7-9V6z"/><path d="m9 12 2 2 4-4"/>' + CLOSE,
  terminal: OPEN + '<rect x="3" y="5" width="18" height="14" rx="2"/><path d="m7 10 2.5 2L7 14"/><path d="M12.5 14.5H17"/>' + CLOSE,
  globe: OPEN + '<circle cx="12" cy="12" r="8.5"/><path d="M3.5 12h17"/><path d="M12 3.5c2.4 2.3 3.6 5.2 3.6 8.5S14.4 18.2 12 20.5C9.6 18.2 8.4 15.3 8.4 12S9.6 5.8 12 3.5z"/>' + CLOSE,
  spark: OPEN + '<path d="M12 3v4M12 17v4M3 12h4M17 12h4"/><path d="m6.3 6.3 2.4 2.4M15.3 15.3l2.4 2.4M6.3 17.7l2.4-2.4M15.3 8.7l2.4-2.4"/>' + CLOSE,
  monitor: OPEN + '<rect x="3" y="4.5" width="18" height="12" rx="2"/><path d="M9 20.5h6M12 16.5v4"/>' + CLOSE,
  lock: OPEN + '<rect x="4.5" y="10.5" width="15" height="9.5" rx="2"/><path d="M8 10.5V8a4 4 0 0 1 8 0v2.5"/>' + CLOSE,
  code: OPEN + '<path d="m8.5 8-4 4 4 4"/><path d="m15.5 8 4 4-4 4"/><path d="m13 5-2 14"/>' + CLOSE,
  keyboard:
    OPEN +
    '<rect x="3" y="6.5" width="18" height="11" rx="2"/>' +
    '<path d="M6.5 10h.01M9.5 10h.01M12.5 10h.01M15.5 10h.01M18 10h.01M7 13.5h.01M10 13.5h4M17 13.5h.01"/>' +
    CLOSE,
  volume: OPEN + '<path d="M4 9.5h3l4-3.5v12l-4-3.5H4z"/><path d="M15 9a4 4 0 0 1 0 6"/><path d="M17.5 6.5a7.5 7.5 0 0 1 0 11"/>' + CLOSE,
  sliders:
    OPEN +
    '<path d="M5 7h14M5 12h14M5 17h14"/><circle cx="9" cy="7" r="1.8"/><circle cx="15" cy="12" r="1.8"/><circle cx="10" cy="17" r="1.8"/>' +
    CLOSE,
  assist:
    OPEN +
    '<circle cx="12" cy="12" r="8.5"/><circle cx="12" cy="12" r="3.2"/>' +
    '<path d="m6 6 3.8 3.8M18 6l-3.8 3.8M6 18l3.8-3.8M18 18l-3.8-3.8"/>' +
    CLOSE,
  pause: OPEN + '<rect x="7" y="5" width="3.5" height="14" rx="1"/><rect x="13.5" y="5" width="3.5" height="14" rx="1"/>' + CLOSE,
  play: OPEN + '<path d="M8 5.5v13l10-6.5z"/>' + CLOSE,
  trash:
    OPEN +
    '<path d="M4.5 7h15"/><path d="M9 7V4.5h6V7"/><path d="M6.5 7l.8 12.5h9.4L17.5 7"/><path d="M10 10.5v5.5M14 10.5v5.5"/>' +
    CLOSE,
  chevron: OPEN + '<path d="m9 6 6 6-6 6"/>' + CLOSE,
};

export function iconMarkup(name: string): string {
  return ICONS[name] ?? ICONS.info ?? "";
}
