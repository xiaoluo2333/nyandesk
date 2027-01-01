using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace NyanDesk.Desktop.Services;

/// <summary>
/// Captures the app's own rendered UI tree with <see cref="RenderTargetBitmap"/> and
/// encodes it as PNG. It never uses OS-level screen capture. Must run on the UI thread.
/// </summary>
internal static class InAppCapture
{
    public static async Task<byte[]?> CapturePngAsync(FrameworkElement root)
    {
        if (root.XamlRoot is null || root.ActualWidth <= 0 || root.ActualHeight <= 0)
        {
            return null;
        }

        var bitmap = new RenderTargetBitmap();
        await bitmap.RenderAsync(root);
        int width = bitmap.PixelWidth;
        int height = bitmap.PixelHeight;
        if (width <= 0 || height <= 0)
        {
            return null;
        }

        IBuffer pixels = await bitmap.GetPixelsAsync();
        using var softwareBitmap = new SoftwareBitmap(BitmapPixelFormat.Bgra8, width, height, BitmapAlphaMode.Premultiplied);
        softwareBitmap.CopyFromBuffer(pixels);

        using var stream = new InMemoryRandomAccessStream();
        BitmapEncoder encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        encoder.SetSoftwareBitmap(softwareBitmap);
        await encoder.FlushAsync();

        uint size = (uint)stream.Size;
        if (size == 0)
        {
            return null;
        }

        stream.Seek(0);
        using var reader = new DataReader(stream.GetInputStreamAt(0));
        await reader.LoadAsync(size);
        byte[] result = new byte[size];
        reader.ReadBytes(result);
        return result;
    }
}
