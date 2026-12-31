using System.Text;
using iText.Kernel.Exceptions;
using iText.Kernel.Geom;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Annot;
using SPdf.Core;
using SPdf.Core.Annotations;
using SPdf.Core.Documents;
using SPdf.Core.Ink;

namespace SPdf.Writer;

/// <summary>Lettura e scrittura del PDF con iText Core.</summary>
public sealed class PdfDocumentStore : IPdfDocumentStore
{
    private const string TemplateInfoKey = "SPDF_Template";
    private static readonly PdfName SpdfKey = InkAnnotationBuilder.SpdfKey;
    private static readonly PdfName SpdfAnnotKey = AnnotationBuilder.SpdfAnnotKey;

    // ------------------------------------------------------------------ apertura

    public WorkingCopyResult PrepareWorkingCopy(string sourcePath, string workingPath, string? password)
    {
        var result = new WorkingCopyResult();
        var hasSpdf = false;

        try
        {
            using var reader = new PdfReader(sourcePath, ReaderProps(password));
            using var doc = new PdfDocument(reader);

            result.HasSignatures = HasSignatures(doc);
            result.Template = NewDocumentOptions.TryParse(doc.GetDocumentInfo().GetMoreInfo(TemplateInfoKey));

            if (!reader.IsOpenedWithFullPermission())
            {
                result.ReadOnly = true;
                result.ReadOnlyReason = L.T("Il documento è protetto contro la modifica: puoi leggerlo ma non annotarlo.");
            }

            for (var i = 1; i <= doc.GetNumberOfPages(); i++)
            {
                var page = doc.GetPage(i);
                var mapper = new PageMapper(page);
                foreach (var annot in page.GetAnnotations())
                {
                    var annotJson = annot.GetPdfObject().GetAsString(SpdfAnnotKey);
                    if (annotJson != null)
                    {
                        hasSpdf = true;
                        var a = AnnotationBuilder.Decode(annotJson.ToUnicodeString(), mapper);
                        if (a == null) continue;
                        if (!result.Annotations.TryGetValue(i - 1, out var alist))
                            result.Annotations[i - 1] = alist = new List<PageAnnotation>();
                        alist.Add(a);
                        continue;
                    }

                    var json = annot.GetPdfObject().GetAsString(SpdfKey);
                    if (json == null) continue;
                    hasSpdf = true;
                    var stroke = InkCodec.Decode(json.ToUnicodeString(), mapper);
                    if (stroke == null) continue;
                    if (!result.Strokes.TryGetValue(i - 1, out var list))
                        result.Strokes[i - 1] = list = new List<InkStrokeData>();
                    list.Add(stroke);
                }
            }
        }
        catch (BadPasswordException)
        {
            throw new PdfPasswordRequiredException(!string.IsNullOrEmpty(password));
        }
        catch (Exception ex)
        {
            // PDF non standard: PDFium spesso riesce comunque a mostrarlo
            result.ReadOnly = true;
            result.ReadOnlyReason = L.T("Il file ha una struttura non standard: puoi leggerlo ma non annotarlo. ({0})", ex.Message);
            result.Strokes.Clear();
            result.Annotations.Clear();
            File.Copy(sourcePath, workingPath, true);
            return result;
        }

        if (!hasSpdf || result.ReadOnly)
        {
            // In sola lettura i tratti restano disegnati da PDFium: non vanno duplicati
            if (result.ReadOnly)
            {
                result.Strokes.Clear();
                result.Annotations.Clear();
            }
            File.Copy(sourcePath, workingPath, true);
            return result;
        }

        // Copia di lavoro senza le annotazioni S-PDF (che diventano tratti modificabili)
        using (var reader = new PdfReader(sourcePath, ReaderProps(password)))
        using (var writer = new PdfWriter(workingPath))
        using (var doc = new PdfDocument(reader, writer, StampProps(sourcePath, password, append: false)))
        {
            RemoveSpdfAnnotations(doc);
        }

        return result;
    }

    // ------------------------------------------------------------------ salvataggio

