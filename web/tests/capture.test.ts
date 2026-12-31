import { describe, expect, it } from "vitest";
import {
  captureSourceStatusText,
  formatDisplaySize,
  inputBackendStatusText,
  inputSummaryText,
  primaryDisplay,
  resolveCapturePreview,
} from "../src/lib/capture";
import type { CaptureStatusView } from "../src/types";

function snapshot(overrides: Partial<CaptureStatusView> = {}): CaptureStatusView {
  return {
    state: "ready",
    label: "画面源正常",
    selected: {
      kind: "dxgi_desktop_duplication",
      sourceId: "dxgi",
      label: "DXGI 桌面复制",
      available: true,
      reason: "none",
      reasonText: "正常",
      displayCount: 1,
      displays: [
        {
          index: 0,
          outputName: "\\\\.\\DISPLAY1",
          adapterName: "AMD Radeon",
          width: 2560,
          height: 1600,
          left: 0,
          top: 0,
          primary: true,
          virtual: false,
        },
      ],
      windowsVerificationPending: true,
    },
    sources: [],
    physicalDisplayCount: 1,
    displays: [
      {
        index: 0,
        outputName: "\\\\.\\DISPLAY1",
        adapterName: "AMD Radeon",
        width: 2560,
        height: 1600,
        left: 0,
        top: 0,
        primary: true,
        virtual: false,
      },
    ],
    input: {
      available: false,
      label: "输入不可用",
      reasonText: "仅 Windows 支持 SendInput",
      backends: [],
      windowsVerificationPending: true,
    },
    drivers: {
      bundledInInstaller: false,
      requiresUserInstall: true,
      licensePolicy: "",
      adapters: [],
    },
    windowsVerificationPending: true,
    ...overrides,
  };
}

describe("capture degradation helpers", () => {
  it("maps headless_frames to the exact degraded label and synthesized resolution", () => {
    const preview = resolveCapturePreview(
      snapshot({
        state: "headless_frames",
        label: "无显示器，仅画面",
        reasonCode: "no_displays",
        reasonText: "未检测到物理显示器；使用 Headless 合成器（1280 × 720 软件画面）",
        physicalDisplayCount: 0,
        displays: [
          {
            index: 0,
            outputName: "headless-0",
            adapterName: "NyanDesk Headless Compositor",
            width: 1280,
            height: 720,
            left: 0,
            top: 0,
            primary: true,
            virtual: true,
          },
        ],
      }),
    );

    expect(preview.degraded).toBe(true);
    expect(preview.label).toBe("无显示器，仅画面");
    expect(preview.tone).toBe("warning");
    expect(preview.detail).toContain("未检测到物理显示器");
    expect(preview.resolution).toEqual({ width: 1280, height: 720 });
    expect(preview.physicalDisplays).toBe(0);
  });

  it("maps no_frames to the exact no-picture label and keeps the reason", () => {
    const preview = resolveCapturePreview(
      snapshot({
        state: "no_frames",
        label: "无可用画面",
        reasonCode: "platform_unsupported",
        reasonText: "DXGI 桌面复制：仅 Windows 支持；Headless 合成器：已禁用",
        selected: undefined,
        physicalDisplayCount: 0,
        displays: [],
      }),
    );

    expect(preview.degraded).toBe(true);
    expect(preview.label).toBe("无可用画面");
    expect(preview.tone).toBe("danger");
    expect(preview.detail).toContain("Headless 合成器");
    expect(preview.resolution).toBeNull();
  });

  it("prefers the primary physical display over virtual outputs", () => {
    const preview = resolveCapturePreview(
      snapshot({
        displays: [
          {
            index: 0,
            outputName: "virtual-0",
            adapterName: "Virtual",
            width: 1280,
            height: 720,
            left: 0,
            top: 0,
            primary: true,
            virtual: true,
          },
          {
            index: 1,
            outputName: "\\\\.\\DISPLAY1",
            adapterName: "AMD Radeon",
            width: 2560,
            height: 1600,
            left: 0,
            top: 0,
            primary: true,
            virtual: false,
          },
        ],
      }),
    );

    expect(preview.degraded).toBe(false);
    expect(preview.label).toBe("画面源正常");
    expect(preview.resolution).toEqual({ width: 2560, height: 1600 });
  });

  it("falls back to the selected source displays when the top-level list is empty", () => {
    const base = snapshot();
    const display = primaryDisplay({ ...base, displays: [] });
    expect(display?.outputName).toBe("\\\\.\\DISPLAY1");
    expect(formatDisplaySize(display)).toBe("2560 × 1600");
    expect(primaryDisplay(null)).toBeNull();
  });

  it("formats backend and source reasons without hiding unavailable entries", () => {
    expect(
      captureSourceStatusText({
        kind: "dxgi_desktop_duplication",
        sourceId: "dxgi",
        label: "DXGI 桌面复制",
        available: false,
        reason: "platform_unsupported",
        reasonText: "当前平台不支持该采集源",
        detail: "仅 Windows 支持 DXGI 桌面复制",
        displayCount: 0,
        displays: [],
        windowsVerificationPending: true,
      }),
    ).toBe("仅 Windows 支持 DXGI 桌面复制");

    expect(
      inputBackendStatusText({
        kind: "virtual_hid_driver",
        backendId: "virtual-hid",
        label: "虚拟 HID 驱动",
        available: false,
        reason: "driver_not_installed",
        reasonText: "未检测到可选驱动组件",
        detail: "未检测到虚拟输入驱动",
        windowsVerificationPending: true,
      }),
    ).toBe("未检测到虚拟输入驱动");

    expect(inputSummaryText(snapshot().input)).toBe("不可用");
    expect(
      inputSummaryText({
        available: true,
        label: "输入可用",
        selected: {
          kind: "send_input",
          backendId: "sendinput",
          label: "SendInput",
          available: true,
          reason: "none",
          reasonText: "正常",
          windowsVerificationPending: true,
        },
        backends: [],
        windowsVerificationPending: true,
      }),
    ).toBe("SendInput");
  });
});
