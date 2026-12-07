using System.Numerics;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.Graphics.Canvas;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;
using Spruce.App.Controls;
using Windows.Graphics.DirectX;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using Windows.UI;

namespace Spruce.App.Tour;

/// <summary>
/// One screenshot: RenderTargetBitmap of a window's root element, the Win2D swap-chain layers (snow, confetti) that
/// RenderTargetBitmap cannot see painted on top at their place, then a PNG through BitmapEncoder.
/// </summary>
internal static class TourCapture
{
    /// <param name="renderScale">More than 1 renders the element larger than it is on screen (the 360 px tray flyout
    /// is captured at 2× so it reads next to the 1100 px window shots).</param>
    public static async Task SaveAsync(FrameworkElement root, (FrameworkElement Element, ISnapshotPaint Paint)[] layers, Color? background, string path, double renderScale = 1)
    {
        var rtb = new RenderTargetBitmap();
        int width = 0, height = 0;
        // The first render after a layout change can come back empty: try a few frames.
        for (int attempt = 0; attempt < 4 && (width == 0 || height == 0); attempt++)
        {
            if (attempt > 0) await Task.Delay(120);
            if (renderScale > 1 && root.ActualWidth > 0 && root.ActualHeight > 0)
            {
                var dips = root.XamlRoot?.RasterizationScale ?? 1;
                await rtb.RenderAsync(root, (int)Math.Round(root.ActualWidth * dips * renderScale), (int)Math.Round(root.ActualHeight * dips * renderScale));
            }
            else
            {
                await rtb.RenderAsync(root);
            }
            width = rtb.PixelWidth;
            height = rtb.PixelHeight;
        }
        if (width == 0 || height == 0) throw new InvalidOperationException($"RenderTargetBitmap returned an empty image for {Path.GetFileName(path)}");

        var pixels = (await rtb.GetPixelsAsync()).ToArray();
        double scale = root.ActualWidth > 0 ? width / root.ActualWidth : 1;
        if (background is not null || layers.Any(l => l.Paint.HasSnapshot))
            pixels = Compose(pixels, width, height, scale, root, layers, background);

        using var stream = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        double dpi = 96 * scale;
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, (uint)width, (uint)height, dpi, dpi, pixels);
        await encoder.FlushAsync();
        stream.Seek(0);
        await using var file = File.Create(path);
        await stream.AsStreamForRead().CopyToAsync(file);
    }

    /// <summary>The captured pixels over an optional solid background, with each visible Win2D layer painted at its
    /// offset inside <paramref name="root"/> (layer coordinates are DIPs; the capture is in pixels).</summary>
    private static byte[] Compose(byte[] pixels, int width, int height, double scale, FrameworkElement root, (FrameworkElement Element, ISnapshotPaint Paint)[] layers, Color? background)
    {
        var device = CanvasDevice.GetSharedDevice();
        using var target = new CanvasRenderTarget(device, width, height, 96);
        using (var ds = target.CreateDrawingSession())
        {
            ds.Clear(background ?? Color.FromArgb(0, 0, 0, 0));
            using (var captured = CanvasBitmap.CreateFromBytes(device, pixels, width, height, DirectXPixelFormat.B8G8R8A8UIntNormalized))
                ds.DrawImage(captured);
            foreach (var (element, paint) in layers)
            {
                if (!paint.HasSnapshot || element.ActualWidth <= 0 || element.ActualHeight <= 0) continue;
                var at = element.TransformToVisual(root).TransformPoint(new global::Windows.Foundation.Point(0, 0));
                var s = (float)scale;
                ds.Transform = Matrix3x2.CreateScale(s) * Matrix3x2.CreateTranslation((float)at.X * s, (float)at.Y * s);
                using (ds.CreateLayer(1f, new global::Windows.Foundation.Rect(0, 0, element.ActualWidth, element.ActualHeight)))
                    paint.PaintSnapshot(ds);
                ds.Transform = Matrix3x2.Identity;
            }
        }
        return target.GetPixelBytes();
    }
}