    public void Save(SaveRequest request)
    {
        var targetDir = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(request.TargetPath)) ?? ".";
        var tmp = System.IO.Path.Combine(targetDir, "." + System.IO.Path.GetFileName(request.TargetPath) + ".spdf-tmp");

        try
        {
            using (var reader = new PdfReader(request.SourcePath, ReaderProps(request.Password)))
            using (var writer = new PdfWriter(tmp))
            using (var doc = new PdfDocument(reader, writer, StampProps(request.SourcePath, request.Password, request.AppendMode)))
            {
                RemoveSpdfAnnotations(doc);

                var pageCount = doc.GetNumberOfPages();
                var pages = request.Strokes.Keys
                    .Concat(request.Annotations?.Keys ?? Enumerable.Empty<int>())
                    .Distinct()
                    .Where(i => i >= 0 && i < pageCount);
                foreach (var pageIndex in pages)
                {
                    var page = doc.GetPage(pageIndex + 1);
                    var strokes = request.Strokes.TryGetValue(pageIndex, out var sl) ? sl : new List<InkStrokeData>();
                    var annots = request.Annotations != null && request.Annotations.TryGetValue(pageIndex, out var al)
                        ? al : new List<PageAnnotation>();

                    // Ordine come a schermo: testo evidenziato ed evidenziatori sotto, poi oggetti, poi penne
                    foreach (var a in annots.OfType<MarkupAnnotation>()) AddAnnot(doc, page, a, request.Author);
                    foreach (var s in strokes.Where(s => s.Kind == PenKind.Highlighter && s.Points.Count > 0))
                        page.AddAnnotation(InkAnnotationBuilder.Build(doc, page, s, request.Author));
                    foreach (var a in annots.Where(a => a is not MarkupAnnotation)) AddAnnot(doc, page, a, request.Author);
                    var inkText = request.InkText != null && request.InkText.TryGetValue(pageIndex, out var it) && !string.IsNullOrWhiteSpace(it) ? it : null;
                    foreach (var s in strokes.Where(s => s.Kind != PenKind.Highlighter && s.Points.Count > 0))
                    {
                        var ink = InkAnnotationBuilder.Build(doc, page, s, request.Author);
                        if (inkText != null)
                        {
                            // il testo letto nella scrittura: la cartella di blocchi appunti diventa ricercabile
                            ink.SetContents(new PdfString(inkText, iText.IO.Font.PdfEncodings.UNICODE_BIG));
                            inkText = null;
                        }
                        page.AddAnnotation(ink);
                    }
                }

                if (!request.AppendMode)
                    doc.GetDocumentInfo().AddModDate();
            }

            File.Move(tmp, request.TargetPath, true);
        }
        catch (BadPasswordException)
        {
            TryDelete(tmp);
            throw new PdfPasswordRequiredException(true);
        }
        catch
        {
            TryDelete(tmp);
            throw;
        }
    }

    // ------------------------------------------------------------------ nuovi documenti

    public void CreateNew(string path, NewDocumentOptions options)
    {
        using var writer = new PdfWriter(path);
        using var doc = new PdfDocument(writer);
        var info = doc.GetDocumentInfo();
        info.SetCreator("S-PDF Note");
        info.SetTitle("Appunti");
        info.SetMoreInfo(TemplateInfoKey, options.Serialize());

        for (var i = 0; i < Math.Max(1, options.PageCount); i++)
            TemplatePainter.AddPage(doc, options);
    }

    public void AppendPage(string path, string? password, NewDocumentOptions? template)
    {
        var tmp = path + ".add";
        try
        {
            using (var reader = new PdfReader(path, ReaderProps(password)))
            using (var writer = new PdfWriter(tmp))
            using (var doc = new PdfDocument(reader, writer, StampProps(path, password, append: false)))
            {
                if (template != null)
                {
                    TemplatePainter.AddPage(doc, template);
                }
                else
                {
                    // Stesse dimensioni (e rotazione) dell'ultima pagina, pagina bianca
                    var last = doc.GetLastPage();
                    var size = last.GetPageSize();
                    var page = doc.AddNewPage(new PageSize(size.GetWidth(), size.GetHeight()));
                    var rotation = last.GetRotation();
                    if (rotation != 0) page.SetRotation(rotation);
                }
            }
            File.Move(tmp, path, true);
        }
        catch
        {
            TryDelete(tmp);
            throw;
        }
    }

    // ------------------------------------------------------------------ operazioni sulle pagine

    public void ApplyPageOps(string path, string? password, IReadOnlyList<PageOp> ops)
    {
        var tmp = path + ".ops";
        try
        {
            using (var reader = new PdfReader(path, ReaderProps(password)))
            using (var writer = new PdfWriter(tmp))
            using (var doc = new PdfDocument(reader, writer, StampProps(path, password, append: false)))
            {
                foreach (var op in ops)
                {
                    switch (op)
                    {
                        case RotatePageOp r:
                        {
                            var page = doc.GetPage(r.Page);
                            page.SetRotation(((page.GetRotation() + r.Delta) % 360 + 360) % 360);
                            break;
                        }
                        case DeletePageOp d:
                            if (doc.GetNumberOfPages() > 1) doc.RemovePage(d.Page);
                            break;
                        case MovePageOp m:
                        {
                            if (m.Page == m.NewPosition) break;
                            var insertBefore = m.NewPosition > m.Page ? m.NewPosition + 1 : m.NewPosition;
                            doc.MovePage(m.Page, insertBefore);
                            break;
                        }
                        case InsertBlankPageOp b:
                        {
                            var at = Math.Clamp(b.After, 0, doc.GetNumberOfPages()) + 1;
                            if (b.Template != null)
                            {
                                var (w, h) = b.Template.PageSizePoints;
                                var page = at > doc.GetNumberOfPages() ? doc.AddNewPage(new PageSize(w, h)) : doc.AddNewPage(at, new PageSize(w, h));
                                TemplatePainter.Paint(page, b.Template.Template);
                            }
                            else
                            {
                                var refPage = doc.GetPage(Math.Clamp(b.After, 1, doc.GetNumberOfPages()));
                                var size = refPage.GetPageSize();
                                var ps = new PageSize(size.GetWidth(), size.GetHeight());
                                var page = at > doc.GetNumberOfPages() ? doc.AddNewPage(ps) : doc.AddNewPage(at, ps);
                                if (refPage.GetRotation() != 0) page.SetRotation(refPage.GetRotation());
                            }
                            break;
                        }
                        case InsertPdfOp ins:
                        {
                            using var otherReader = new PdfReader(ins.Path, ReaderProps(ins.Password));
                            using var other = new PdfDocument(otherReader);
                            var at = Math.Clamp(ins.After, 0, doc.GetNumberOfPages()) + 1;
                            if (at > doc.GetNumberOfPages()) other.CopyPagesTo(1, other.GetNumberOfPages(), doc);
                            else other.CopyPagesTo(1, other.GetNumberOfPages(), doc, at);
                            break;
                        }
                    }
                }
            }
            File.Move(tmp, path, true);
        }
        catch
        {
            TryDelete(tmp);
            throw;
        }
    }

    public void ExtractPages(string sourcePath, string? password, IReadOnlyList<int> pages, string targetPath)
    {
        var tmp = targetPath + ".spdf-tmp";
        try
        {
            using (var reader = new PdfReader(sourcePath, ReaderProps(password)))
            using (var src = new PdfDocument(reader))
            using (var writer = new PdfWriter(tmp))
            using (var dest = new PdfDocument(writer))
            {
                dest.GetDocumentInfo().SetCreator("S-PDF Note");
                src.CopyPagesTo(pages.ToList(), dest);
            }
            File.Move(tmp, targetPath, true);
        }
        catch
        {
            TryDelete(tmp);
            throw;
        }
    }

    public void CreateFromImages(string targetPath, IReadOnlyList<string> imagePaths)
    {
        const float margin = 18f;
        using var writer = new PdfWriter(targetPath);
        using var doc = new PdfDocument(writer);
        doc.GetDocumentInfo().SetCreator("S-PDF Note");
        foreach (var file in imagePaths)
        {
            var img = iText.IO.Image.ImageDataFactory.Create(File.ReadAllBytes(file));
            var landscape = img.GetWidth() > img.GetHeight();
            var size = landscape ? PageSize.A4.Rotate() : PageSize.A4;
            var page = doc.AddNewPage(new PageSize(size.GetWidth(), size.GetHeight()));
            var areaW = size.GetWidth() - 2 * margin;
            var areaH = size.GetHeight() - 2 * margin;
            var scale = Math.Min(areaW / img.GetWidth(), areaH / img.GetHeight());
            var w = img.GetWidth() * scale;
            var h = img.GetHeight() * scale;
            var canvas = new iText.Kernel.Pdf.Canvas.PdfCanvas(page);
            canvas.AddImageFittedIntoRectangle(img,
                new Rectangle((size.GetWidth() - w) / 2, (size.GetHeight() - h) / 2, w, h), false);
            canvas.Release();
        }
    }

    // ------------------------------------------------------------------ utilità

    internal static ReaderProperties ReaderProps(string? password)
    {
        var props = new ReaderProperties();
        if (!string.IsNullOrEmpty(password))
            props.SetPassword(Encoding.UTF8.GetBytes(password));
        return props;
    }

    /// <summary>
    /// Proprietà di scrittura. La cifratura si verifica con una lettura preliminare: il PdfReader
    /// usato per la scrittura non è ancora stato letto quando le proprietà vengono create.
    /// </summary>
    internal static StampingProperties StampProps(string path, string? password, bool append)
    {
        var props = new StampingProperties();
        if (append) props.UseAppendMode();
        if (IsEncrypted(path, password)) props.PreserveEncryption();
        return props;
    }

    private static bool IsEncrypted(string path, string? password)
    {
        using var reader = new PdfReader(path, ReaderProps(password));
        using var doc = new PdfDocument(reader);
        return reader.IsEncrypted();
    }

    private static void AddAnnot(PdfDocument doc, PdfPage page, PageAnnotation a, string? author)
    {
        var annot = AnnotationBuilder.Build(doc, page, a, author);
        if (annot != null) page.AddAnnotation(annot);
    }

    private static void RemoveSpdfAnnotations(PdfDocument doc)
    {
        for (var i = 1; i <= doc.GetNumberOfPages(); i++)
        {
            var page = doc.GetPage(i);
            var all = page.GetAnnotations();
            var ours = all
                .Where(a => a.GetPdfObject().ContainsKey(SpdfKey) || a.GetPdfObject().ContainsKey(SpdfAnnotKey))
                .ToList();
            if (ours.Count == 0) continue;
            var ourDicts = new HashSet<PdfDictionary>(ours.Select(a => a.GetPdfObject()), ReferenceEqualityComparer.Instance);
            // anche le finestre popup create da altri programmi per le nostre note
            var popups = all.Where(a => !ourDicts.Contains(a.GetPdfObject())
                                        && a.GetPdfObject().GetAsDictionary(PdfName.Parent) is { } parent
                                        && ourDicts.Contains(parent));
            foreach (var a in ours.Concat(popups).ToList())
                page.RemoveAnnotation(a);
        }
    }

    /// <summary>True se il documento contiene campi firma (firmati o da firmare).</summary>
    private static bool HasSignatures(PdfDocument doc)
    {
        var acroForm = doc.GetCatalog().GetPdfObject().GetAsDictionary(PdfName.AcroForm);
        if (acroForm == null) return false;
        var sigFlags = acroForm.GetAsNumber(PdfName.SigFlags);
        if (sigFlags != null && (sigFlags.IntValue() & 1) != 0) return true;
        var fields = acroForm.GetAsArray(PdfName.Fields);
        return fields != null && ContainsSignatureField(fields, 0);
    }

    private static bool ContainsSignatureField(PdfArray fields, int depth)
    {
        if (depth > 20) return false;
        for (var i = 0; i < fields.Size(); i++)
        {
            var field = fields.GetAsDictionary(i);
            if (field == null) continue;
            if (PdfName.Sig.Equals(field.GetAsName(PdfName.FT)) && field.Get(PdfName.V) != null) return true;
            var kids = field.GetAsArray(PdfName.Kids);
            if (kids != null && ContainsSignatureField(kids, depth + 1)) return true;
        }
        return false;
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // ignorato
        }
    }
}
