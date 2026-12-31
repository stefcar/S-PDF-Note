using System.Text;
using iText.IO.Font;
using iText.IO.Font.Constants;
using iText.IO.Image;
using iText.Kernel.Colors;
using iText.Kernel.Font;
using iText.Kernel.Geom;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Annot;
using iText.Kernel.Pdf.Canvas;
using iText.Kernel.Pdf.Extgstate;
using iText.Kernel.Pdf.Xobject;
using iText.Layout.Element;
using iText.Layout.Properties;
using SPdf.Core;
using SPdf.Core.Annotations;
using SPdf.Core.Ink;

namespace SPdf.Writer;

/// <summary>
/// Converte le annotazioni di S-PDF (testo evidenziato, note, caselle, forme, timbri) in annotazioni PDF standard
/// con aspetto grafico, più la copia dei dati originali nella chiave privata /SPDFA.
/// </summary>
internal static class AnnotationBuilder
{
    public static readonly PdfName SpdfAnnotKey = new("SPDFA");

    // ------------------------------------------------------------------ lettura

    public static PageAnnotation? Decode(string json, PageMapper mapper)
    {
        var a = PageAnnotation.FromJson(json);
        if (a == null) return null;
        a.Map((x, y) => { var (dx, dy) = mapper.ToDisplay((float)x, (float)y); return (dx, dy); });
        return a;
    }

    // ------------------------------------------------------------------ scrittura

    public static PdfAnnotation? Build(PdfDocument doc, PdfPage page, PageAnnotation a, string? author)
    {
        var mapper = new PageMapper(page);
        var rotation = ((page.GetRotation() % 360) + 360) % 360;

        // copia nello spazio utente PDF, salvata nel file
        var pa = a.Clone();
        pa.Map((x, y) => { var (px, py) = mapper.ToPdf((float)x, (float)y); return (px, py); });

        PdfAnnotation? annot = a switch
        {
            MarkupAnnotation m => BuildMarkup(doc, m, mapper),
            NoteAnnotation n => BuildNote(doc, n, (NoteAnnotation)pa, rotation),
            TextBoxAnnotation t => BuildTextBox(doc, t, (TextBoxAnnotation)pa, mapper, rotation),
            ShapeAnnotation s => BuildShape(doc, (ShapeAnnotation)pa),
            StampAnnotation st => BuildStamp(doc, st, mapper, rotation),
            MeasureAnnotation me => BuildMeasure(doc, me, (MeasureAnnotation)pa, rotation),
            _ => null,
        };
        if (annot == null) return null;

        annot.SetFlags(a.Locked ? PdfAnnotation.PRINT | PdfAnnotation.LOCKED : PdfAnnotation.PRINT);
        annot.SetName(new PdfString("spdf-" + a.Id));
        annot.SetDate(new PdfDate().GetPdfObject());
        var who = a.Author ?? author;
        if (!string.IsNullOrWhiteSpace(who))
            annot.SetTitle(new PdfString(who, PdfEncodings.UNICODE_BIG));
        annot.Put(SpdfAnnotKey, new PdfString(pa.ToJson(), PdfEncodings.UNICODE_BIG));
        return annot;
    }

    private static DeviceRgb Rgb(uint argb) => new((int)((argb >> 16) & 0xFF), (int)((argb >> 8) & 0xFF), (int)(argb & 0xFF));
    private static float Alpha(uint argb) => ((argb >> 24) & 0xFF) / 255f;
    private static float[] RgbArray(uint argb) => new[] { ((argb >> 16) & 0xFF) / 255f, ((argb >> 8) & 0xFF) / 255f, (argb & 0xFF) / 255f };

    private static Rectangle ToRect(PageRect r) => new((float)r.X, (float)r.Y, (float)r.Width, (float)r.Height);

    // ------------------------------------------------------------------ testo evidenziato

