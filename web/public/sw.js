// Serves the versioned browser kernel package from Cache Storage after reload.
// Only applies to the pure Web deployment under /app/.
const KERNEL_PATH_PREFIX = "/app/kernel/";

self.addEventListener("install", () => {
  self.skipWaiting();
});

self.addEventListener("activate", (event) => {
  event.waitUntil(self.clients.claim());
});

self.addEventListener("fetch", (event) => {
  if (event.request.method !== "GET") {
    return;
  }
  const url = new URL(event.request.url);
  if (!url.pathname.startsWith(KERNEL_PATH_PREFIX)) {
    return;
  }
  event.respondWith(
    (async () => {
      const cached = await caches.match(event.request, { ignoreVary: true });
      if (cached) {
        return cached;
      }
      return fetch(event.request);
    })(),
  );
});
