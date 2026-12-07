using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Spruce.Core.Abstractions;
using Windows.Graphics.Imaging;

namespace Spruce.Windows;

/// <summary>
/// Decodes an image with Windows Imaging (Windows.Graphics.Imaging.BitmapDecoder, so every codec Windows has,
/// including HEIC when its extension is installed) straight to a 9×8 thumbnail, then to 8-bit gray (BT.601 luma)
/// for the similar-photos dHash. EXIF orientation is ignored so the output is always exactly 9×8 (72 bytes);
/// a rotated copy of a photo therefore hashes differently, as it would in most dHash tools.
/// </summary>
[SupportedOSPlatform("windows10.0.19041.0")]
public sealed class WinImageDecoder : IImageDecoder
{
    private const int W = 9, H = 8;
    private const long MaxFileBytes = 512L * 1024 * 1024;

    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".jpe", ".jfif", ".png", ".bmp", ".gif", ".tif", ".tiff", ".webp", ".heic", ".heif",
        ".ico", ".jxr", ".wdp", ".dng", ".avif",
    };

    public byte[]? DecodeGray9x8(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !Extensions.Contains(Path.GetExtension(path))) return null;
            var info = new FileInfo(path);
            if (!info.Exists || info.Length == 0 || info.Length > MaxFileBytes) return null;
            return Sync.Run(() => DecodeAsync(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException or ArgumentException
                                       or InvalidOperationException or NotSupportedException or OverflowException)
        {
            return null; // not an image Windows can decode, or unreadable
        }
    }

    private static async Task<byte[]?> DecodeAsync(string path)
    {
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 64 * 1024, useAsync: true);
        using var stream = file.AsRandomAccessStream();
        var decoder = await BitmapDecoder.CreateAsync(stream);
        var transform = new BitmapTransform
        {
            ScaledWidth = W,
            ScaledHeight = H,
            InterpolationMode = BitmapInterpolationMode.Fant, // area averaging: the right filter for a tiny thumbnail
        };
        var pixels = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, transform,
            ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
        var bgra = pixels.DetachPixelData();
        if (bgra.Length < W * H * 4) return null;
        var gray = new byte[W * H];
        for (var i = 0; i < gray.Length; i++)
        {
            var b = bgra[i * 4];
            var g = bgra[i * 4 + 1];
            var r = bgra[i * 4 + 2];
            gray[i] = (byte)((r * 299 + g * 587 + b * 114 + 500) / 1000);
        }
        return gray;
    }
}