    private static PdfAnnotation? BuildMarkup(PdfDocument doc, MarkupAnnotation m, PageMapper mapper)
    {
        if (m.Rects.Count == 0) return null;
        var quads = new List<float>();
        var corners = new List<(float X, float Y)[]>();
        foreach (var r in m.Rects)
        {
            // angoli nella visualizzazione: alto-sx, alto-dx, basso-sx, basso-dx
            var tl = mapper.ToPdf((float)r.X, (float)r.Y);
            var tr = mapper.ToPdf((float)(r.X + r.Width), (float)r.Y);
            var bl = mapper.ToPdf((float)r.X, (float)(r.Y + r.Height));
            var br = mapper.ToPdf((float)(r.X + r.Width), (float)(r.Y + r.Height));
            quads.AddRange(new[] { tl.X, tl.Y, tr.X, tr.Y, bl.X, bl.Y, br.X, br.Y });
            corners.Add(new[] { tl, tr, bl, br });
        }

        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        for (var i = 0; i < quads.Count; i += 2)
        {
            minX = Math.Min(minX, quads[i]); maxX = Math.Max(maxX, quads[i]);
            minY = Math.Min(minY, quads[i + 1]); maxY = Math.Max(maxY, quads[i + 1]);
        }
        var rect = new Rectangle(minX - 2, minY - 2, maxX - minX + 4, maxY - minY + 4);

        var subtype = m.Type switch
        {
            MarkupType.Underline => PdfName.Underline,
            MarkupType.StrikeOut => PdfName.StrikeOut,
            _ => PdfName.Highlight,
        };
        var annot = new PdfTextMarkupAnnotation(rect, subtype, quads.ToArray());
        annot.SetColor(Rgb(m.Color));
        if (!string.IsNullOrEmpty(m.Text))
            annot.SetContents(new PdfString(m.Text, PdfEncodings.UNICODE_BIG));

        var xobj = new PdfFormXObject(rect);
        var canvas = new PdfCanvas(xobj, doc);
        canvas.SaveState();
        var color = Rgb(m.Color);
        if (m.Type == MarkupType.Highlight)
        {
            var gs = new PdfExtGState().SetBlendMode(PdfExtGState.BM_MULTIPLY).SetFillOpacity(0.45f);
            canvas.SetExtGState(gs).SetFillColor(color);
            foreach (var c in corners)
            {
                canvas.MoveTo(c[0].X, c[0].Y).LineTo(c[1].X, c[1].Y).LineTo(c[3].X, c[3].Y).LineTo(c[2].X, c[2].Y).ClosePath();
            }
            canvas.Fill();
        }
        else
        {
            canvas.SetStrokeColor(color);
            foreach (var c in corners)
            {
                // altezza della riga = distanza tra lato alto e lato basso
                var hx = c[2].X - c[0].X; var hy = c[2].Y - c[0].Y;
                var height = (float)Math.Sqrt(hx * hx + hy * hy);
                var t = m.Type == MarkupType.Underline ? 0.92f : 0.55f;
                var x1 = c[0].X + hx * t; var y1 = c[0].Y + hy * t;
                var x2 = c[1].X + hx * t; var y2 = c[1].Y + hy * t;
                canvas.SetLineWidth(Math.Max(0.6f, height * 0.07f));
                canvas.MoveTo(x1, y1).LineTo(x2, y2).Stroke();
            }
        }
        canvas.RestoreState();
        canvas.Release();
        annot.SetNormalAppearance(xobj.GetPdfObject());
        return annot;
    }

    // ------------------------------------------------------------------ aspetto "diritto" sulle pagine ruotate

    /// <summary>
    /// Crea un aspetto disegnato in coordinate locali (0..w, 0..h, origine in basso a sinistra) che resta diritto
    /// anche sulle pagine ruotate: la /Matrix ruota il contenuto in senso opposto alla rotazione della pagina.
    /// </summary>
    private static PdfFormXObject UprightAppearance(PdfDocument doc, double displayWidth, double displayHeight, int rotation,
        Action<PdfCanvas, float, float> draw)
    {
        var w = (float)displayWidth;
        var h = (float)displayHeight;
        var xobj = new PdfFormXObject(new Rectangle(0, 0, w, h));
        float[] matrix = rotation switch
        {
            90 => new[] { 0f, 1f, -1f, 0f, 0f, 0f },
            180 => new[] { -1f, 0f, 0f, -1f, 0f, 0f },
            270 => new[] { 0f, -1f, 1f, 0f, 0f, 0f },
            _ => new[] { 1f, 0f, 0f, 1f, 0f, 0f },
        };
        xobj.GetPdfObject().Put(PdfName.Matrix, new PdfArray(matrix));
        var canvas = new PdfCanvas(xobj, doc);
        draw(canvas, w, h);
        canvas.Release();
        return xobj;
    }

    // ------------------------------------------------------------------ note

