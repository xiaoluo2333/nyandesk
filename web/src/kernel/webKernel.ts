import { badge, button, icon } from "../ui/components";
import { append, clear, el } from "../ui/dom";

/** Prefix of the versioned Cache Storage bucket used for the web kernel package. */
export const KERNEL_CACHE_PREFIX = "nyandesk-web-kernel-";

/** Same-origin manifest that lists the versioned kernel resources. */
export const KERNEL_MANIFEST_URL = "/api/v1/web/kernel/manifest.json";

export interface WebKernelFile {
  path: string;
  url: string;
  size?: number;
  sha256?: string;
}

export interface WebKernelManifest {
  version: string;
  files: WebKernelFile[];
}

export interface KernelCacheLike {
  match(url: string): Promise<Response | undefined>;
  put(url: string, response: Response): Promise<void>;
}

export interface KernelCacheStorageLike {
  open(name: string): Promise<KernelCacheLike>;
  keys?(): Promise<string[]>;
  delete?(name: string): Promise<boolean>;
}

export interface WebKernelGateOptions {
  fetchImpl?: typeof fetch;
  storage?: KernelCacheStorageLike | null;
  reload?: () => void;
  manifestUrl?: string;
  prompt?: (manifest: WebKernelManifest) => Promise<void>;
  onProgress?: (percent: number) => void;
  delay?: (ms: number) => Promise<void>;
  registerServiceWorker?: () => Promise<void>;
  loadKernel?: (manifest: WebKernelManifest) => Promise<void>;
}

export type WebKernelGateResult = "ready" | "reloaded";

/** Versioned cache bucket name; upgrading the package version invalidates old entries. */
export function kernelCacheName(version: string): string {
  return `${KERNEL_CACHE_PREFIX}${version.trim()}`;
}

function resolveUrl(url: string): string {
  if (typeof window !== "undefined" && window.location) {
    try {
      return new URL(url, window.location.href).toString();
    } catch {
      return url;
    }
  }
  return url;
}

function defaultStorage(): KernelCacheStorageLike | null {
  if (typeof caches === "undefined") {
    return null;
  }
  return caches as unknown as KernelCacheStorageLike;
}

/** Current browser kernel version once the cached package has been loaded. */
export function webKernelVersion(): string | null {
  if (typeof window === "undefined") {
    return null;
  }
  return window.__NYANDESK_WEB_KERNEL__?.version ?? null;
}

async function defaultRegisterServiceWorker(): Promise<void> {
  if (typeof navigator === "undefined" || !("serviceWorker" in navigator)) {
    return;
  }
  try {
    await navigator.serviceWorker.register("./sw.js", { scope: "./" });
    await navigator.serviceWorker.ready;
  } catch {
    // Cache Storage still prevents re-download; without a worker the import may hit the network.
  }
}

async function defaultLoadKernel(manifest: WebKernelManifest): Promise<void> {
  const entry = manifest.files.find(
    (file) => file.path === "kernel.js" || file.path.endsWith("/kernel.js"),
  );
  if (!entry) {
    throw new Error("代码包缺少 kernel.js。");
  }

  const module = (await import(/* @vite-ignore */ resolveUrl(entry.url))) as Record<string, unknown>;
  if (typeof module.describeKernel !== "function") {
    throw new Error("Web 内核入口无效。");
  }

  const metaEntry = manifest.files.find(
    (file) => file.path === "kernel.json" || file.path.endsWith("/kernel.json"),
  );
  let metadata: Record<string, unknown> | null = null;
  if (metaEntry) {
    try {
      const response = await fetch(resolveUrl(metaEntry.url), { cache: "no-store" });
      if (response.ok) {
        metadata = (await response.json()) as Record<string, unknown>;
      }
    } catch {
      metadata = null;
    }
  }

  window.__NYANDESK_WEB_KERNEL__ = Object.freeze({
    version: manifest.version,
    metadata,
    module,
  });
  document.documentElement.dataset.kernelVersion = manifest.version;
}

async function fetchManifest(fetchImpl: typeof fetch, manifestUrl: string): Promise<WebKernelManifest> {
  const response = await fetchImpl(manifestUrl, {
    cache: "no-store",
    headers: { Accept: "application/json" },
  });
  if (!response.ok) {
    throw new Error(`代码包清单不可用（HTTP ${response.status}）。`);
  }

  const raw = (await response.json()) as Partial<WebKernelManifest>;
  const version = typeof raw.version === "string" ? raw.version.trim() : "";
  if (!version) {
    throw new Error("代码包清单缺少版本号。");
  }
  if (!Array.isArray(raw.files) || raw.files.length === 0) {
    throw new Error("代码包清单为空。");
  }

  const files: WebKernelFile[] = [];
  for (const entry of raw.files) {
    if (!entry || typeof entry.url !== "string" || !entry.url.trim()) {
      throw new Error("代码包清单包含无效的资源项。");
    }
    files.push({
      path: typeof entry.path === "string" && entry.path ? entry.path : entry.url,
      url: entry.url,
      size: typeof entry.size === "number" && entry.size > 0 ? entry.size : undefined,
      sha256: typeof entry.sha256 === "string" ? entry.sha256 : undefined,
    });
  }

  return { version, files };
}

