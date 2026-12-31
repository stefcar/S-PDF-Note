using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SPdf.App.Services;

/// <summary>Immagini: lettura dagli appunti, codifica PNG e rimozione dello sfondo.</summary>
public static class ImageTools
{
    private static readonly string[] ImageExtensions = { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff" };

    public static bool IsImageFile(string path) =>
        ImageExtensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    public static BitmapSource? Decode(string? base64)
    {
        if (string.IsNullOrEmpty(base64)) return null;
        try { return Decode(Convert.FromBase64String(base64)); }
        catch { return null; }
    }

    public static BitmapSource? Decode(byte[] bytes)
    {
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = new MemoryStream(bytes);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    public static (byte[] Pixels, int Width, int Height) ToBgra(BitmapSource source)
    {
        var converted = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        var w = converted.PixelWidth;
        var h = converted.PixelHeight;
        var pixels = new byte[w * h * 4];
        converted.CopyPixels(pixels, w * 4, 0);
        return (pixels, w, h);
    }

    public static BitmapSource FromBgra(byte[] pixels, int width, int height)
    {
        var bmp = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
        bmp.Freeze();
        return bmp;
    }

    public static string EncodePngBase64(BitmapSource source)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return Convert.ToBase64String(ms.ToArray());
    }

    /// <summary>
    /// Immagine negli appunti: formato PNG (Strumento di cattura, browser), bitmap classica
    /// (resa opaca: alcune bitmap degli appunti hanno il canale alfa a zero) oppure file immagine copiati.
    /// </summary>
    public static BitmapSource? FromClipboard()
    {
        try
        {
            var data = Clipboard.GetDataObject();
            if (data == null) return null;

            if (data.GetDataPresent("PNG") && data.GetData("PNG") is MemoryStream png)
            {
                var decoded = Decode(png.ToArray());
                if (decoded != null) return decoded;
            }

            if (Clipboard.ContainsImage())
            {
                var img = Clipboard.GetImage();
                if (img != null)
                {
                    var opaque = new FormatConvertedBitmap(img, PixelFormats.Bgr32, null, 0);
                    opaque.Freeze();
                    return opaque;
                }
            }

            if (Clipboard.ContainsFileDropList())
            {
                foreach (var file in Clipboard.GetFileDropList())
                {
                    if (file != null && IsImageFile(file) && File.Exists(file))
                    {
                        var decoded = Decode(File.ReadAllBytes(file));
                        if (decoded != null) return decoded;
                    }
                }
            }
        }
        catch
        {
            // appunti occupati da un altro programma
        }
        return null;
    }

    /// <summary>
    /// Rende trasparenti i pixel vicini al colore indicato.
    /// <paramref name="tolerance"/> 0..100; con <paramref name="contiguous"/> solo la zona collegata al punto scelto;
    /// con <paramref name="soft"/> i pixel di confine diventano semitrasparenti (bordi più puliti).
    /// </summary>
    public static byte[] RemoveBackground(byte[] source, int width, int height, Color key, double tolerance,
        bool contiguous, int seedX, int seedY, bool soft)
    {
        var result = (byte[])source.Clone();
        var limit = tolerance / 100.0 * 441.7;
        var feather = soft ? Math.Max(8, limit * 0.35) : 0;
        var outer = limit + feather;

        double Distance(int i)
        {
            var db = source[i] - key.B;
            var dg = source[i + 1] - key.G;
            var dr = source[i + 2] - key.R;
            return Math.Sqrt(dr * dr + dg * dg + db * db);
        }

        void Apply(int i, double d)
        {
            if (d <= limit)
            {
                result[i] = result[i + 1] = result[i + 2] = result[i + 3] = 0;
            }
            else if (d < outer)
            {
                var keep = (d - limit) / feather;
                result[i + 3] = (byte)(source[i + 3] * keep);
            }
        }

        if (!contiguous)
        {
            for (var i = 0; i < result.Length; i += 4)
                Apply(i, Distance(i));
            return result;
        }

        // riempimento a partire dal punto scelto (solo la zona collegata)
        seedX = Math.Clamp(seedX, 0, width - 1);
        seedY = Math.Clamp(seedY, 0, height - 1);
        var visited = new bool[width * height];
        var queue = new Queue<int>();
        queue.Enqueue(seedY * width + seedX);
        visited[seedY * width + seedX] = true;
        while (queue.Count > 0)
        {
            var p = queue.Dequeue();
            var d = Distance(p * 4);
            if (d >= outer) continue;
            Apply(p * 4, d);
            var x = p % width;
            var y = p / width;
            if (x > 0) Visit(p - 1);
            if (x < width - 1) Visit(p + 1);
            if (y > 0) Visit(p - width);
            if (y < height - 1) Visit(p + width);
        }
        return result;

        void Visit(int q)
        {
            if (visited[q]) return;
            visited[q] = true;
            queue.Enqueue(q);
        }
    }

    public static Color PixelColor(byte[] bgra, int width, int x, int y)
    {
        var i = (y * width + x) * 4;
        return Color.FromArgb(255, bgra[i + 2], bgra[i + 1], bgra[i]);
    }

    /// <summary>
    /// Ricodifica un'immagine (PNG, JPEG, TIFF...) in JPEG, rimpicciolita se il lato lungo supera maxSide.
    /// null se non decodificabile. Usabile da un thread in background.
    /// </summary>
    public static (byte[] Jpeg, int Width, int Height)? RecompressJpeg(byte[] data, int maxSide, int quality)
    {
        try
        {
            using var ms = new MemoryStream(data);
            var decoder = BitmapDecoder.Create(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            BitmapSource src = decoder.Frames[0];
            var longest = Math.Max(src.PixelWidth, src.PixelHeight);
            if (longest > maxSide)
            {
                var k = (double)maxSide / longest;
                src = new TransformedBitmap(src, new ScaleTransform(k, k));
            }
            var rgb = new FormatConvertedBitmap(src, PixelFormats.Bgr24, null, 0);
            var enc = new JpegBitmapEncoder { QualityLevel = Math.Clamp(quality, 20, 100) };
            enc.Frames.Add(BitmapFrame.Create(rgb));
            using var outStream = new MemoryStream();
            enc.Save(outStream);
            return (outStream.ToArray(), rgb.PixelWidth, rgb.PixelHeight);
        }
        catch
        {
            return null;
        }
    }
}