    private static PdfAnnotation BuildNote(PdfDocument doc, NoteAnnotation n, NoteAnnotation pn, int rotation)
    {
        var size = (float)NoteAnnotation.IconSize;
        var rect = new Rectangle((float)pn.X, (float)pn.Y, size, size);
        var annot = new PdfTextAnnotation(rect);
        annot.SetIconName(PdfName.Note);
        annot.SetOpen(false);
        annot.SetColor(Rgb(n.Color));
        annot.SetContents(new PdfString(n.Text ?? "", PdfEncodings.UNICODE_BIG));

        var xobj = UprightAppearance(doc, size, size, rotation, (c, w, h) =>
        {
            c.SaveState();
            c.SetFillColor(Rgb(n.Color)).SetStrokeColor(new DeviceRgb(120, 100, 30)).SetLineWidth(0.8f);
            c.RoundRectangle(1.5, 1.5, w - 3, h - 3, 3).FillStroke();
            c.SetStrokeColor(new DeviceRgb(90, 80, 40)).SetLineWidth(1.2f);
            for (var i = 0; i < 3; i++)
            {
                var y = h - 8 - i * 4.5f;
                c.MoveTo(6, y).LineTo(i == 2 ? w - 11 : w - 6, y);
            }
            c.Stroke();
            c.RestoreState();
        });
        annot.SetNormalAppearance(xobj.GetPdfObject());
        return annot;
    }

    // ------------------------------------------------------------------ caselle di testo

    private static PdfAnnotation BuildTextBox(PdfDocument doc, TextBoxAnnotation t, TextBoxAnnotation pt, PageMapper mapper, int rotation)
    {
        var rect = t.IsRotated ? RotatedBoundsToPdf(t, mapper) : ToRect(pt.Rect);
        var font = PdfFontFactory.CreateFont(t.Bold ? StandardFonts.HELVETICA_BOLD : StandardFonts.HELVETICA);
        var color = RgbArray(t.Color);
        var da = string.Format(System.Globalization.CultureInfo.InvariantCulture,
            "/Helv {0:0.##} Tf {1:0.###} {2:0.###} {3:0.###} rg", t.FontSize, color[0], color[1], color[2]);
        var annot = new PdfFreeTextAnnotation(rect, new PdfString(t.Text ?? "", PdfEncodings.UNICODE_BIG));
        annot.SetDefaultAppearance(new PdfString(da));

        var fw = (float)t.Rect.Width;
        var fh = (float)t.Rect.Height;
        var outer = t.Bounds;
        var xobj = UprightAppearance(doc, outer.Width, outer.Height, rotation, (c, ow, oh) =>
        {
            c.SaveState();
            if (t.IsRotated) TurnAroundCenter(c, ow, oh, fw, fh, t.Rotation);
            var w = fw;
            var h = fh;
            if (t.Fill != 0 || t.Border)
            {
                c.SaveState();
                if (t.Fill != 0)
                {
                    var a = Alpha(t.Fill);
                    if (a < 0.999f) c.SetExtGState(new PdfExtGState().SetFillOpacity(a));
                    c.SetFillColor(Rgb(t.Fill));
                }
                if (t.Border) c.SetStrokeColor(Rgb(t.Color)).SetLineWidth(1f);
                c.Rectangle(0.5, 0.5, w - 1, h - 1);
                if (t.Fill != 0 && t.Border) c.FillStroke();
                else if (t.Fill != 0) c.Fill();
                else c.Stroke();
                c.RestoreState();
            }

            var layout = new iText.Layout.Canvas(c, new Rectangle(4, 2, Math.Max(1, w - 8), Math.Max(1, h - 4)));
            var p = new Paragraph(t.Text ?? "")
                .SetFont(font)
                .SetFontSize((float)t.FontSize)
                .SetFontColor(Rgb(t.Color))
                .SetMultipliedLeading(1.15f)
                .SetMargin(0);
            layout.Add(p);
            layout.Close();
            c.RestoreState();
        });
        annot.SetNormalAppearance(xobj.GetPdfObject());
        return annot;
    }

    // ------------------------------------------------------------------ forme

