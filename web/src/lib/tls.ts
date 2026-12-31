import type {
  Port80Policy,
  ServerCertificateMode,
  ServerTlsStatus,
} from "../types";

export interface CertificateModeOption {
  mode: ServerCertificateMode;
  label: string;
  publicImport: boolean;
}

export const CERTIFICATE_MODES: readonly CertificateModeOption[] = [
  { mode: "self_signed", label: "自签（默认，私有链路用）", publicImport: false },
  { mode: "public_ip", label: "公开证书导入（IP 版）", publicImport: true },
  { mode: "public_domain", label: "公开证书导入（域名版）", publicImport: true },
];

export const PORT80_POLICIES: readonly { policy: Port80Policy; label: string }[] = [
  { policy: "redirect", label: "只跳转（301 → 443）" },
  { policy: "off", label: "关闭" },
];

export function certificateModeLabel(mode: ServerCertificateMode): string {
  switch (mode) {
    case "public_ip":
      return "公开证书（IP 版）";
    case "public_domain":
      return "公开证书（域名版）";
    default:
      return "自签证书";
  }
}

export function port80PolicyLabel(policy: Port80Policy): string {
  return policy === "off" ? "关闭" : "只跳转";
}

export function isPublicCertificateMode(mode: ServerCertificateMode): boolean {
  return mode !== "self_signed";
}

export function describeChainTrust(status: ServerTlsStatus): string {
  const certificate = status.certificate;
  if (!certificate) {
    return "—";
  }
  if (!isPublicCertificateMode(status.mode)) {
    return "自签私有 CA";
  }
  const levels = certificate.chainFingerprints.length;
  if (!certificate.chainComplete || levels === 0) {
    return "证书链不完整";
  }
  return certificate.rootTrustedByOs
    ? `${levels} 级 · 系统信任根`
    : `${levels} 级 · 含根证书（系统未信任）`;
}