/** Returns true when every file of this package version is already in Cache Storage. */
export async function isKernelCached(
  manifest: WebKernelManifest,
  storage: KernelCacheStorageLike,
): Promise<boolean> {
  const cache = await storage.open(kernelCacheName(manifest.version));
  for (const file of manifest.files) {
    if (!(await cache.match(resolveUrl(file.url)))) {
      return false;
    }
  }
  return true;
}

async function downloadKernel(
  manifest: WebKernelManifest,
  storage: KernelCacheStorageLike,
  fetchImpl: typeof fetch,
  onProgress: (percent: number) => void,
  delay: (ms: number) => Promise<void>,
): Promise<void> {
  const cache = await storage.open(kernelCacheName(manifest.version));
  const total = manifest.files.length;

  for (let index = 0; index < total; index++) {
    const file = manifest.files[index]!;
    const url = resolveUrl(file.url);
    const response = await fetchImpl(url, { cache: "no-store" });
    if (!response.ok) {
      throw new Error(`代码包资源下载失败（${file.path}，HTTP ${response.status}）。`);
    }

    const declaredSize = file.size ?? Number(response.headers.get("content-length") ?? 0);
    let stored: Response;
    if (response.body && declaredSize > 0) {
      const reader = response.body.getReader();
      const chunks: BlobPart[] = [];
      let loaded = 0;
      for (;;) {
        const { done, value } = await reader.read();
        if (done) {
          break;
        }
        if (value) {
          chunks.push(value);
          loaded += value.byteLength;
          const fraction = Math.min(1, loaded / declaredSize);
          onProgress(((index + fraction) / total) * 100);
        }
      }
      const type = response.headers.get("content-type") ?? "application/octet-stream";
      stored = new Response(new Blob(chunks, { type }), {
        status: 200,
        headers: { "Content-Type": type },
      });
    } else {
      const buffer = await response.arrayBuffer();
      const type = response.headers.get("content-type") ?? "application/octet-stream";
      stored = new Response(buffer, {
        status: 200,
        headers: { "Content-Type": type },
      });
    }

    await cache.put(url, stored);
    onProgress(((index + 1) / total) * 100);
  }

  onProgress(100);
  await pruneOldCaches(manifest.version, storage);
  await delay(250);
  onProgress(0);
  await delay(150);
}

async function pruneOldCaches(version: string, storage: KernelCacheStorageLike): Promise<void> {
  if (!storage.keys || !storage.delete) {
    return;
  }
  const current = kernelCacheName(version);
  for (const name of await storage.keys()) {
    if (name.startsWith(KERNEL_CACHE_PREFIX) && name !== current) {
      await storage.delete(name);
    }
  }
}

interface GateUi {
  prompt(manifest: WebKernelManifest): Promise<void>;
  progress(percent: number): void;
  fail(message: string): void;
}