    private static PdfAnnotation BuildShape(PdfDocument doc, ShapeAnnotation ps)
    {
        if (ps.Type is ShapeType.Cloud or ShapeType.Dimension or ShapeType.Callout or ShapeType.Marker)
            return BuildConstruction(doc, ps);
        var width = (float)Math.Max(0.3, ps.StrokeWidth);
        var x1 = (float)ps.X1; var y1 = (float)ps.Y1; var x2 = (float)ps.X2; var y2 = (float)ps.Y2;
        var pad = ps.IsLinear ? Math.Max(width * 5, 8) : width;
        var minX = Math.Min(x1, x2) - pad; var minY = Math.Min(y1, y2) - pad;
        var rect = new Rectangle(minX, minY, Math.Abs(x2 - x1) + 2 * pad, Math.Abs(y2 - y1) + 2 * pad);
        var color = Rgb(ps.Color);

        PdfAnnotation annot;
        switch (ps.Type)
        {
            case ShapeType.Rectangle:
            {
                var sq = new PdfSquareAnnotation(rect);
                if (ps.Fill != 0) sq.SetInteriorColor(RgbArray(ps.Fill));
                annot = sq;
                break;
            }
            case ShapeType.Ellipse:
            {
                var ci = new PdfCircleAnnotation(rect);
                if (ps.Fill != 0) ci.SetInteriorColor(RgbArray(ps.Fill));
                annot = ci;
                break;
            }
            default:
            {
                var line = new PdfLineAnnotation(rect, new[] { x1, y1, x2, y2 });
                if (ps.Type == ShapeType.Arrow)
                    line.SetLineEndingStyles(new PdfArray(new List<PdfObject> { PdfName.None, PdfName.OpenArrow }));
                annot = line;
                break;
            }
        }
        annot.SetColor(color);
        var bs = new PdfDictionary();
        bs.Put(PdfName.W, new PdfNumber(width));
        bs.Put(PdfName.S, new PdfName("S"));
        annot.Put(PdfName.BS, bs);

        var xobj = new PdfFormXObject(rect);
        var c = new PdfCanvas(xobj, doc);
        c.SaveState();
        c.SetStrokeColor(color).SetLineWidth(width)
            .SetLineCapStyle(PdfCanvasConstants.LineCapStyle.ROUND)
            .SetLineJoinStyle(PdfCanvasConstants.LineJoinStyle.ROUND);

        var l = Math.Min(x1, x2); var b = Math.Min(y1, y2);
        var w = Math.Abs(x2 - x1); var h = Math.Abs(y2 - y1);
        if (!ps.IsLinear && ps.Fill != 0)
        {
            var a = Alpha(ps.Fill);
            if (a < 0.999f) c.SetExtGState(new PdfExtGState().SetFillOpacity(a));
            c.SetFillColor(Rgb(ps.Fill));
        }

        switch (ps.Type)
        {
            case ShapeType.Rectangle:
                c.Rectangle(l, b, w, h);
                if (ps.Fill != 0) c.FillStroke(); else c.Stroke();
                break;
            case ShapeType.Ellipse:
                c.Ellipse(l, b, l + w, b + h);
                if (ps.Fill != 0) c.FillStroke(); else c.Stroke();
                break;
            default:
                c.MoveTo(x1, y1).LineTo(x2, y2).Stroke();
                if (ps.Type == ShapeType.Arrow)
                {
                    var angle = Math.Atan2(y2 - y1, x2 - x1);
                    var len = Math.Max(8, width * 4);
                    var spread = 28 * Math.PI / 180;
                    c.MoveTo(x2 - len * Math.Cos(angle - spread), y2 - len * Math.Sin(angle - spread))
                        .LineTo(x2, y2)
                        .LineTo(x2 - len * Math.Cos(angle + spread), y2 - len * Math.Sin(angle + spread))
                        .Stroke();
                }
                break;
        }
        c.RestoreState();
        c.Release();
        annot.SetNormalAppearance(xobj.GetPdfObject());
        return annot;
    }

    // ------------------------------------------------------------------ timbri e firme

    /// <summary>Riquadro occupato da un oggetto ruotato, nello spazio utente PDF.</summary>
    private static Rectangle RotatedBoundsToPdf(RotatableAnnotation a, PageMapper mapper)
    {
        var b = a.Bounds;
        var corners = new[]
        {
            mapper.ToPdf((float)b.X, (float)b.Y),
            mapper.ToPdf((float)(b.X + b.Width), (float)b.Y),
            mapper.ToPdf((float)b.X, (float)(b.Y + b.Height)),
            mapper.ToPdf((float)(b.X + b.Width), (float)(b.Y + b.Height)),
        };
        var minX = corners.Min(c => c.X); var minY = corners.Min(c => c.Y);
        return new Rectangle(minX, minY, corners.Max(c => c.X) - minX, corners.Max(c => c.Y) - minY);
    }

