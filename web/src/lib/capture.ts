import type {
  CaptureDisplayView,
  CaptureSourceView,
  CaptureStatusView,
  InputBackendView,
  InputStatusView,
} from "../types";
import type { Resolution } from "./preview";

export interface CapturePreviewStatus {
  degraded: boolean;
  label: string;
  detail: string;
  tone: "neutral" | "success" | "warning" | "danger";
  resolution: Resolution | null;
  sourceLabel: string;
  physicalDisplays: number;
  windowsPending: boolean;
}

/** Picks the primary physical display, falling back to the selected source's first output. */
export function primaryDisplay(
  capture: CaptureStatusView | null | undefined,
): CaptureDisplayView | null {
  if (!capture) {
    return null;
  }
  const pool =
    capture.displays && capture.displays.length > 0
      ? capture.displays
      : capture.selected?.displays ?? [];
  return (
    pool.find((display) => !display.virtual && display.primary) ??
    pool.find((display) => !display.virtual) ??
    pool[0] ??
    null
  );
}

export function displayResolution(
  display: CaptureDisplayView | null | undefined,
): Resolution | null {
  if (!display || display.width <= 0 || display.height <= 0) {
    return null;
  }
  return { width: display.width, height: display.height };
}

export function formatDisplaySize(display: CaptureDisplayView | null | undefined): string {
  return display ? `${display.width} × ${display.height}` : "未知";
}

/** Maps the host capture snapshot to the preview card's display state. */
export function resolveCapturePreview(
  capture: CaptureStatusView | null | undefined,
): CapturePreviewStatus {
  if (!capture) {
    return {
      degraded: false,
      label: "",
      detail: "",
      tone: "neutral",
      resolution: null,
      sourceLabel: "",
      physicalDisplays: 0,
      windowsPending: false,
    };
  }

  const display = primaryDisplay(capture);
  const resolution = displayResolution(display);
  if (capture.state === "headless_frames") {
    return {
      degraded: true,
      label: "无显示器，仅画面",
      detail: capture.reasonText ?? capture.selected?.detail ?? "未检测到物理显示器",
      tone: "warning",
      resolution,
      sourceLabel: capture.selected?.label ?? capture.label,
      physicalDisplays: capture.physicalDisplayCount,
      windowsPending: capture.windowsVerificationPending,
    };
  }

  if (capture.state === "no_frames") {
    return {
      degraded: true,
      label: "无可用画面",
      detail: capture.reasonText ?? "没有可用的采集源",
      tone: "danger",
      resolution: null,
      sourceLabel: "",
      physicalDisplays: capture.physicalDisplayCount,
      windowsPending: capture.windowsVerificationPending,
    };
  }

  return {
    degraded: false,
    label: capture.label || "画面源正常",
    detail: "",
    tone: "success",
    resolution,
    sourceLabel: capture.selected?.label ?? "",
    physicalDisplays: capture.physicalDisplayCount,
    windowsPending: capture.windowsVerificationPending,
  };
}

export function captureSourceStatusText(source: CaptureSourceView): string {
  if (source.available) {
    return source.detail?.trim() || "可用";
  }
  return source.detail?.trim() || source.reasonText;
}

export function inputBackendStatusText(backend: InputBackendView): string {
  if (backend.available) {
    return backend.detail?.trim() || "可用";
  }
  return backend.detail?.trim() || backend.reasonText;
}

export function inputSummaryText(input: InputStatusView | null | undefined): string {
  if (!input) {
    return "未知";
  }
  if (input.available && input.selected) {
    return input.selected.label;
  }
  return "不可用";
}
