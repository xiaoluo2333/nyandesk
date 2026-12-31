import { describe, expect, it, vi } from "vitest";
import { createRemoteTransport } from "../src/api/remote";
import {
  CERTIFICATE_MODES,
  PORT80_POLICIES,
  certificateModeLabel,
  describeChainTrust,
  isPublicCertificateMode,
  port80PolicyLabel,
} from "../src/lib/tls";
import type { ServerTlsStatus } from "../src/types";

function baseStatus(overrides: Partial<ServerTlsStatus> = {}): ServerTlsStatus {
  return {
    mode: "self_signed",
    port80Policy: "redirect",
    tlsActive: true,
    currentHost: "127.0.0.1",
    selfSignedAvailable: true,
    privateCaFingerprint: "aa".repeat(32),
    browserTrust: { caDownloadPath: "/api/v1/certificate/ca", caFingerprint: "aa".repeat(32) },
    acme: { enabled: false, domains: [], challenge: "http-01" },
    port80Listening: false,
    certificate: {
      serverSubject: "CN=127.0.0.1",
      serverIssuer: "CN=NyanDesk Local CA",
      serverFingerprint: "bb".repeat(32),
      serialNumber: "01",
      notBeforeUtc: "2026-01-01T00:00:00Z",
      notAfterUtc: "2026-04-01T00:00:00Z",
      dnsNames: ["localhost"],
      ipAddresses: ["127.0.0.1"],
      chainFingerprints: [],
      chainComplete: true,
      rootTrustedByOs: false,
    },
    ...overrides,
  };
}

describe("server TLS helpers", () => {
  it("offers the three certificate type choices and port-80 policies", () => {
    expect(CERTIFICATE_MODES.map((item) => item.mode)).toEqual([
      "self_signed",
      "public_ip",
      "public_domain",
    ]);
    expect(CERTIFICATE_MODES.map((item) => item.label)).toEqual([
      "自签（默认，私有链路用）",
      "公开证书导入（IP 版）",
      "公开证书导入（域名版）",
    ]);
    expect(PORT80_POLICIES.map((item) => item.policy)).toEqual(["redirect", "off"]);
    expect(port80PolicyLabel("redirect")).toBe("只跳转");
    expect(port80PolicyLabel("off")).toBe("关闭");
    expect(certificateModeLabel("self_signed")).toBe("自签证书");
    expect(certificateModeLabel("public_ip")).toBe("公开证书（IP 版）");
    expect(certificateModeLabel("public_domain")).toBe("公开证书（域名版）");
    expect(isPublicCertificateMode("self_signed")).toBe(false);
    expect(isPublicCertificateMode("public_domain")).toBe(true);
  });

  it("describes private CA and public chain trust states", () => {
    expect(describeChainTrust(baseStatus())).toBe("自签私有 CA");
    const publicWithOsRoot = baseStatus({
      mode: "public_ip",
      certificate: {
        ...baseStatus().certificate!,
        chainFingerprints: ["cc".repeat(32), "dd".repeat(32)],
        rootTrustedByOs: true,
      },
    });
    expect(describeChainTrust(publicWithOsRoot)).toBe("2 级 · 系统信任根");
    const publicWithBundledRoot = baseStatus({
      mode: "public_domain",
      certificate: {
        ...baseStatus().certificate!,
        chainFingerprints: ["cc".repeat(32)],
        rootTrustedByOs: false,
      },
    });
    expect(describeChainTrust(publicWithBundledRoot)).toBe("1 级 · 含根证书（系统未信任）");
    const incomplete = baseStatus({
      mode: "public_domain",
      certificate: {
        ...baseStatus().certificate!,
        chainComplete: false,
      },
    });
    expect(describeChainTrust(incomplete)).toBe("证书链不完整");
  });

  it("remote transport sends TLS import and port-80 requests with CSRF header", async () => {
    const calls: Array<{ url: string; init?: RequestInit }> = [];
    vi.stubGlobal("window", { location: { origin: "https://desk.example.com" } });
    vi.stubGlobal(
      "fetch",
      vi.fn(async (url: string, init?: RequestInit) => {
        calls.push({ url, init });
        return new Response(
          JSON.stringify(
            url.includes("/port80")
              ? baseStatus({ port80Policy: "off" })
              : {
                  status: baseStatus({ mode: "public_ip" }),
                  message: "已导入",
                  reloaded: true,
                },
          ),
          { status: 200, headers: { "Content-Type": "application/json" } },
        );
      }),
    );

    try {
      const transport = createRemoteTransport();
      const result = await transport.importServerCertificate!({
        mode: "public_ip",
        fileName: "fullchain.pem",
        contentBase64: "LS0t",
      });
      expect(result.reloaded).toBe(true);
      expect(calls[0]?.url).toBe("/api/v1/web/tls/import");
      const headers = calls[0]?.init?.headers as Record<string, string>;
      expect(headers["X-NyanDesk-Web"]).toBe("1");
      expect(JSON.parse(String(calls[0]?.init?.body))).toMatchObject({ mode: "public_ip" });

      const status = await transport.setPort80Policy!("off");
      expect(status.port80Policy).toBe("off");
      expect(calls[1]?.url).toBe("/api/v1/web/tls/port80");
      expect(JSON.parse(String(calls[1]?.init?.body))).toEqual({ policy: "off" });
    } finally {
      vi.unstubAllGlobals();
    }
  });
});
