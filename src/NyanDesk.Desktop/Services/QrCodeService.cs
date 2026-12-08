using QRCoder;

namespace NyanDesk.Desktop.Services;

/// <summary>Renders device QR payloads locally as PNG (no network access).</summary>
public static class QrCodeService
{
    /// <summary>Creates a PNG QR code for the given payload text.</summary>
    public static byte[] CreatePng(string payload, int pixelsPerModule = 8)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(payload);
        ArgumentOutOfRangeException.ThrowIfLessThan(pixelsPerModule, 1);

        var generator = new QRCodeGenerator();
        using QRCodeData data = generator.CreateQrCode(payload, QRCodeGenerator.ECCLevel.Q);
        var code = new PngByteQRCode(data);
        return code.GetGraphic(pixelsPerModule);
    }
}
