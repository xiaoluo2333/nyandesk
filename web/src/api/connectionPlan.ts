import type { ConnectionPlan } from "../types";

/**
 * Every deployment prefers a direct P2P path. The relay is only attempted after
 * direct traversal fails, and it remains zero-knowledge: ciphertext forwarding only.
 * The browser executes the session kernel locally; Linux calls the .NET kernel.
 */
export const DIRECT_FIRST_CONNECTION_PLAN: ConnectionPlan = Object.freeze({
  candidates: Object.freeze([
    Object.freeze({
      mode: "direct" as const,
      zeroKnowledge: false,
      label: "P2P 直连（优先）",
    }),
    Object.freeze({
      mode: "relay" as const,
      zeroKnowledge: true,
      label: "零知识中继（仅直连失败时回落）",
    }),
  ]),
  directFirst: true,
  relayFallback: true,
});