    /// <summary>Porta l'origine all'angolo del riquadro non ruotato (fw×fh) centrato nell'aspetto (w×h) e ruotato.</summary>
    private static void TurnAroundCenter(PdfCanvas c, float w, float h, float fw, float fh, double rotation)
    {
        // rotazione oraria sulla pagina = negativa con l'asse y verso l'alto
        var rad = -rotation * Math.PI / 180;
        var cos = Math.Cos(rad);
        var sin = Math.Sin(rad);
        c.ConcatMatrix(1, 0, 0, 1, w / 2, h / 2);
        c.ConcatMatrix(cos, sin, -sin, cos, 0, 0);
        c.ConcatMatrix(1, 0, 0, 1, -fw / 2, -fh / 2);
    }

    private static PdfAnnotation BuildStamp(PdfDocument doc, StampAnnotation s, PageMapper mapper, int pageRotation)
    {
        var b = s.Bounds;
        var rect = RotatedBoundsToPdf(s, mapper);

        var annot = new PdfStampAnnotation(rect);
        annot.SetStampName(new PdfName(s.Kind == StampKind.Signature ? "SPDF_Firma"
            : s.Kind == StampKind.Image ? "SPDF_Immagine" : "SPDF_Timbro"));
        var contents = new StringBuilder(s.Title);
        if (!string.IsNullOrEmpty(s.Subtitle)) contents.Append(" — ").Append(s.Subtitle);
        if (contents.Length > 0) annot.SetContents(new PdfString(contents.ToString(), PdfEncodings.UNICODE_BIG));
        annot.SetColor(Rgb(s.Color));

        var fw = (float)s.Rect.Width;
        var fh = (float)s.Rect.Height;
        var xobj = UprightAppearance(doc, b.Width, b.Height, pageRotation, (c, w, h) =>
        {
            c.SaveState();
            TurnAroundCenter(c, w, h, fw, fh, s.Rotation);
            switch (s.Kind)
            {
                case StampKind.Image when !string.IsNullOrEmpty(s.ImageBase64):
                    var img = ImageDataFactory.Create(Convert.FromBase64String(s.ImageBase64));
                    c.AddImageFittedIntoRectangle(img, new Rectangle(0, 0, fw, fh), false);
                    break;
                case StampKind.Signature when s.Strokes != null:
                    DrawSignature(c, s.Strokes, fw, fh);
                    break;
                default:
                    DrawTextStamp(c, s, fw, fh);
                    break;
            }
            c.RestoreState();
        });
        annot.SetNormalAppearance(xobj.GetPdfObject());
        return annot;
    }

    // ------------------------------------------------------------------ annotazioni da cantiere

