import { describe, expect, it } from "vitest";
import {
  ensureWebKernel,
  isKernelCached,
  kernelCacheName,
  type KernelCacheLike,
  type KernelCacheStorageLike,
  type WebKernelManifest,
} from "../src/kernel/webKernel";

class FakeCache implements KernelCacheLike {
  readonly entries = new Map<string, Response>();

  async match(url: string): Promise<Response | undefined> {
    const response = this.entries.get(url);
    return response ? response.clone() : undefined;
  }

  async put(url: string, response: Response): Promise<void> {
    this.entries.set(url, response.clone());
  }
}

class FakeStorage implements KernelCacheStorageLike {
  readonly caches = new Map<string, FakeCache>();

  async open(name: string): Promise<FakeCache> {
    let cache = this.caches.get(name);
    if (!cache) {
      cache = new FakeCache();
      this.caches.set(name, cache);
    }
    return cache;
  }

  async keys(): Promise<string[]> {
    return [...this.caches.keys()];
  }

  async delete(name: string): Promise<boolean> {
    return this.caches.delete(name);
  }
}

function manifest(version: string): WebKernelManifest {
  return {
    version,
    files: [
      {
        path: "kernel.js",
        url: `/web-kernel/${version}/kernel.js`,
        size: 4,
      },
    ],
  };
}

function makeFetch(version: string): { fetchImpl: typeof fetch; calls: string[] } {
  const calls: string[] = [];
  const fetchImpl = (async (input: RequestInfo | URL) => {
    const url = typeof input === "string" ? input : input instanceof URL ? input.toString() : input.url;
    calls.push(url);
    if (url.endsWith("/manifest.json")) {
      return new Response(JSON.stringify(manifest(version)), {
        status: 200,
        headers: { "Content-Type": "application/json" },
      });
    }
    return new Response("test", {
      status: 200,
      headers: {
        "Content-Type": "application/javascript",
        "Content-Length": "4",
      },
    });
  }) as typeof fetch;
  return { fetchImpl, calls };
}

describe("web kernel gate", () => {
  it("uses a versioned cache bucket name", () => {
    expect(kernelCacheName("0.4.1-alpha")).toBe("nyandesk-web-kernel-0.4.1-alpha");
  });

  it("downloads, caches, resets progress and reloads once", async () => {
    const storage = new FakeStorage();
    const { fetchImpl, calls } = makeFetch("0.4.1");
    const progress: number[] = [];
    let prompts = 0;
    let reloads = 0;
    let loads = 0;

    const result = await ensureWebKernel({
      fetchImpl,
      storage,
      manifestUrl: "/api/v1/web/kernel/manifest.json",
      prompt: async () => {
        prompts++;
      },
      onProgress: (percent) => progress.push(percent),
      delay: async () => {},
      reload: () => {
        reloads++;
      },
      registerServiceWorker: async () => {},
      loadKernel: async () => {
        loads++;
      },
    });

    expect(result).toBe("reloaded");
    expect(prompts).toBe(1);
    expect(reloads).toBe(1);
    expect(loads).toBe(0);
    expect(Math.max(...progress)).toBe(100);
    expect(progress.at(-1)).toBe(0);
    expect(calls).toContain("/web-kernel/0.4.1/kernel.js");

    const cached = await isKernelCached(manifest("0.4.1"), storage);
    expect(cached).toBe(true);
    expect(storage.caches.has(kernelCacheName("0.4.1"))).toBe(true);

    const second = await ensureWebKernel({
      fetchImpl,
      storage,
      manifestUrl: "/api/v1/web/kernel/manifest.json",
      prompt: async () => {
        prompts++;
      },
      onProgress: (percent) => progress.push(percent),
      delay: async () => {},
      reload: () => {
        reloads++;
      },
      registerServiceWorker: async () => {},
      loadKernel: async () => {
        loads++;
      },
    });

    expect(second).toBe("ready");
    expect(prompts).toBe(1);
    expect(reloads).toBe(1);
    expect(loads).toBe(1);
  });

  it("invalidates an older cache version and downloads the new package", async () => {
    const storage = new FakeStorage();
    await (await storage.open(kernelCacheName("0.4.0"))).put("/web-kernel/0.4.0/kernel.js", new Response("old"));
    const { fetchImpl, calls } = makeFetch("0.4.1");

    const result = await ensureWebKernel({
      fetchImpl,
      storage,
      manifestUrl: "/api/v1/web/kernel/manifest.json",
      prompt: async () => {},
      onProgress: () => {},
      delay: async () => {},
      reload: () => {},
      registerServiceWorker: async () => {},
      loadKernel: async () => {},
    });

    expect(result).toBe("reloaded");
    expect(calls).toContain("/web-kernel/0.4.1/kernel.js");
    expect(storage.caches.has(kernelCacheName("0.4.0"))).toBe(false);
    expect(storage.caches.has(kernelCacheName("0.4.1"))).toBe(true);
  });
});
