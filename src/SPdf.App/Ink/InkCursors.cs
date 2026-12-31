using System.IO;
using System.Windows.Input;
using System.Windows.Media;

namespace SPdf.App.Ink;

/// <summary>
/// Indicatore della penna ben visibile anche con il mouse: un cerchio del colore della penna
/// con bordo bianco e scuro (si vede su fogli chiari e scuri) e un punto centrale.
/// </summary>
public static class InkCursors
{
    private static readonly Dictionary<(uint, int, int), Cursor> Cache = new();

    /// <summary>Diametro in pixel a 96 dpi per ogni livello (1..4).</summary>
    private static readonly int[] Diameters = { 0, 9, 14, 20, 28 };

    public static Cursor? Get(int level, uint argb, double dpiScale)
    {
        if (level <= 0) return null;
        level = Math.Clamp(level, 1, 4);
        var scale = Math.Clamp(dpiScale, 1, 3);
        var key = (argb | 0xFF000000u, level, (int)Math.Round(scale * 100));
        if (Cache.TryGetValue(key, out var cached)) return cached;
        try
        {
            var cursor = Build(Diameters[level] * scale, key.Item1);
            Cache[key] = cursor;
            return cursor;
        }
        catch (Exception ex)
        {
            SPdf.Core.Settings.AppPaths.Log("Indicatore della penna non creato: " + ex.Message);
            return null;
        }
    }

    private static Cursor Build(double diameter, uint argb)
    {
        var size = (int)Math.Ceiling(diameter) + 4;
        if (size % 2 == 1) size++;
        size = Math.Clamp(size, 16, 128);
        var center = size / 2.0;
        var r = diameter / 2.0;

        // pixel BGRA disegnati a mano con bordo sfumato (antialias)
        var px = new byte[size * size * 4];
        var color = (R: (byte)(argb >> 16), G: (byte)(argb >> 8), B: (byte)argb);
        var outer = r;              // bordo scuro esterno
        var white = r - 1.2;        // anello bianco
        var fill = r - 2.6;         // colore della penna (semitrasparente)
        var dot = Math.Max(1.2, r * 0.18);

        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var d = Math.Sqrt((x + 0.5 - center) * (x + 0.5 - center) + (y + 0.5 - center) * (y + 0.5 - center));
                double a; byte cr, cg, cb;
                if (d <= dot) { a = 1; (cr, cg, cb) = (color.R, color.G, color.B); }
                else if (d <= fill) { a = 0.28; (cr, cg, cb) = (color.R, color.G, color.B); }
                else if (d <= white) { a = 1; (cr, cg, cb) = (255, 255, 255); }
                else if (d <= outer + 0.8) { a = Math.Clamp(outer + 0.8 - d, 0, 1) * 0.85; (cr, cg, cb) = (30, 32, 40); }
                else continue;
                var i = ((size - 1 - y) * size + x) * 4; // DIB dal basso verso l'alto
                // alfa premoltiplicata non richiesta dai cursori: BGRA diretto
                px[i] = cb; px[i + 1] = cg; px[i + 2] = cr; px[i + 3] = (byte)Math.Round(a * 255);
            }
        }

        // file .cur: ICONDIR + ICONDIRENTRY + BITMAPINFOHEADER + pixel + maschera AND
        var maskStride = ((size + 31) / 32) * 4;
        var mask = new byte[maskStride * size]; // tutta a zero: decide l'alfa
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, System.Text.Encoding.ASCII, leaveOpen: true))
        {
            var dibSize = 40 + px.Length + mask.Length;
            w.Write((short)0); w.Write((short)2); w.Write((short)1);          // reserved, tipo cursore, 1 immagine
            w.Write((byte)(size >= 256 ? 0 : size)); w.Write((byte)(size >= 256 ? 0 : size));
            w.Write((byte)0); w.Write((byte)0);
            w.Write((short)(size / 2)); w.Write((short)(size / 2));          // punto attivo al centro
            w.Write(dibSize); w.Write(6 + 16);
            w.Write(40); w.Write(size); w.Write(size * 2);                      // BITMAPINFOHEADER
            w.Write((short)1); w.Write((short)32); w.Write(0); w.Write(px.Length + mask.Length);
            w.Write(0); w.Write(0); w.Write(0); w.Write(0);
            w.Write(px);
            w.Write(mask);
        }
        ms.Position = 0;
        return new Cursor(ms, scaleWithDpi: false);
    }
}