    private static PdfAnnotation BuildConstruction(PdfDocument doc, ShapeAnnotation ps)
    {
        var width = (float)Math.Max(0.3, ps.StrokeWidth);
        double x1 = ps.X1, y1 = ps.Y1, x2 = ps.X2, y2 = ps.Y2;
        var color = Rgb(ps.Color);
        var b = ps.Bounds; // calcolato sulle coordinate PDF (y verso l'alto): riquadro simmetrico
        var rect = new Rectangle((float)b.X, (float)b.Y, (float)b.Width, (float)b.Height);
        var font = PdfFontFactory.CreateFont(StandardFonts.HELVETICA);
        var bold = PdfFontFactory.CreateFont(StandardFonts.HELVETICA_BOLD);

        PdfAnnotation annot;
        switch (ps.Type)
        {
            case ShapeType.Cloud:
            {
                var sq = new PdfSquareAnnotation(rect);
                var be = new PdfDictionary();
                be.Put(PdfName.S, PdfName.C);
                be.Put(PdfName.I, new PdfNumber(1));
                sq.GetPdfObject().Put(PdfName.BE, be);
                if (ps.Fill != 0) sq.SetInteriorColor(RgbArray(ps.Fill));
                annot = sq;
                break;
            }
            case ShapeType.Marker:
                annot = new PdfCircleAnnotation(rect);
                break;
            default:
                annot = new PdfLineAnnotation(rect, new[] { (float)x1, (float)y1, (float)x2, (float)y2 });
                break;
        }
        annot.SetColor(color);
        var contents = ps.Type switch
        {
            ShapeType.Dimension => ps.DimensionLabel,
            ShapeType.Callout or ShapeType.Marker => ps.Text ?? "",
            _ => L.T("Nuvola di revisione"),
        };
        annot.SetContents(new PdfString(contents, PdfEncodings.UNICODE_BIG));
        var bs = new PdfDictionary();
        bs.Put(PdfName.W, new PdfNumber(width));
        annot.GetPdfObject().Put(PdfName.BS, bs);

        var xobj = new PdfFormXObject(rect);
        var c = new PdfCanvas(xobj, doc);
        c.SaveState();
        c.SetStrokeColor(color).SetFillColor(color).SetLineWidth(width)
            .SetLineCapStyle(PdfCanvasConstants.LineCapStyle.ROUND).SetLineJoinStyle(PdfCanvasConstants.LineJoinStyle.ROUND);

        void Arrow(double tx, double ty, double fx, double fy)
        {
            var angle = Math.Atan2(ty - fy, tx - fx);
            var len = Math.Max(7, width * 4);
            var spread = 22 * Math.PI / 180;
            c.MoveTo(tx - len * Math.Cos(angle - spread), ty - len * Math.Sin(angle - spread))
                .LineTo(tx, ty)
                .LineTo(tx - len * Math.Cos(angle + spread), ty - len * Math.Sin(angle + spread))
                .ClosePathFillStroke();
        }

        switch (ps.Type)
        {
            case ShapeType.Cloud:
            {
                double l = Math.Min(x1, x2), r = Math.Max(x1, x2), bot = Math.Min(y1, y2), top = Math.Max(y1, y2);
                double cx = (l + r) / 2, cy = (bot + top) / 2;
                var corners = new[] { (l, top), (r, top), (r, bot), (l, bot) };
                var size = Math.Max(10, width * 5);
                var first = true;
                for (var e = 0; e < 4; e++)
                {
                    var (ax, ay) = corners[e];
                    var (bx, by) = corners[(e + 1) % 4];
                    var len = Math.Sqrt((bx - ax) * (bx - ax) + (by - ay) * (by - ay));
                    var n = Math.Max(1, (int)Math.Round(len / size));
                    double dx = (bx - ax) / n, dy = (by - ay) / n;
                    var dl = Math.Sqrt(dx * dx + dy * dy);
                    double nx = dy / dl, ny = -dx / dl;
                    double mx = (ax + bx) / 2, my = (ay + by) / 2;
                    if ((mx + nx - cx) * (mx + nx - cx) + (my + ny - cy) * (my + ny - cy) < (mx - cx) * (mx - cx) + (my - cy) * (my - cy)) { nx = -nx; ny = -ny; }
                    var bulge = dl * 0.6;
                    for (var i = 0; i < n; i++)
                    {
                        double px = ax + dx * i, py = ay + dy * i, qx = ax + dx * (i + 1), qy = ay + dy * (i + 1);
                        if (first) { c.MoveTo(px, py); first = false; }
                        c.CurveTo(px + nx * bulge, py + ny * bulge, qx + nx * bulge, qy + ny * bulge, qx, qy);
                    }
                }
                c.ClosePath();
                if (ps.Fill != 0)
                {
                    var a = Alpha(ps.Fill);
                    if (a < 0.999f) c.SetExtGState(new PdfExtGState().SetFillOpacity(a));
                    c.SetFillColor(Rgb(ps.Fill));
                    c.FillStroke();
                }
                else c.Stroke();
                break;
            }
            case ShapeType.Dimension:
            {
                c.MoveTo(x1, y1).LineTo(x2, y2).Stroke();
                Arrow(x1, y1, x2, y2);
                Arrow(x2, y2, x1, y1);
                double vx = x2 - x1, vy = y2 - y1;
                var vl = Math.Sqrt(vx * vx + vy * vy);
                if (vl < 1) break;
                double nx = -vy / vl, ny = vx / vl, t = Math.Max(5, width * 3);
                c.MoveTo(x1 - nx * t, y1 - ny * t).LineTo(x1 + nx * t, y1 + ny * t).Stroke();
                c.MoveTo(x2 - nx * t, y2 - ny * t).LineTo(x2 + nx * t, y2 + ny * t).Stroke();
                var angle = Math.Atan2(vy, vx);
                if (angle > Math.PI / 2) angle -= Math.PI;
                if (angle < -Math.PI / 2) angle += Math.PI;
                var label = ps.DimensionLabel;
                var fs = (float)Math.Max(7, width * 3 + 6);
                var tw = bold.GetWidth(label, fs);
                c.SaveState();
                c.ConcatMatrix(Math.Cos(angle), Math.Sin(angle), -Math.Sin(angle), Math.Cos(angle), (x1 + x2) / 2, (y1 + y2) / 2);
                c.SetFillColor(ColorConstants.WHITE).Rectangle(-tw / 2 - 2, 2, tw + 4, fs + 1).Fill();
                c.BeginText().SetFontAndSize(bold, fs).SetFillColor(color).MoveText(-tw / 2, 3 + fs * 0.2).ShowText(label).EndText();
                c.RestoreState();
                break;
            }
            case ShapeType.Callout:
            {
                var box = ps.CalloutBox;
                double sx = x2 >= x1 ? box.X : box.X + box.Width, sy = box.Y + box.Height / 2;
                c.MoveTo(sx, sy).LineTo(x1, y1).Stroke();
                Arrow(x1, y1, sx, sy);
                c.SetFillColor(ColorConstants.WHITE).Rectangle(box.X, box.Y, box.Width, box.Height).FillStroke();
                var fs = (float)Math.Max(8, width * 4 + 6);
                var lines = (ps.Text ?? "").Split('\n');
                var yLine = box.Y + box.Height - 4 - fs;
                c.BeginText().SetFontAndSize(font, fs).SetFillColor(color);
                c.MoveText(box.X + 4, yLine + fs * 0.2);
                foreach (var line in lines)
                {
                    c.ShowText(line.TrimEnd('\r'));
                    c.MoveText(0, -fs * 1.3);
                }
                c.EndText();
                break;
            }
            case ShapeType.Marker:
            {
                var radius = ps.MarkerRadius;
                c.SetFillColor(ps.Fill != 0 ? Rgb(ps.Fill) : ColorConstants.WHITE).Circle(x1, y1, radius).FillStroke();
                var label = ps.Text ?? "";
                var fs = (float)(radius * 1.1);
                var tw = bold.GetWidth(label, fs);
                c.BeginText().SetFontAndSize(bold, fs).SetFillColor(color).MoveText(x1 - tw / 2, y1 - fs * 0.35).ShowText(label).EndText();
                break;
            }
        }
        c.RestoreState();
        c.Release();
        annot.SetNormalAppearance(xobj.GetPdfObject());
        return annot;
    }

