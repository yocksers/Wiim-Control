using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkiaSharp;

namespace WiimControl;

sealed partial class WiimController
{
    private const int BackdropSize = 128;
    private const float BackdropBlur = 9;
    private const int BackdropCacheSize = 8;
    private const int NowPlayingBackdropSize = 256;
    private const float NowPlayingBackdropBlur = 3;

    private readonly List<(string Url, Bitmap Bitmap)> _backdrops = [];

    internal async Task<Bitmap?> GetBackdropAsync(string url)
    {
        lock (_backdrops)
        {
            int hit = _backdrops.FindIndex(b => b.Url == url);
            if (hit >= 0) return _backdrops[hit].Bitmap;
        }
        var thumbnail = await GetArtworkAsync(url).ConfigureAwait(false);
        if (thumbnail == null) return null;
        var backdrop = await Task.Run(() => BlurForBackdrop(thumbnail)).ConfigureAwait(false);
        if (backdrop == null) return null;
        var evicted = new List<Bitmap>();
        lock (_backdrops)
        {
            int existing = _backdrops.FindIndex(b => b.Url == url);
            if (existing >= 0)
            {
                evicted.Add(backdrop);
                backdrop = _backdrops[existing].Bitmap;
            }
            else _backdrops.Add((url, backdrop));
            while (_backdrops.Count > BackdropCacheSize)
            {
                evicted.Add(_backdrops[0].Bitmap);
                _backdrops.RemoveAt(0);
            }
        }
        if (evicted.Count > 0) DisposeWhenUnused(evicted);
        return backdrop;
    }

    internal static Bitmap? BlurForNowPlaying(Bitmap source, float blur = NowPlayingBackdropBlur)
    {
        try
        {
            using var scaled = source.CreateScaledBitmap(new PixelSize(NowPlayingBackdropSize, NowPlayingBackdropSize), BitmapInterpolationMode.MediumQuality);
            return BlurForBackdrop(scaled, NowPlayingBackdropSize, blur);
        }
        catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    private static Bitmap? BlurForBackdrop(Bitmap source, int size = BackdropSize, float blur = BackdropBlur)
    {
        try
        {
            using var pixels = ReadPixels(source);
            if (pixels == null) return null;
            var info = new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var surface = SKSurface.Create(info);
            if (surface == null) return null;
            using var filter = SKImageFilter.CreateBlur(blur, blur, SKShaderTileMode.Clamp);
            using var paint = new SKPaint { ImageFilter = filter, IsAntialias = true };
            using (var image = SKImage.FromBitmap(pixels)) surface.Canvas.DrawImage(image, new SKRect(0, 0, size, size), new SKSamplingOptions(SKCubicResampler.Mitchell), paint);
            var result = new WriteableBitmap(new PixelSize(size, size), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
            using (var buffer = result.Lock())
            {
                if (!surface.ReadPixels(info, buffer.Address, buffer.RowBytes, 0, 0))
                {
                    result.Dispose();
                    return null;
                }
            }
            return result;
        }
        catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException or ArgumentException or NullReferenceException)
        {
            return null;
        }
    }

    private const int PalePhotoWidth = 480;

    private static readonly float[] PaleColors =
    [
        0.18f, 0.22f, 0.02f, 0, 0.27f,
        0.07f, 0.33f, 0.02f, 0, 0.33f,
        0.07f, 0.22f, 0.13f, 0, 0.33f,
        0, 0, 0, 1, 0
    ];

    internal static Bitmap? PalePhoto(Bitmap source)
    {
        try
        {
            var size = source.PixelSize;
            double scale = Math.Min(1, (double)PalePhotoWidth / Math.Max(1, Math.Min(size.Width, size.Height)));
            var small = new PixelSize(Math.Max(1, (int)(size.Width * scale)), Math.Max(1, (int)(size.Height * scale)));
            using var scaled = source.CreateScaledBitmap(small, BitmapInterpolationMode.MediumQuality);
            using var pixels = ReadPixels(scaled);
            if (pixels == null) return null;
            var info = new SKImageInfo(small.Width, small.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var surface = SKSurface.Create(info);
            if (surface == null) return null;
            using var filter = SKColorFilter.CreateColorMatrix(PaleColors);
            using var paint = new SKPaint { ColorFilter = filter };
            surface.Canvas.DrawBitmap(pixels, 0, 0, paint);
            var result = new WriteableBitmap(small, new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
            using (var buffer = result.Lock())
                if (surface.ReadPixels(info, buffer.Address, buffer.RowBytes, 0, 0)) return result;
            result.Dispose();
            return null;
        }
        catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException or ArgumentException or NullReferenceException)
        {
            return null;
        }
    }

    private static SKBitmap? ReadPixels(Bitmap source)
    {
        var size = source.PixelSize;
        if (size.Width <= 0 || size.Height <= 0) return null;
        SKColorType? colorType = source.Format == PixelFormat.Bgra8888 ? SKColorType.Bgra8888
            : source.Format == PixelFormat.Rgba8888 ? SKColorType.Rgba8888
            : null;
        if (colorType is not { } type) return DecodePixels(source);
        var alpha = source.AlphaFormat switch
        {
            AlphaFormat.Unpremul => SKAlphaType.Unpremul,
            AlphaFormat.Opaque => SKAlphaType.Opaque,
            _ => SKAlphaType.Premul
        };
        var bitmap = new SKBitmap(new SKImageInfo(size.Width, size.Height, type, alpha));
        try
        {
            source.CopyPixels(new PixelRect(size), bitmap.GetPixels(), bitmap.ByteCount, bitmap.RowBytes);
            return bitmap;
        }
        catch (Exception)
        {
            bitmap.Dispose();
            throw;
        }
    }

    private static SKBitmap? DecodePixels(Bitmap source)
    {
        using var encoded = new MemoryStream();
        source.Save(encoded, new PngBitmapEncoderOptions { CompressionLevel = System.IO.Compression.CompressionLevel.Fastest });
        encoded.Position = 0;
        return SKBitmap.Decode(encoded);
    }
}
