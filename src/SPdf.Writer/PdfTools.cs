using iText.IO.Font.Constants;
using iText.Kernel.Colors;
using iText.Kernel.Font;
using iText.Kernel.Geom;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Annot;
using iText.Kernel.Pdf.Canvas;
using iText.Kernel.Pdf.Extgstate;
using iText.Kernel.Pdf.Filespec;
using iText.Kernel.Pdf.Navigation;
using iText.Kernel.Pdf.Xobject;
using iText.Layout;
using iText.Layout.Element;
using iText.Layout.Properties;
using SPdf.Core.Documents;

namespace SPdf.Writer;

/// <summary>
/// Strumenti sul documento intero: segnalibri, allegati, intestazioni e filigrana (modifiche al file di lavoro),
/// compressione e protezione (esportazione in un nuovo file).
/// </summary>
public static class PdfTools
{
    /// <summary>Riscrive il file applicando la modifica (stessa cifratura). Il file viene sostituito solo se tutto va bene.</summary>
    public static void Edit(string path, string? password, Action<PdfDocument> edit)
    {
        var tmp = path + ".edit";
        try
        {
            using (var reader = new PdfReader(path, PdfDocumentStore.ReaderProps(password)))
            using (var writer = new PdfWriter(tmp))
            using (var doc = new PdfDocument(reader, writer, PdfDocumentStore.StampProps(path, password, append: false)))
            {
                edit(doc);
            }
            File.Move(tmp, path, true);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }

    // ================================================================== segnalibri

    public static void AddBookmark(PdfDocument doc, string title, int pageIndex, string? parentPath)
    {
        var parent = parentPath == null ? doc.GetOutlines(true) : Find(doc, parentPath) ?? doc.GetOutlines(true);
        var item = parent.AddOutline(title);
        item.AddDestination(PdfExplicitDestination.CreateFit(doc.GetPage(Math.Clamp(pageIndex + 1, 1, doc.GetNumberOfPages()))));
    }

    public static void RenameBookmark(PdfDocument doc, string path, string title) => Find(doc, path)?.SetTitle(title);

    public static void DeleteBookmark(PdfDocument doc, string path) => Find(doc, path)?.RemoveOutline();

    /// <summary>Sposta il segnalibro sulla pagina indicata.</summary>
    public static void RetargetBookmark(PdfDocument doc, string path, int pageIndex)
    {
        var o = Find(doc, path);
        if (o == null) return;
        o.GetContent().Remove(PdfName.A);
        o.AddDestination(PdfExplicitDestination.CreateFit(doc.GetPage(Math.Clamp(pageIndex + 1, 1, doc.GetNumberOfPages()))));
    }

    private static PdfOutline? Find(PdfDocument doc, string path)
    {
        PdfOutline? o = doc.GetOutlines(true);
        foreach (var part in path.Split('/'))
        {
            if (o == null || !int.TryParse(part, out var i)) return null;
            var children = o.GetAllChildren();
            if (i < 0 || i >= children.Count) return null;
            o = children[i];
        }
        return o;
    }

    // ================================================================== allegati

    public static List<AttachmentInfo> ListAttachments(string path, string? password)
    {
        var list = new List<AttachmentInfo>();
        using var reader = new PdfReader(path, PdfDocumentStore.ReaderProps(password));
        using var doc = new PdfDocument(reader);
        var tree = doc.GetCatalog().GetNameTree(PdfName.EmbeddedFiles);
        foreach (var (key, value) in tree.GetNames())
        {
            var dict = value as PdfDictionary ?? (value as PdfIndirectReference)?.GetRefersTo() as PdfDictionary;
            if (dict == null) continue;
            var name = dict.GetAsString(PdfName.UF)?.ToUnicodeString() ?? dict.GetAsString(PdfName.F)?.ToUnicodeString() ?? key.ToUnicodeString();
            long size = 0;
            var stream = dict.GetAsDictionary(PdfName.EF)?.GetAsStream(PdfName.F);
            if (stream != null)
            {
                var p = stream.GetAsDictionary(PdfName.Params);
                size = p?.GetAsNumber(PdfName.Size)?.LongValue() ?? stream.GetLength();
            }
            list.Add(new AttachmentInfo(key.ToUnicodeString(), name, size, dict.GetAsString(PdfName.Desc)?.ToUnicodeString()));
        }
        return list;
    }

    public static byte[]? ReadAttachment(string path, string? password, string key)
    {
        using var reader = new PdfReader(path, PdfDocumentStore.ReaderProps(password));
        using var doc = new PdfDocument(reader);
        var tree = doc.GetCatalog().GetNameTree(PdfName.EmbeddedFiles);
        var obj = tree.GetEntry(key);
        var dict = obj as PdfDictionary ?? (obj as PdfIndirectReference)?.GetRefersTo() as PdfDictionary;
        return dict?.GetAsDictionary(PdfName.EF)?.GetAsStream(PdfName.F)?.GetBytes();
    }

    public static void AddAttachment(PdfDocument doc, string filePath, string? description)
    {
        var name = System.IO.Path.GetFileName(filePath);
        var bytes = File.ReadAllBytes(filePath);
        var spec = PdfFileSpec.CreateEmbeddedFileSpec(doc, bytes, description ?? name, name, null, null, PdfName.Unspecified);
        // chiave unica anche con nomi uguali
        var keys = doc.GetCatalog().GetNameTree(PdfName.EmbeddedFiles).GetNames().Keys.Select(k => k.ToUnicodeString()).ToHashSet();
        var key = name;
        for (var i = 2; keys.Contains(key); i++) key = $"{name} ({i})";
        doc.AddFileAttachment(key, spec);
    }

    public static void RemoveAttachment(PdfDocument doc, string key)
    {
        var tree = doc.GetCatalog().GetNameTree(PdfName.EmbeddedFiles);
        var match = tree.GetKeys().FirstOrDefault(k => k.ToUnicodeString() == key);
        if (match != null) tree.RemoveEntry(match);
    }

    // ================================================================== intestazioni, numeri di pagina, filigrana

    public static void AddHeaderFooter(PdfDocument doc, HeaderFooterOptions o)
    {
        var font = PdfFontFactory.CreateFont(StandardFonts.HELVETICA);
        var bold = PdfFontFactory.CreateFont(StandardFonts.HELVETICA_BOLD);
        var total = doc.GetNumberOfPages();
        var from = Math.Clamp(o.FromPage, 1, total);
        var to = o.ToPage <= 0 ? total : Math.Clamp(o.ToPage, from, total);
        var date = DateTime.Now.ToString("dd/MM/yyyy");
        var color = Rgb(o.Color);

        for (var n = from; n <= to; n++)
        {
            var page = doc.GetPage(n);
            var mapper = new PageMapper(page);
            var rotation = ((page.GetRotation() % 360) + 360) % 360;
            var angle = (float)(rotation * Math.PI / 180);
            var shown = page.GetPageSizeWithRotation();
            float w = shown.GetWidth(), h = shown.GetHeight();

            // segnaposto anche nelle altre lingue dell'interfaccia
            string Fill(string t)
            {
                foreach (var k in new[] { "{pagina}", "{page}", "{página}", "{seite}" }) t = t.Replace(k, n.ToString(), StringComparison.OrdinalIgnoreCase);
                foreach (var k in new[] { "{totale}", "{total}", "{gesamt}" }) t = t.Replace(k, total.ToString(), StringComparison.OrdinalIgnoreCase);
                foreach (var k in new[] { "{data}", "{date}", "{fecha}", "{datum}" }) t = t.Replace(k, date, StringComparison.OrdinalIgnoreCase);
                foreach (var k in new[] { "{file}", "{archivo}", "{fichier}", "{datei}" }) t = t.Replace(k, o.FileName, StringComparison.OrdinalIgnoreCase);
                return t;
            }

            var pdfCanvas = new PdfCanvas(page.NewContentStreamAfter(), page.GetResources(), doc);
            pdfCanvas.SaveState();
            var canvas = new Canvas(pdfCanvas, page.GetMediaBox());
            {
                void Put(string text, float dx, float dy, TextAlignment align, VerticalAlignment valign, PdfFont f,
                    float size, Color c, float extraAngle = 0)
                {
                    if (string.IsNullOrWhiteSpace(text)) return;
                    var (x, y) = mapper.ToPdf(dx, dy);
                    var p = new Paragraph(Fill(text)).SetFont(f).SetFontSize(size).SetFontColor(c).SetMargin(0).SetMultipliedLeading(1);
                    canvas.ShowTextAligned(p, x, y, n, align, valign, angle + extraAngle);
                }

                var m = (float)o.Margin;
                var fs = (float)o.FontSize;
                Put(o.HeaderLeft, m, m, TextAlignment.LEFT, VerticalAlignment.TOP, font, fs, color);
                Put(o.HeaderCenter, w / 2, m, TextAlignment.CENTER, VerticalAlignment.TOP, font, fs, color);
                Put(o.HeaderRight, w - m, m, TextAlignment.RIGHT, VerticalAlignment.TOP, font, fs, color);
                Put(o.FooterLeft, m, h - m, TextAlignment.LEFT, VerticalAlignment.BOTTOM, font, fs, color);
                Put(o.FooterCenter, w / 2, h - m, TextAlignment.CENTER, VerticalAlignment.BOTTOM, font, fs, color);
                Put(o.FooterRight, w - m, h - m, TextAlignment.RIGHT, VerticalAlignment.BOTTOM, font, fs, color);

                if (!string.IsNullOrWhiteSpace(o.Watermark))
                {
                    pdfCanvas.SetExtGState(new PdfExtGState().SetFillOpacity((float)Math.Clamp(o.WatermarkOpacity, 0.03, 1)));
                    // dimensione: la diagonale della pagina, circa
                    var diag = (float)Math.Sqrt(w * w + h * h);
                    var size = Math.Clamp(diag * 0.9f / Math.Max(4, Fill(o.Watermark).Length) * 1.6f, 24, 160);
                    Put(o.Watermark, w / 2, h / 2, TextAlignment.CENTER, VerticalAlignment.MIDDLE, bold, size,
                        Rgb(o.WatermarkColor), (float)Math.Atan2(h, w));
                }
            }
            canvas.Close();
            pdfCanvas.RestoreState();
            pdfCanvas.Release();
        }
    }

    private static DeviceRgb Rgb(uint argb) => new((int)((argb >> 16) & 0xFF), (int)((argb >> 8) & 0xFF), (int)(argb & 0xFF));

    // ================================================================== appiattimento

    /// <summary>
    /// Appiattisce le annotazioni: il loro aspetto diventa contenuto della pagina e l'annotazione sparisce.
    /// Pagine da 1 (null = tutte). Restano link e campi dei moduli. Restituisce quante ne ha appiattite.
    /// </summary>
    public static int Flatten(PdfDocument doc, ISet<int>? pages)
    {
        var count = 0;
        for (var n = 1; n <= doc.GetNumberOfPages(); n++)
        {
            if (pages != null && !pages.Contains(n)) continue;
            var page = doc.GetPage(n);
            var annots = page.GetAnnotations().ToList();
            var toDraw = new List<(PdfFormXObject X, Rectangle Rect)>();
            var toRemove = new List<PdfAnnotation>();
            foreach (var a in annots)
            {
                var subtype = a.GetSubtype();
                if (PdfName.Link.Equals(subtype) || PdfName.Widget.Equals(subtype)) continue;
                toRemove.Add(a);
                if (PdfName.Popup.Equals(subtype)) continue;
                var flags = a.GetFlags();
                if ((flags & (PdfAnnotation.HIDDEN | PdfAnnotation.NO_VIEW)) != 0) continue;
                var stream = AppearanceStream(a);
                var rect = a.GetRectangle()?.ToRectangle();
                if (stream == null || rect == null || rect.GetWidth() <= 0 || rect.GetHeight() <= 0) continue;
                toDraw.Add((new PdfFormXObject(stream), rect));
            }
            if (toRemove.Count == 0) continue;

            if (toDraw.Count > 0)
            {
                // il contenuto esistente viene isolato (q … Q) perché le trasformazioni non si sommino
                // q/Q scritti direttamente: PdfCanvas rifiuterebbe una Q senza la sua q sullo stesso canvas
                page.NewContentStreamBefore().GetOutputStream().WriteBytes(System.Text.Encoding.ASCII.GetBytes("q\n"));
                var after = page.NewContentStreamAfter();
                after.GetOutputStream().WriteBytes(System.Text.Encoding.ASCII.GetBytes("Q\n"));
                var canvas = new PdfCanvas(after, page.GetResources(), doc);
                foreach (var (x, rect) in toDraw)
                {
                    var bbox = x.GetBBox().ToRectangle();
                    var m = x.GetPdfObject().GetAsArray(PdfName.Matrix)?.ToDoubleArray() ?? new double[] { 1, 0, 0, 1, 0, 0 };
                    // riquadro dell'aspetto dopo la sua matrice
                    var pts = new[]
                    {
                        (bbox.GetLeft(), bbox.GetBottom()), (bbox.GetRight(), bbox.GetBottom()),
                        (bbox.GetLeft(), bbox.GetTop()), (bbox.GetRight(), bbox.GetTop()),
                    }.Select(p => (X: m[0] * p.Item1 + m[2] * p.Item2 + m[4], Y: m[1] * p.Item1 + m[3] * p.Item2 + m[5])).ToList();
                    double minX = pts.Min(p => p.X), minY = pts.Min(p => p.Y), maxX = pts.Max(p => p.X), maxY = pts.Max(p => p.Y);
                    if (maxX - minX <= 0 || maxY - minY <= 0) continue;
                    var sx = rect.GetWidth() / (maxX - minX);
                    var sy = rect.GetHeight() / (maxY - minY);
                    canvas.SaveState();
                    canvas.ConcatMatrix(sx, 0, 0, sy, rect.GetX() - minX * sx, rect.GetY() - minY * sy);
                    canvas.AddXObject(x);
                    canvas.RestoreState();
                    count++;
                }
                canvas.Release();
            }
            foreach (var a in toRemove) page.RemoveAnnotation(a);
        }
        return count;
    }

    /// <summary>Aspetto normale dell'annotazione (con gli stati, quello attivo).</summary>
    private static PdfStream? AppearanceStream(PdfAnnotation a)
    {
        var n = a.GetAppearanceDictionary()?.Get(PdfName.N);
        if (n is PdfStream s) return s;
        if (n is PdfDictionary states)
        {
            var state = a.GetPdfObject().GetAsName(PdfName.AS);
            return state != null ? states.GetAsStream(state) : null;
        }
        return null;
    }

    // ================================================================== esportazioni

    /// <summary>
    /// Copia compressa: compressione completa degli oggetti e immagini grandi ricodificate in JPEG dalla funzione
    /// indicata (che riceve l'immagine e restituisce JPEG e nuove dimensioni, oppure null per lasciarla com'è).
    /// </summary>
    public static (int Images, long Before, long After) Compress(string source, string? password, string target,
        Func<byte[], (byte[] Jpeg, int Width, int Height)?> recompress, int minPixels = 250_000)
    {
        var count = 0;
        var props = new WriterProperties().SetFullCompressionMode(true).SetCompressionLevel(CompressionConstants.BEST_COMPRESSION);
        using (var reader = new PdfReader(source, PdfDocumentStore.ReaderProps(password)))
        using (var writer = new PdfWriter(target, props))
        using (var doc = new PdfDocument(reader, writer, PdfDocumentStore.StampProps(source, password, append: false)))
        {
            var n = doc.GetNumberOfPdfObjects();
            for (var i = 1; i < n; i++)
            {
                if (doc.GetPdfObject(i) is not PdfStream stream) continue;
                if (!PdfName.Image.Equals(stream.GetAsName(PdfName.Subtype))) continue;
                if (stream.GetAsBool(PdfName.ImageMask) == true) continue;
                if ((stream.GetAsNumber(PdfName.BitsPerComponent)?.IntValue() ?? 8) != 8) continue;
                var width = stream.GetAsNumber(PdfName.Width)?.IntValue() ?? 0;
                var height = stream.GetAsNumber(PdfName.Height)?.IntValue() ?? 0;
                if (width * height < minPixels) continue;
                var filter = stream.Get(PdfName.Filter)?.ToString() ?? "";
                if (filter.Contains("JPX") || filter.Contains("JBIG2")) continue;
                var cs = stream.Get(PdfName.ColorSpace);
                var csName = cs is PdfName nm ? nm : (cs as PdfArray)?.GetAsName(0);
                if (csName == null || !(csName.Equals(PdfName.DeviceRGB) || csName.Equals(PdfName.DeviceGray) || csName.Equals(PdfName.ICCBased)))
                    continue;
                try
                {
                    var bytes = new PdfImageXObject(stream).GetImageBytes(true);
                    var result = recompress(bytes);
                    if (result is not { } r || r.Jpeg.Length >= stream.GetLength()) continue;
                    stream.SetData(r.Jpeg);
                    stream.SetCompressionLevel(CompressionConstants.NO_COMPRESSION);
                    stream.Put(PdfName.Filter, PdfName.DCTDecode);
                    stream.Remove(PdfName.DecodeParms);
                    stream.Remove(PdfName.Decode);
                    stream.Put(PdfName.Width, new PdfNumber(r.Width));
                    stream.Put(PdfName.Height, new PdfNumber(r.Height));
                    stream.Put(PdfName.ColorSpace, PdfName.DeviceRGB);
                    stream.Put(PdfName.BitsPerComponent, new PdfNumber(8));
                    count++;
                }
                catch
                {
                    // formato non gestito: l'immagine resta com'è
                }
            }
        }
        return (count, new FileInfo(source).Length, new FileInfo(target).Length);
    }

    /// <summary>Copia protetta con password (AES 256) e permessi.</summary>
    public static void Protect(string source, string? password, string target, ProtectionOptions o)
    {
        var perms = 0;
        if (o.AllowPrint) perms |= EncryptionConstants.ALLOW_PRINTING;
        if (o.AllowCopy) perms |= EncryptionConstants.ALLOW_COPY | EncryptionConstants.ALLOW_SCREENREADERS;
        if (o.AllowModify) perms |= EncryptionConstants.ALLOW_MODIFY_CONTENTS | EncryptionConstants.ALLOW_ASSEMBLY;
        if (o.AllowAnnotate) perms |= EncryptionConstants.ALLOW_MODIFY_ANNOTATIONS | EncryptionConstants.ALLOW_FILL_IN;
        var props = new WriterProperties().SetStandardEncryption(
            string.IsNullOrEmpty(o.OpenPassword) ? null : System.Text.Encoding.UTF8.GetBytes(o.OpenPassword),
            System.Text.Encoding.UTF8.GetBytes(o.OwnerPassword),
            perms,
            EncryptionConstants.ENCRYPTION_AES_256);
        using var reader = new PdfReader(source, PdfDocumentStore.ReaderProps(password));
        reader.SetUnethicalReading(true);
        using var writer = new PdfWriter(target, props);
        using var doc = new PdfDocument(reader, writer);
    }

    /// <summary>Copia senza password né restrizioni.</summary>
    public static void RemoveProtection(string source, string? password, string target)
    {
        using var reader = new PdfReader(source, PdfDocumentStore.ReaderProps(password));
        reader.SetUnethicalReading(true);
        using var writer = new PdfWriter(target);
        using var doc = new PdfDocument(reader, writer);
    }

    // ================================================================== unione, testo OCR, ricerca nei commenti

    /// <summary>Unisce più PDF, nell'ordine indicato, in un nuovo file.</summary>
    public static int Merge(IReadOnlyList<(string Path, string? Password)> sources, string target)
    {
        var pages = 0;
        using var writer = new PdfWriter(target, new WriterProperties().SetFullCompressionMode(true));
        using var dest = new PdfDocument(writer);
        foreach (var (path, pwd) in sources)
        {
            using var reader = new PdfReader(path, PdfDocumentStore.ReaderProps(pwd));
            reader.SetUnethicalReading(true);
            using var src = new PdfDocument(reader);
            src.CopyPagesTo(1, src.GetNumberOfPages(), dest);
            pages += src.GetNumberOfPages();
        }
        return pages;
    }

    /// <summary>
    /// Testo invisibile (risultato dell'OCR) sopra le parole della pagina scansionata: la pagina diventa
    /// ricercabile e il testo si può selezionare e copiare. Coordinate di visualizzazione, in punti.
    /// </summary>
    public static void AddTextLayer(PdfDocument doc, int pageNumber, IReadOnlyList<(string Text, double X, double Y, double W, double H)> words)
    {
        if (words.Count == 0) return;
        var page = doc.GetPage(pageNumber);
        var mapper = new PageMapper(page);
        var rotation = ((page.GetRotation() % 360) + 360) % 360;
        var angle = rotation * Math.PI / 180;
        var font = PdfFontFactory.CreateFont(StandardFonts.HELVETICA, iText.IO.Font.PdfEncodings.WINANSI);
        var canvas = new PdfCanvas(page.NewContentStreamAfter(), page.GetResources(), doc);
        canvas.SaveState();
        canvas.BeginText();
        canvas.SetTextRenderingMode(PdfCanvasConstants.TextRenderingMode.INVISIBLE);
        foreach (var (text, x, y, w, h) in words)
        {
            var clean = new string(text.Where(c => c >= 32 && (c < 127 || (c >= 160 && c <= 255) || "€’‘“”–—".Contains(c))).ToArray());
            if (clean.Length == 0 || w <= 0 || h <= 0) continue;
            var size = (float)Math.Max(1, h * 0.85);
            var natural = font.GetWidth(clean, size);
            var scale = natural > 0 ? (float)(w / natural * 100) : 100;
            // linea di base: in basso nel riquadro della parola (coordinate di visualizzazione)
            var (bx, by) = mapper.ToPdf((float)x, (float)(y + h * 0.8));
            var cos = Math.Cos(angle);
            var sin = Math.Sin(angle);
            canvas.SetFontAndSize(font, size);
            canvas.SetHorizontalScaling(Math.Clamp(scale, 10, 400));
            canvas.SetTextMatrix((float)cos, (float)sin, (float)-sin, (float)cos, bx, by);
            try { canvas.ShowText(clean); }
            catch { /* carattere non rappresentabile */ }
        }
        canvas.EndText();
        canvas.RestoreState();
        canvas.Release();
    }

    /// <summary>Pagine (da 0) i cui commenti contengono il testo (note, caselle, scrittura riconosciuta).</summary>
    public static List<(int Page, string Snippet)> SearchAnnotations(string path, string? password, string query)
    {
        var hits = new List<(int, string)>();
        using var reader = new PdfReader(path, PdfDocumentStore.ReaderProps(password));
        reader.SetUnethicalReading(true);
        using var doc = new PdfDocument(reader);
        for (var n = 1; n <= doc.GetNumberOfPages(); n++)
        {
            foreach (var a in doc.GetPage(n).GetAnnotations())
            {
                var c = a.GetContents()?.ToUnicodeString();
                if (string.IsNullOrEmpty(c)) continue;
                var i = c.IndexOf(query, StringComparison.CurrentCultureIgnoreCase);
                if (i < 0) continue;
                var start = Math.Max(0, i - 30);
                hits.Add((n - 1, c.Substring(start, Math.Min(c.Length - start, query.Length + 60)).Replace('\n', ' ')));
                break;
            }
        }
        return hits;
    }
}