    // ------------------------------------------------------------------ misure

    private static PdfAnnotation BuildMeasure(PdfDocument doc, MeasureAnnotation m, MeasureAnnotation pm, int rotation)
    {
        var pts = pm.Points;
        var area = m.Mode == SPdf.Core.Settings.MeasureMode.Area && pts.Count > 2;
        var minX = (float)pts.Min(p => p.X); var minY = (float)pts.Min(p => p.Y);
        var maxX = (float)pts.Max(p => p.X); var maxY = (float)pts.Max(p => p.Y);
        var label = m.Label;
        var font = PdfFontFactory.CreateFont(StandardFonts.HELVETICA_BOLD);
        const float fs = 9f;
        var textW = font.GetWidth(label, fs) + 8;
        // centro dell'etichetta nello spazio PDF
        var anchor = pm.LabelAnchor;
        float ax = (float)anchor.X, ay = (float)anchor.Y;
        var pad = textW / 2 + 12;
        var rect = new Rectangle(Math.Min(minX, ax - pad), Math.Min(minY, ay - pad), 0, 0);
        rect.SetWidth(Math.Max(maxX, ax + pad) - rect.GetX());
        rect.SetHeight(Math.Max(maxY, ay + pad) - rect.GetY());

        var vertices = new float[pts.Count * 2];
        for (var i = 0; i < pts.Count; i++) { vertices[2 * i] = (float)pts[i].X; vertices[2 * i + 1] = (float)pts[i].Y; }
        PdfAnnotation annot = area
            ? PdfPolyGeomAnnotation.CreatePolygon(rect, vertices)
            : PdfPolyGeomAnnotation.CreatePolyLine(rect, vertices);
        annot.SetColor(Rgb(m.Color));
        annot.SetContents(new PdfString(label, PdfEncodings.UNICODE_BIG));
        var bs = new PdfDictionary();
        bs.Put(PdfName.W, new PdfNumber((float)m.StrokeWidth));
        annot.GetPdfObject().Put(PdfName.BS, bs);

        var xobj = new PdfFormXObject(rect);
        var c = new PdfCanvas(xobj, doc);
        c.SaveState();
        var color = Rgb(m.Color);
        if (area)
        {
            c.SetExtGState(new PdfExtGState().SetFillOpacity(0.15f));
            c.SetFillColor(color);
            c.MoveTo(pts[0].X, pts[0].Y);
            for (var i = 1; i < pts.Count; i++) c.LineTo(pts[i].X, pts[i].Y);
            c.ClosePath().Fill();
            c.SetExtGState(new PdfExtGState().SetFillOpacity(1f));
        }
        c.SetStrokeColor(color).SetLineWidth((float)m.StrokeWidth).SetLineJoinStyle(PdfCanvasConstants.LineJoinStyle.ROUND);
        c.MoveTo(pts[0].X, pts[0].Y);
        for (var i = 1; i < pts.Count; i++) c.LineTo(pts[i].X, pts[i].Y);
        if (area) c.ClosePath();
        c.Stroke();
        // estremi: piccoli trattini perpendicolari per la distanza, punti per le spezzate
        c.SetFillColor(color);
        foreach (var p in pts) c.Circle(p.X, p.Y, 1.6f).Fill();

        // etichetta su fondo bianco, diritta come appare sulla pagina
        var angle = rotation * Math.PI / 180;
        c.SaveState();
        c.ConcatMatrix(Math.Cos(angle), Math.Sin(angle), -Math.Sin(angle), Math.Cos(angle), ax, ay);
        c.SetFillColor(ColorConstants.WHITE).SetStrokeColor(color).SetLineWidth(0.6f);
        c.RoundRectangle(-textW / 2, -7, textW, 14, 3).FillStroke();
        c.BeginText().SetFontAndSize(font, fs).SetFillColor(color)
            .MoveText(-textW / 2 + 4, -3.2f).ShowText(label).EndText();
        c.RestoreState();
        c.RestoreState();
        c.Release();
        annot.SetNormalAppearance(xobj.GetPdfObject());
        return annot;
    }