function createDefaultUi(): GateUi {
  let progressNode: HTMLProgressElement | null = null;
  let percentNode: HTMLElement | null = null;
  let statusNode: HTMLElement | null = null;
  let errorNode: HTMLElement | null = null;

  const ensurePanel = (manifest: WebKernelManifest, interactive: boolean): Promise<void> | void => {
    const root = document.getElementById("app");
    if (!root) {
      return;
    }
    clear(root);

    const gate = el("div", { class: "kernel-gate" });
    const panel = el("div", { class: "kernel-panel" });

    const brand = el("div", { class: "kernel-brand" });
    const mark = el("div", { class: "brand-mark" });
    mark.appendChild(icon("logo", 24));
    brand.appendChild(mark);
    const titles = el("div", {});
    titles.appendChild(el("h1", { text: "NyanDesk 喵桌" }));
    titles.appendChild(el("p", { text: "纯 Web 版 · 代码包准备" }));
    brand.appendChild(titles);
    panel.appendChild(brand);

    const body = el("div", { class: "kernel-body" });
    const heading = el("div", { class: "row" });
    heading.appendChild(el("h2", { text: "需要下载代码包" }));
    heading.appendChild(badge(`版本 ${manifest.version}`, "accent"));
    body.appendChild(heading);
    body.appendChild(
      el("p", {
        class: "small muted",
        text: "代码包包含网页语言实现的内核资源。下载完成后会写入浏览器缓存，进度归零并自动刷新页面；刷新后直接使用已缓存的内核，不会重复下载。",
      }),
    );
    const badges = el("div", { class: "row" });
    badges.appendChild(badge("Cache API", "success"));
    badges.appendChild(badge("按版本失效", "neutral"));
    badges.appendChild(badge(`${manifest.files.length} 个资源`, "neutral"));
    body.appendChild(badges);

    progressNode = el("progress", {
      class: "kernel-progress",
      attrs: { max: "100", value: "0", "aria-label": "代码包下载进度" },
    });
    percentNode = el("span", { class: "mono", text: "0%" });
    statusNode = el("span", { class: "small muted", text: "等待下载" });
    const meter = el("div", { class: "stack", attrs: { style: "gap:6px" } });
    meter.appendChild(progressNode);
    const meterLabels = el("div", { class: "row-between small" });
    meterLabels.appendChild(statusNode);
    meterLabels.appendChild(percentNode);
    meter.appendChild(meterLabels);
    body.appendChild(meter);

    errorNode = el("div", { class: "form-error", attrs: { role: "alert", hidden: true } });
    body.appendChild(errorNode);

    const actions = el("div", { class: "row" });
    if (interactive) {
      return new Promise<void>((resolve) => {
        const download = button("下载代码包", {
          variant: "primary",
          icon: "code",
          onClick: () => {
            download.disabled = true;
            if (statusNode) {
              statusNode.textContent = "正在下载代码包…";
            }
            resolve();
          },
        });
        actions.appendChild(download);
        body.appendChild(actions);
        panel.appendChild(body);
        panel.appendChild(
          el("p", {
            class: "kernel-note small dim",
            text: "Linux 桌面版由 .NET 宿主调用内核，不需要此步骤。",
          }),
        );
        gate.appendChild(panel);
        root.appendChild(gate);
      });
    }

    panel.appendChild(body);
    panel.appendChild(
      el("p", {
        class: "kernel-note small dim",
        text: "Linux 桌面版由 .NET 宿主调用内核，不需要此步骤。",
      }),
    );
    gate.appendChild(panel);
    root.appendChild(gate);
  };

  return {
    prompt(manifest) {
      const pending = ensurePanel(manifest, true);
      return pending instanceof Promise ? pending : Promise.resolve();
    },
    progress(percent) {
      const clamped = Math.max(0, Math.min(100, percent));
      if (progressNode) {
        progressNode.value = clamped;
      }
      if (percentNode) {
        percentNode.textContent = `${Math.round(clamped)}%`;
      }
      if (statusNode) {
        if (clamped >= 100) {
          statusNode.textContent = "下载完成，正在刷新页面…";
        } else if (clamped === 0) {
          statusNode.textContent = "进度已归零，正在刷新页面…";
        } else {
          statusNode.textContent = "正在下载代码包…";
        }
      }
    },
    fail(message) {
      if (errorNode) {
        errorNode.hidden = false;
        clear(errorNode);
        errorNode.appendChild(el("span", { text: message }));
      }
    },
  };
}

function renderKernelError(message: string): void {
  const root = document.getElementById("app");
  if (!root) {
    return;
  }
  clear(root);
  const gate = el("div", { class: "kernel-gate" });
  const panel = el("div", { class: "kernel-panel" });
  panel.appendChild(el("h2", { text: "代码包准备失败" }));
  panel.appendChild(el("p", { class: "small muted", text: message }));
  const retry = button("重新加载", {
    variant: "primary",
    icon: "refresh",
    onClick: () => window.location.reload(),
  });
  panel.appendChild(retry);
  gate.appendChild(panel);
  root.appendChild(gate);
}

/**
 * Pure Web gate: prompts for the versioned kernel package, caches it with Cache API,
 * resets the progress meter and reloads the page. A subsequent entry returns "ready"
 * without downloading again. The Linux host transport never calls this.
 */
export async function ensureWebKernel(options: WebKernelGateOptions = {}): Promise<WebKernelGateResult> {
  const customUi = Boolean(options.prompt || options.onProgress);
  let ui: GateUi | null = null;

  try {
    const fetchImpl = options.fetchImpl ?? window.fetch.bind(window);
    const storage = options.storage === undefined ? defaultStorage() : options.storage;
    if (!storage) {
      throw new Error("当前浏览器不支持 Cache API，无法缓存代码包。请使用 HTTPS 或现代浏览器。");
    }

    const registerServiceWorker = options.registerServiceWorker ?? defaultRegisterServiceWorker;
    await registerServiceWorker();

    const manifestUrl = options.manifestUrl ?? KERNEL_MANIFEST_URL;
    const manifest = await fetchManifest(fetchImpl, manifestUrl);
    if (await isKernelCached(manifest, storage)) {
      const loadKernel = options.loadKernel ?? defaultLoadKernel;
      await loadKernel(manifest);
      return "ready";
    }

    ui = customUi ? null : createDefaultUi();
    const prompt = options.prompt ?? ((value: WebKernelManifest) => ui!.prompt(value));
    const onProgress = options.onProgress ?? ((percent: number) => ui!.progress(percent));
    const delay = options.delay ?? ((ms: number) => new Promise<void>((resolve) => window.setTimeout(resolve, ms)));
    const reload = options.reload ?? (() => window.location.reload());

    await prompt(manifest);
    await downloadKernel(manifest, storage, fetchImpl, onProgress, delay);
    reload();
    return "reloaded";
  } catch (error) {
    const message = error instanceof Error ? error.message : "代码包下载失败。";
    if (ui) {
      ui.fail(message);
    } else if (!customUi) {
      renderKernelError(message);
    }
    throw error;
  }
}
