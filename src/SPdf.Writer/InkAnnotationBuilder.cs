using iText.IO.Font;
using iText.Kernel.Colors;
using iText.Kernel.Geom;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Annot;
using iText.Kernel.Pdf.Canvas;
using iText.Kernel.Pdf.Colorspace;
using iText.Kernel.Pdf.Extgstate;
using iText.Kernel.Pdf.Xobject;
using SPdf.Core.Ink;

namespace SPdf.Writer;

/// <summary>
/// Crea annotazioni /Ink standard con aspetto grafico (/AP) generato da S-PDF:
/// spessore variabile con la pressione, evidenziatore con fusione "moltiplica".
/// </summary>
internal static class InkAnnotationBuilder
{
    public static readonly PdfName SpdfKey = new(InkCodec.Key);

    public static PdfInkAnnotation Build(PdfDocument doc, PdfPage page, InkStrokeData stroke, string? author)
    {
        var mapper = new PageMapper(page);

        // Punti nello spazio utente PDF
        var pts = new List<(float X, float Y, float P)>(stroke.Points.Count);
        foreach (var p in stroke.Points)
        {
            var (x, y) = mapper.ToPdf(p.X, p.Y);
            pts.Add((x, y, p.Pressure));
        }

        var baseWidth = BaseLineWidth(stroke);
        var maxWidth = stroke.IgnorePressure ? baseWidth : baseWidth * 1.75f;
        var pad = maxWidth / 2f + 2f;

        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        foreach (var (x, y, _) in pts)
        {
            minX = Math.Min(minX, x); minY = Math.Min(minY, y);
            maxX = Math.Max(maxX, x); maxY = Math.Max(maxY, y);
        }
        var rect = new Rectangle(minX - pad, minY - pad, (maxX - minX) + 2 * pad, (maxY - minY) + 2 * pad);

        // InkList standard (letto da Acrobat e dagli altri visualizzatori)
        var coords = new float[pts.Count * 2];
        for (var i = 0; i < pts.Count; i++)
        {
            coords[i * 2] = pts[i].X;
            coords[i * 2 + 1] = pts[i].Y;
        }
        var inkList = new PdfArray();
        inkList.Add(new PdfArray(coords));

        var annot = new PdfInkAnnotation(rect, inkList);
        annot.SetColor(new DeviceRgb(stroke.R, stroke.G, stroke.B));

        var bs = new PdfDictionary();
        bs.Put(PdfName.W, new PdfNumber(baseWidth));
        bs.Put(PdfName.S, new PdfName("S"));
        annot.SetBorderStyle(bs);

        annot.SetFlags(PdfAnnotation.PRINT);
        annot.SetName(new PdfString("spdf-" + Guid.NewGuid().ToString("N")));
        annot.SetDate(new PdfDate().GetPdfObject());
        annot.SetCreationDate(new PdfDate().GetPdfObject());
        if (!string.IsNullOrWhiteSpace(author))
            annot.SetTitle(new PdfString(author, PdfEncodings.UNICODE_BIG));
        annot.Put(SpdfKey, new PdfString(InkCodec.Encode(stroke, mapper)));

        // Aspetto grafico
        var xobj = new PdfFormXObject(rect);
        var canvas = new PdfCanvas(xobj, doc);
        DrawAppearance(canvas, stroke, pts, baseWidth);
        canvas.Release();
        annot.SetNormalAppearance(xobj.GetPdfObject());

        return annot;
    }

    /// <summary>Spessore di riferimento del tratto nel PDF.</summary>
    private static float BaseLineWidth(InkStrokeData s) => s.Kind switch
    {
        PenKind.Highlighter => Math.Max(s.Width, s.Height),
        PenKind.Fountain => (s.Width + s.Height) / 2f,
        _ => Math.Max(0.1f, s.Width),
    };

