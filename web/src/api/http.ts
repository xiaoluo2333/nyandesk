import { ApiError } from "../types";

interface RequestOptions {
  method?: "GET" | "POST";
  body?: unknown;
  headers?: Record<string, string>;
  signal?: AbortSignal;
}

interface ErrorPayload {
  error?: { code?: string; message?: string };
}

/** Fetch wrapper: same-origin only, no-store, JSON in/out, typed API errors. */
export async function requestJson<T>(url: string, options: RequestOptions = {}): Promise<T> {
  const response = await fetch(url, {
    method: options.method ?? "GET",
    credentials: "same-origin",
    cache: "no-store",
    redirect: "error",
    headers: {
      Accept: "application/json",
      ...(options.body === undefined ? {} : { "Content-Type": "application/json" }),
      ...options.headers,
    },
    ...(options.body === undefined ? {} : { body: JSON.stringify(options.body) }),
    ...(options.signal ? { signal: options.signal } : {}),
  });

  const text = await response.text();
  let payload: unknown = null;
  if (text) {
    try {
      payload = JSON.parse(text) as unknown;
    } catch {
      payload = null;
    }
  }

  if (!response.ok) {
    const error = (payload as ErrorPayload | null)?.error;
    throw new ApiError(
      response.status,
      error?.code ?? `http_${response.status}`,
      error?.message ?? `请求失败（HTTP ${response.status}）。`,
    );
  }

  return payload as T;
}

/** Wraps fetch failures in the same error shape the UI already renders. */
export async function withNetworkError<T>(task: () => Promise<T>): Promise<T> {
  try {
    return await task();
  } catch (error) {
    if (error instanceof ApiError) {
      throw error;
    }
    const message =
      error instanceof Error && error.name === "AbortError"
        ? "请求超时，请重试。"
        : "无法连接到本地桥接服务，请确认 NyanDesk 宿主仍在运行。";
    throw new ApiError(0, "network_error", message);
  }
}
