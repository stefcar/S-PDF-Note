using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using SPdf.App.Ink;
using SPdf.App.Services;
using SPdf.Core;
using SPdf.Core.Annotations;
using SPdf.Core.Settings;
using SPdf.Writer;

namespace SPdf.App.ViewModels;

/// <summary>Risultato della ricerca in una cartella.</summary>
public sealed record FolderHit(string Path, int Page, string Snippet)
{
    public string FileName => System.IO.Path.GetFileName(Path);
    public string Info => L.T("pag. {0} · {1}", Page + 1, System.IO.Path.GetDirectoryName(Path));
}

/// <summary>Condivisione, unione, misure in Excel, ricerca in cartella, OCR, testo della scrittura nei file.</summary>
public sealed partial class MainViewModel
{
    // ================================================================== testo della scrittura nel file

    /// <summary>Testo riconosciuto per ogni pagina con scrittura (va nel PDF: la ricerca in cartella lo trova).</summary>
    private async Task<Dictionary<int, string>?> InkTextForSaveAsync()
    {
        try
        {
            var result = new Dictionary<int, string>();
            foreach (var page in Pages.Where(p => p.Strokes.Count > 0))
            {
                page.InkWords ??= await Handwriting.RecognizeAsync(page.Strokes.Select(InkTools.ToData).ToList());
                var text = Handwriting.ToText(page.InkWords);
                if (!string.IsNullOrWhiteSpace(text)) result[page.Index] = text;
            }
            return result;
        }
        catch (Exception ex)
        {
            AppPaths.Log("Testo della scrittura non disponibile: " + ex.Message);
            return null;
        }
    }

    // ================================================================== condividi