    private static void DrawTextStamp(PdfCanvas c, StampAnnotation s, float w, float h)
    {
        var color = Rgb(s.Color);
        var bold = PdfFontFactory.CreateFont(StandardFonts.HELVETICA_BOLD);
        var regular = PdfFontFactory.CreateFont(StandardFonts.HELVETICA);
        var hasSub = !string.IsNullOrEmpty(s.Subtitle);

        c.SaveState();
        c.SetExtGState(new PdfExtGState().SetStrokeOpacity(0.9f).SetFillOpacity(0.9f));
        c.SetStrokeColor(color).SetLineWidth(2.2f);
        c.RoundRectangle(1.5, 1.5, w - 3, h - 3, Math.Min(8, h / 4)).Stroke();

        var titleArea = hasSub ? h * 0.58f : h;
        var unit = bold.GetWidth(s.Title, 1);
        var size = Math.Min(titleArea * 0.55f, unit > 0 ? (w - 14) / unit : 20);
        size = Math.Max(5, size);
        var titleW = bold.GetWidth(s.Title, size);
        var titleY = hasSub ? h - titleArea / 2 - size * 0.35f + 1 : h / 2 - size * 0.35f;

        c.SetFillColor(color);
        c.BeginText().SetFontAndSize(bold, size).MoveText((w - titleW) / 2, titleY).ShowText(s.Title).EndText();

        if (hasSub)
        {
            var sub = s.Subtitle!;
            var subUnit = regular.GetWidth(sub, 1);
            var subSize = Math.Min(h * 0.2f, subUnit > 0 ? (w - 14) / subUnit : 8);
            subSize = Math.Max(4, subSize);
            var subW = regular.GetWidth(sub, subSize);
            c.BeginText().SetFontAndSize(regular, subSize).MoveText((w - subW) / 2, h * 0.16f).ShowText(sub).EndText();
        }
        c.RestoreState();
    }

    private static void DrawSignature(PdfCanvas c, List<InkStrokeData> strokes, float w, float h)
    {
        c.SaveState();
        c.SetLineCapStyle(PdfCanvasConstants.LineCapStyle.ROUND).SetLineJoinStyle(PdfCanvasConstants.LineJoinStyle.ROUND);
        foreach (var s in strokes)
        {
            if (s.Points.Count == 0) continue;
            c.SetStrokeColor(new DeviceRgb(s.R, s.G, s.B)).SetFillColor(new DeviceRgb(s.R, s.G, s.B));
            var baseWidth = Math.Max(0.2f, s.Width * w);
            if (s.Points.Count == 1)
            {
                var p = s.Points[0];
                c.Circle(p.X * w, (1 - p.Y) * h, baseWidth / 2).Fill();
                continue;
            }
            for (var i = 1; i < s.Points.Count; i++)
            {
                var a = s.Points[i - 1];
                var b = s.Points[i];
                var f = s.IgnorePressure ? 1f : InkStrokeData.PressureFactor((a.Pressure + b.Pressure) / 2);
                c.SetLineWidth(baseWidth * f);
                c.MoveTo(a.X * w, (1 - a.Y) * h).LineTo(b.X * w, (1 - b.Y) * h).Stroke();
            }
        }
        c.RestoreState();
    }
}