    private static void DrawAppearance(PdfCanvas canvas, InkStrokeData s, List<(float X, float Y, float P)> pts, float baseWidth)
    {
        var color = new DeviceRgb(s.R, s.G, s.B);
        canvas.SaveState();

        var gs = new PdfExtGState();
        var opacity = s.Alpha / 255f;
        if (s.Kind == PenKind.Highlighter)
        {
            gs.SetBlendMode(PdfExtGState.BM_MULTIPLY);
            opacity = 0.5f;
        }
        if (opacity < 0.999f)
        {
            gs.SetStrokeOpacity(opacity);
            gs.SetFillOpacity(opacity);
        }
        canvas.SetExtGState(gs);

        // matita: il colore è una trama di granelli con piccoli vuoti, come la grafite sulla carta
        Color paint = s.Kind == PenKind.Pencil ? new PatternColor(PencilPattern(canvas.GetDocument(), s)) : color;
        canvas.SetStrokeColor(paint).SetFillColor(paint);
        canvas.SetLineJoinStyle(PdfCanvasConstants.LineJoinStyle.ROUND);
        canvas.SetLineCapStyle(s.Kind == PenKind.Highlighter
            ? PdfCanvasConstants.LineCapStyle.BUTT
            : PdfCanvasConstants.LineCapStyle.ROUND);

        if (pts.Count == 1)
        {
            var r = baseWidth * (s.IgnorePressure ? 1f : InkStrokeData.PressureFactor(pts[0].P)) / 2f;
            canvas.Circle(pts[0].X, pts[0].Y, Math.Max(0.3f, r)).Fill();
            canvas.RestoreState();
            return;
        }

        var variableWidth = !s.IgnorePressure && s.Alpha == 255 && s.Kind != PenKind.Highlighter;
        if (variableWidth)
        {
            // Un segmento per coppia di punti, spessore secondo la pressione (come WPF)
            for (var i = 1; i < pts.Count; i++)
            {
                var p = (pts[i - 1].P + pts[i].P) / 2f;
                canvas.SetLineWidth(Math.Max(0.1f, baseWidth * InkStrokeData.PressureFactor(p)));
                canvas.MoveTo(pts[i - 1].X, pts[i - 1].Y).LineTo(pts[i].X, pts[i].Y).Stroke();
            }
        }
        else
        {
            // Un unico percorso: evita sovrapposizioni più scure nei tratti trasparenti
            var width = baseWidth;
            if (!s.IgnorePressure)
            {
                var avg = pts.Average(p => p.P);
                width = baseWidth * InkStrokeData.PressureFactor(avg);
            }
            canvas.SetLineWidth(Math.Max(0.1f, width));
            canvas.MoveTo(pts[0].X, pts[0].Y);
            for (var i = 1; i < pts.Count; i++)
                canvas.LineTo(pts[i].X, pts[i].Y);
            canvas.Stroke();
        }

        canvas.RestoreState();
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<PdfDocument, Dictionary<uint, PdfPattern.Tiling>> Patterns = new();

    /// <summary>
    /// Trama "matita": celle di 3×3 punti con granelli di 0,5 pt, pieni, semitrasparenti o vuoti
    /// (sempre uguali: seme fisso). Una sola trama per colore e documento.
    /// </summary>
    private static PdfPattern.Tiling PencilPattern(PdfDocument doc, InkStrokeData s)
    {
        var byColor = Patterns.GetOrCreateValue(doc);
        var key = ((uint)s.R << 16) | ((uint)s.G << 8) | s.B;
        if (byColor.TryGetValue(key, out var existing)) return existing;

        const float cell = 3f;
        const float grain = 0.5f;
        var pattern = new PdfPattern.Tiling(cell, cell, cell, cell);
        var c = new PdfPatternCanvas(pattern, doc);
        var rgb = new DeviceRgb(s.R, s.G, s.B);
        var light = new PdfExtGState().SetFillOpacity(0.45f);
        var rnd = new Random(7);
        var n = (int)(cell / grain);
        var full = new List<(float X, float Y)>();
        var half = new List<(float X, float Y)>();
        for (var y = 0; y < n; y++)
        for (var x = 0; x < n; x++)
        {
            var v = rnd.NextDouble();
            if (v < 0.62) full.Add((x * grain, y * grain));
            else if (v < 0.86) half.Add((x * grain, y * grain));
            // il resto resta vuoto: si vede la carta
        }
        c.SetFillColor(rgb);
        foreach (var (x, y) in full) c.Rectangle(x, y, grain, grain);
        c.Fill();
        c.SaveState();
        c.SetExtGState(light);
        foreach (var (x, y) in half) c.Rectangle(x, y, grain, grain);
        c.Fill();
        c.RestoreState();
        c.Release();

        byColor[key] = pattern;
        return pattern;
    }
}