    /// <summary>
    /// Prepara il file da condividere: pagine scelte (indici da 0), normale (0), appiattito (1) o compresso (2).
    /// Il file sta in una cartella temporanea con il nome indicato.
    /// </summary>
    public async Task<string?> PrepareShareFileAsync(IReadOnlyList<int> pages, int mode, string fileName)
    {
        if (Session == null) return null;
        SetBusy(L.T("Preparazione del file…"));
        string? full = null;
        try
        {
            full = await SaveFullCopyAsync();
            var dir = Path.Combine(AppPaths.TempDir, "condividi-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(dir);
            foreach (var c in Path.GetInvalidFileNameChars()) fileName = fileName.Replace(c, '_');
            if (!fileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) fileName += ".pdf";
            var target = Path.Combine(dir, fileName);
            var pwd = Session.Password;
            var list = pages.Select(i => i + 1).ToList();
            await Task.Run(() =>
            {
                var part = Path.Combine(dir, "parte.tmp");
                _store.ExtractPages(full!, pwd, list, part);
                switch (mode)
                {
                    case 1:
                        try { PdfTools.Edit(part, null, doc => PdfTools.Flatten(doc, null)); }
                        catch (Exception ex)
                        {
                            // meglio inviare gli appunti modificabili che non inviare nulla
                            AppPaths.Log("Appiattimento per la condivisione non riuscito, invio senza appiattire: " + ex);
                            _store.ExtractPages(full!, pwd, list, part);
                        }
                        File.Move(part, target, true);
                        break;
                    case 2:
                        PdfTools.Compress(part, null, target, b => ImageTools.RecompressJpeg(b, 1700, 70));
                        File.Delete(part);
                        break;
                    default:
                        File.Move(part, target, true);
                        break;
                }
            });
            return target;
        }
        catch (Exception ex)
        {
            AppPaths.Log("Preparazione condivisione fallita: " + ex);
            _view?.ShowError(L.T("Impossibile preparare il file:\n") + ex.Message);
            return null;
        }
        finally
        {
            if (full != null) TryDeleteTemp(full);
            ClearBusy();
        }
    }

    // ================================================================== unisci

    /// <summary>Unisce i PDF nell'ordine dato e apre il risultato in una nuova scheda.</summary>
    public async Task MergeAsync(IReadOnlyList<string> files)
    {
        if (_view == null || files.Count < 2) return;
        var target = _view.AskSaveFile("Uniti " + DateTime.Now.ToString("yyyy-MM-dd HH.mm") + ".pdf");
        if (target == null) return;

        // documenti aperti: si usa la versione con le modifiche in corso
        var sources = new List<(string Path, string? Password)>();
        var temps = new List<string>();
        SetBusy(L.T("Unione dei PDF…"));
        try
        {
            foreach (var f in files)
            {
                if (Session != null && string.Equals(f, Session.OriginalPath ?? Session.WorkingPath, StringComparison.OrdinalIgnoreCase))
                {
                    var t = await SaveFullCopyAsync();
                    temps.Add(t!);
                    sources.Add((t!, Session.Password));
                }
                else sources.Add((f, null));
            }
            var pages = await Task.Run(() => PdfTools.Merge(sources, target));
            ShowStatus(L.T("Creato \"{0}\" ({1} pagine)", Path.GetFileName(target), pages));
        }
        catch (Exception ex)
        {
            AppPaths.Log("Unione fallita: " + ex);
            _view.ShowError(L.T("Unione non riuscita:\n") + ex.Message +
                            (ex.Message.Contains("password", StringComparison.OrdinalIgnoreCase) ? L.T("\n\nUno dei file è protetto: aprilo e salvane una copia senza password.") : ""));
            return;
        }
        finally
        {
            foreach (var t in temps) TryDeleteTemp(t);
            ClearBusy();
        }
        await OpenFromUserAsync(target);
    }

    // ================================================================== misure in Excel

    public void ExportMeasures()
    {
        if (_view == null || Session == null) return;
        var rows = Pages.SelectMany(p => p.Annotations.OfType<MeasureAnnotation>().Select(m => (Page: p, M: m))).ToList();
        if (rows.Count == 0)
        {
            _view.ShowInfo(L.T("Nel documento non ci sono misure."));
            return;
        }
        var target = _view.AskSaveAny(L.T("Esporta misure"), Path.GetFileNameWithoutExtension(Session.DisplayName) + L.T(" - misure.csv"));
        if (target == null) return;
        var it = L.Culture;
        string Q(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";
        string Type(MeasureAnnotation m) => m.Mode switch { MeasureMode.Area => L.T("Area"), MeasureMode.Perimeter => L.T("Perimetro"), _ => L.T("Distanza") };
        var sb = new StringBuilder(L.T("Pagina;Tipo;Valore;Unità;Scala;Autore;Data\n"));
        foreach (var (p, m) in rows)
            sb.AppendLine(string.Join(";", p.Number, Type(m), m.Value.ToString("0.###", it),
                Q(m.Mode == MeasureMode.Area ? m.Unit + "²" : m.Unit), Q("1:" + m.Scale.ToString("0.###", it)), Q(m.Author ?? ""), m.Modified.ToString("dd/MM/yyyy HH:mm")));
        sb.AppendLine();
        sb.AppendLine("Totali;;;;;;");
        foreach (var g in rows.GroupBy(r => (Type(r.M), r.M.Unit)))
            sb.AppendLine(string.Join(";", "", g.Key.Item1, g.Sum(r => r.M.Value).ToString("0.###", it),
                Q(g.First().M.Mode == MeasureMode.Area ? g.Key.Unit + "²" : g.Key.Unit), "", "", L.T("{0} misure", g.Count())));
        try
        {
            File.WriteAllText(target, sb.ToString(), new UTF8Encoding(true));
            ShowStatus(L.T("Esportate {0} misure", rows.Count));
        }
        catch (Exception ex)
        {
            _view.ShowError(L.T("Impossibile salvare: ") + ex.Message);
        }
    }

    // ================================================================== ricerca in una cartella

    /// <summary>Cerca nel testo delle pagine e nei commenti (note, caselle, scrittura riconosciuta dei blocchi appunti).</summary>
    public async Task<List<FolderHit>> SearchFolderAsync(string folder, string query, IProgress<string>? progress, CancellationToken ct)
    {
        var hits = new List<FolderHit>();
        var files = await Task.Run(() => Directory.EnumerateFiles(folder, "*.pdf",
            new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 6 }).Take(3000).ToList(), ct);
        var done = 0;
        foreach (var f in files)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report(L.T("{0} di {1}: {2}", ++done, files.Count, Path.GetFileName(f)));
            var found = await Task.Run(() =>
            {
                var list = new List<FolderHit>();
                try
                {
                    using var doc = _renderer.Open(File.ReadAllBytes(f), null);
                    for (var i = 0; i < doc.PageCount && list.Count < 20; i++)
                    {
                        if (doc.Search(i, query, false).Count > 0)
                        {
                            var text = string.Concat(doc.GetChars(i).Select(c => c.Ch));
                            var k = text.IndexOf(query, StringComparison.CurrentCultureIgnoreCase);
                            var snip = k >= 0 ? text.Substring(Math.Max(0, k - 30), Math.Min(text.Length - Math.Max(0, k - 30), query.Length + 60)) : query;
                            list.Add(new FolderHit(f, i, snip.Replace('\n', ' ').Replace('\r', ' ').Trim()));
                        }
                    }
                    foreach (var (page, snippet) in PdfTools.SearchAnnotations(f, null, query))
                        if (!list.Any(h => h.Page == page)) list.Add(new FolderHit(f, page, "✎ " + snippet.Trim()));
                }
                catch
                {
                    // file protetto o danneggiato: si salta
                }
                return list;
            }, ct);
            hits.AddRange(found.OrderBy(h => h.Page));
        }
        return hits;
    }

    // ================================================================== OCR

    /// <summary>
    /// Rende ricercabili le pagine scansionate (senza testo): riconoscimento del testo di Windows e testo invisibile
    /// sopra le parole. Pagine da 0; null = tutte quelle senza testo. Si può annullare.
    /// </summary>
    public async Task OcrAsync(IReadOnlyList<int>? pages)
    {
        if (_view == null || Session == null || IsReadOnly) return;
        var doc = Session.Renderer;
        var candidates = (pages ?? Enumerable.Range(0, PageCount).ToList())
            .Where(i => doc.GetChars(i).Count(c => !char.IsWhiteSpace(c.Ch)) < 20).ToList();
        if (candidates.Count == 0)
        {
            _view.ShowInfo(L.T("Le pagine hanno già del testo: sono già ricercabili."));
            return;
        }
        var engine = Ocr.CreateEngine();
        if (engine == null)
        {
            _view.ShowError(L.T("Il riconoscimento del testo di Windows non è disponibile.\n\nAggiungi la lingua in Impostazioni → Ora e lingua → Lingua."));
            return;
        }

        var words = new Dictionary<int, List<(string, double, double, double, double)>>();
        try
        {
            for (var n = 0; n < candidates.Count; n++)
            {
                var i = candidates[n];
                SetBusy(L.T("Riconoscimento del testo: pagina {0} di {1}…", n + 1, candidates.Count));
                var (w, h) = doc.GetPageSize(i);
                // circa 300 dpi, entro i limiti del motore OCR
                var scale = Math.Min(300 / 72.0, global::Windows.Media.Ocr.OcrEngine.MaxImageDimension / Math.Max(w, h));
                var px = (int)(w * scale);
                var py = (int)(h * scale);
                var r = await Task.Run(() => doc.RenderPage(i, px, py));
                using var bmp = global::Windows.Graphics.Imaging.SoftwareBitmap.CreateCopyFromBuffer(
                    r.Pixels.AsBuffer(), global::Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, r.PixelWidth, r.PixelHeight,
                    global::Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied);
                var result = await engine.RecognizeAsync(bmp);
                var list = new List<(string, double, double, double, double)>();
                foreach (var line in result.Lines)
                foreach (var word in line.Words)
                {
                    var b = word.BoundingRect;
                    list.Add((word.Text, b.X / scale, b.Y / scale, b.Width / scale, b.Height / scale));
                }
                if (list.Count > 0) words[i] = list;
            }
        }
        catch (Exception ex)
        {
            AppPaths.Log("OCR fallito: " + ex);
            _view.ShowError(L.T("Riconoscimento del testo non riuscito:\n") + ex.Message);
            return;
        }
        finally
        {
            ClearBusy();
        }

        if (words.Count == 0)
        {
            _view.ShowInfo(L.T("Non ho trovato testo leggibile nelle pagine."));
            return;
        }
        var total = words.Sum(w => w.Value.Count);
        if (await RunDocumentEditAsync(L.T("Scrittura del testo nelle pagine…"), (path, pwd) => PdfTools.Edit(path, pwd, d =>
            {
                foreach (var (page, list) in words) PdfTools.AddTextLayer(d, page + 1, list);
            })))
        {
            ClearSearch();
            ShowStatus(L.T("Testo riconosciuto in {0} pagine ({1} parole): ora si può cercare e copiare", words.Count, total));
        }
    }
}
