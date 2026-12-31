using System.IO;
using System.Windows;
using System.Windows.Ink;
using CommunityToolkit.Mvvm.Input;
using SPdf.App.Ink;
using SPdf.App.Services;
using SPdf.Core;
using SPdf.Core.Annotations;
using SPdf.Core.Documents;
using SPdf.Core.Ink;
using SPdf.Core.Settings;

namespace SPdf.App.ViewModels;

/// <summary>Gestione delle pagine: ruota, elimina, sposta, inserisci, unisci, estrai, dividi, PDF da immagini.</summary>
public sealed partial class MainViewModel
{
    private bool CanEditPages => Session != null && !Session.ReadOnly && !IsBusy;

    private IRelayCommand<PageViewModel>? _rotatePageRightCommand;
    public IRelayCommand<PageViewModel> RotatePageRightCommand =>
        _rotatePageRightCommand ??= new RelayCommand<PageViewModel>(p => _ = RotatePageAsync(p, 90));

    private IRelayCommand<PageViewModel>? _rotatePageLeftCommand;
    public IRelayCommand<PageViewModel> RotatePageLeftCommand =>
        _rotatePageLeftCommand ??= new RelayCommand<PageViewModel>(p => _ = RotatePageAsync(p, -90));

    private IRelayCommand<PageViewModel>? _deletePageCommand;
    public IRelayCommand<PageViewModel> DeletePageCommand =>
        _deletePageCommand ??= new RelayCommand<PageViewModel>(p => _ = DeletePageAsync(p));

    private IRelayCommand? _insertPdfCommand;
    public IRelayCommand InsertPdfCommand => _insertPdfCommand ??= new RelayCommand(() => _ = InsertPdfAsync(null));

    private IRelayCommand? _extractCurrentPageCommand;
    public IRelayCommand ExtractCurrentPageCommand =>
        _extractCurrentPageCommand ??= new RelayCommand(() => _ = ExtractPagesAsync(new[] { CurrentPageIndex }));

    private IRelayCommand? _splitCommand;
    public IRelayCommand SplitCommand => _splitCommand ??= new RelayCommand(() => _ = SplitAsync());

    private IRelayCommand? _newFromImagesCommand;
    public IRelayCommand NewFromImagesCommand => _newFromImagesCommand ??= new RelayCommand(() => _ = NewFromImagesAsync());

    private PageViewModel? PageOrCurrent(PageViewModel? page) =>
        page ?? (Pages.Count > 0 ? Pages[Math.Clamp(CurrentPageIndex, 0, Pages.Count - 1)] : null);

    // ================================================================== operazioni

    public async Task RotatePageAsync(PageViewModel? page, int delta)
    {
        page = PageOrCurrent(page);
        if (page == null || !CanEditPages) return;
        var order = Pages.ToList();
        await RunPageOpsAsync(L.T("Rotazione pagina…"), new PageOp[] { new RotatePageOp(page.Index + 1, delta) },
            order, new[] { (page, delta) }, page);
    }

    public async Task DeletePageAsync(PageViewModel? page)
    {
        page = PageOrCurrent(page);
        if (page == null || !CanEditPages || _view == null) return;
        if (Pages.Count <= 1)
        {
            _view.ShowInfo(L.T("Il documento deve avere almeno una pagina."));
            return;
        }
        if (_view.Ask(L.T("Eliminare la pagina {0}?\n\nPuoi annullare con Ctrl+Z.", page.Number), MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;
        var order = Pages.ToList();
        var index = page.Index;
        order.RemoveAt(index);
        await RunPageOpsAsync(L.T("Eliminazione pagina…"), new PageOp[] { new DeletePageOp(index + 1) },
            order, Array.Empty<(PageViewModel, int)>(), order[Math.Min(index, order.Count - 1)]);
    }

    public async Task MovePageAsync(PageViewModel? page, int newIndex)
    {
        page = PageOrCurrent(page);
        if (page == null || !CanEditPages) return;
        newIndex = Math.Clamp(newIndex, 0, Pages.Count - 1);
        if (newIndex == page.Index) return;
        var order = Pages.ToList();
        order.RemoveAt(page.Index);
        order.Insert(newIndex, page);
        await RunPageOpsAsync(L.T("Spostamento pagina…"), new PageOp[] { new MovePageOp(page.Index + 1, newIndex + 1) },
            order, Array.Empty<(PageViewModel, int)>(), page);
    }

    public async Task InsertBlankPageAsync(PageViewModel? after, bool quiet = false)
    {
        after = PageOrCurrent(after);
        if (after == null || !CanEditPages || Session == null) return;
        var order = Pages.ToList();
        var blank = new PageViewModel(this, after.Index + 1, after.WidthPt, after.HeightPt);
        order.Insert(after.Index + 1, blank);
        await RunPageOpsAsync(quiet ? "" : L.T("Inserimento pagina…"),
            new PageOp[] { new InsertBlankPageOp(after.Index + 1, Session.Template) },
            order, Array.Empty<(PageViewModel, int)>(), quiet ? null : blank);
    }

    /// <summary>Inserisce tutte le pagine di un altro PDF dopo la pagina indicata (null = in fondo).</summary>
    public async Task InsertPdfAsync(PageViewModel? after, string? path = null)
    {
        if (!CanEditPages || _view == null || Session == null) return;
        path ??= _view.AskOpenFile();
        if (path == null) return;

        // password dell'altro documento
        string? password = null;
        try
        {
            var bytes = await Task.Run(() => File.ReadAllBytes(path));
            while (true)
            {
                try
                {
                    using var probe = _renderer.Open(bytes, password);
                    break;
                }
                catch (PdfPasswordRequiredException ex)
                {
                    password = _view.AskPassword(Path.GetFileName(path), ex.WrongPassword);
                    if (password == null) return;
                }
            }
        }
        catch (Exception ex)
        {
            _view.ShowError(L.T("Impossibile leggere il file:\n{0}", ex.Message));
            return;
        }

        var afterIndex = after?.Index ?? Pages.Count - 1;
        var temp = AppPaths.NewTempFile("insert");
        try
        {
            SetBusy(L.T("Lettura del documento da inserire…"));
            // copia pulita: le annotazioni di S-PDF dell'altro file restano modificabili anche qui
            var pwd = password;
            var (result, sizes) = await Task.Run(() =>
            {
                var r = _store.PrepareWorkingCopy(path, temp, pwd);
                using var d = _renderer.Open(File.ReadAllBytes(temp), pwd);
                var list = Enumerable.Range(0, d.PageCount).Select(d.GetPageSize).ToList();
                return (r, list);
            });
            ClearBusy();

            var order = Pages.ToList();
            var inserted = new List<PageViewModel>();
            for (var i = 0; i < sizes.Count; i++)
            {
                var vm = new PageViewModel(this, afterIndex + 1 + i, sizes[i].Width, sizes[i].Height);
                if (result.Strokes.TryGetValue(i, out var s))
                    vm.ReplaceStrokes(s.Select(InkTools.ToStroke).OfType<Stroke>());
                if (result.Annotations.TryGetValue(i, out var a))
                    vm.ReplaceAnnotations(a);
                inserted.Add(vm);
            }
            order.InsertRange(afterIndex + 1, inserted);
            await RunPageOpsAsync(L.T("Inserimento del documento…"),
                new PageOp[] { new InsertPdfOp(afterIndex + 1, temp, password) },
                order, Array.Empty<(PageViewModel, int)>(), inserted.FirstOrDefault());
            ShowStatus(L.T("Inserite {0} pagine da \"{1}\"", sizes.Count, Path.GetFileName(path)));
        }
        catch (Exception ex)
        {
            ClearBusy();
            AppPaths.Log("Inserimento PDF fallito: " + ex);
            _view.ShowError(L.T("Impossibile inserire il documento:\n{0}", ex.Message));
        }
        finally
        {
            TryDeleteTemp(temp);
        }
    }

    // ================================================================== motore comune (con annulla)

    /// <summary>
    /// Applica le operazioni al file di lavoro e riorganizza le pagine riusando gli stessi oggetti pagina,
    /// così l'annulla dei tratti e delle annotazioni resta valido. L'operazione stessa si può annullare:
    /// si conservano le copie del file prima e dopo.
    /// </summary>
    private Task RunPageOpsAsync(string busy, IReadOnlyList<PageOp> ops, List<PageViewModel> newOrder,
        IReadOnlyList<(PageViewModel Page, int Delta)> rotations, PageViewModel? goTo)
        => RunFileOpAsync(busy, (path, pwd) => _store.ApplyPageOps(path, pwd, ops), newOrder, rotations, goTo);

    /// <summary>Modifica del file di lavoro che non cambia le pagine (segnalibri, allegati, intestazioni). Si può annullare.</summary>
    internal Task<bool> RunDocumentEditAsync(string busy, Action<string, string?> fileOp)
        => RunFileOpAsync(busy, fileOp, Pages.ToList(), Array.Empty<(PageViewModel, int)>(), null);

    private async Task<bool> RunFileOpAsync(string busy, Action<string, string?> fileOp, List<PageViewModel> newOrder,
        IReadOnlyList<(PageViewModel Page, int Delta)> rotations, PageViewModel? goTo, Action? onApply = null, Action? onRevert = null)
    {
        if (Session == null || _view == null) return false;
        var session = Session;
        if (session.HasSignatures && !session.StructureChanged &&
            _view.Ask(L.T("Il documento contiene firme digitali. Con questa modifica, al salvataggio le firme non risulteranno più valide.\n\nContinuare?"),
                MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return false;

        _view.ClearSelection();
        if (busy.Length > 0) SetBusy(busy);
        var beforeFile = AppPaths.NewTempFile("undo");
        var afterFile = AppPaths.NewTempFile("redo");
        var beforeOrder = Pages.ToList();
        try
        {
            await Task.Run(() =>
            {
                File.Copy(session.WorkingPath, beforeFile, true);
                fileOp(session.WorkingPath, session.Password);
                File.Copy(session.WorkingPath, afterFile, true);
            });

            foreach (var (page, delta) in rotations) RotatePageContent(page, delta);
            onApply?.Invoke();
            ApplyStructure(session, newOrder);
            session.StructureChanged = true;

            Undo.Push(new DelegateAction(
                undo: () =>
                {
                    if (Session != session) return;
                    File.Copy(beforeFile, session.WorkingPath, true);
                    for (var i = rotations.Count - 1; i >= 0; i--) RotatePageContent(rotations[i].Page, -rotations[i].Delta);
                    onRevert?.Invoke();
                    ApplyStructure(session, beforeOrder);
                    session.StructureChanged = true; // la copia di lavoro resta la fonte del salvataggio
                    MarkDirty();
                },
                redo: () =>
                {
                    if (Session != session) return;
                    File.Copy(afterFile, session.WorkingPath, true);
                    foreach (var (page, delta) in rotations) RotatePageContent(page, delta);
                    onApply?.Invoke();
                    ApplyStructure(session, newOrder);
                    MarkDirty();
                }));
            MarkDirty();
            if (goTo != null) GoToPage(Math.Clamp(goTo.Index, 0, Pages.Count - 1));
            return true;
        }
        catch (Exception ex)
        {
            AppPaths.Log("Operazione sul documento fallita: " + ex);
            _view.ShowError(L.T("Operazione non riuscita:\n{0}", ex.Message));
            TryDeleteTemp(beforeFile);
            TryDeleteTemp(afterFile);
            return false;
        }
        finally
        {
            if (busy.Length > 0) ClearBusy();
        }
    }

    /// <summary>Il file di lavoro è cambiato (pagine, segnalibri, allegati...): i pannelli si aggiornano.</summary>
    public event EventHandler? DocumentStructureChanged;

    /// <summary>Ricarica il file di lavoro e mostra le pagine nell'ordine indicato, con le dimensioni aggiornate.</summary>
    private void ApplyStructure(DocumentSession session, List<PageViewModel> order)
    {
        SelectAnnotation(null, null);
        ClearSearch();
        _view?.ClearSelection();

        var old = session.ReloadRenderer();
        _renderService.SetDocument(session.Renderer);
        old.Dispose();

        var doc = session.Renderer;
        if (doc.PageCount != order.Count)
            AppPaths.Log($"Pagine: attese {order.Count}, presenti {doc.PageCount}");

        var current = Pages.Count > 0 ? Pages[Math.Clamp(_currentPageIndex, 0, Pages.Count - 1)] : null;
        Pages.Clear();
        _realized.Clear();
        _recentlyHidden.Clear();
        for (var i = 0; i < order.Count && i < doc.PageCount; i++)
        {
            var page = order[i];
            var (w, h) = doc.GetPageSize(i);
            page.Index = i;
            page.SetSize(w, h);
            page.ReleaseBitmap();
            page.Thumbnail = null;
            page.IsCurrent = false;
            Pages.Add(page);
        }

        var idx = current != null && Pages.Contains(current) ? current.Index : Math.Clamp(_currentPageIndex, 0, Math.Max(0, Pages.Count - 1));
        _currentPageIndex = idx;
        if (Pages.Count > 0) Pages[idx].IsCurrent = true;
        OnPropertyChanged(nameof(CurrentPageIndex));
        OnPropertyChanged(nameof(CurrentPageNumber));
        OnPropertyChanged(nameof(PageCount));
        RefreshCommands();
        DocumentStructureChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Ruota tratti e oggetti della pagina (coordinate di visualizzazione), senza crearne di nuovi.</summary>
    private static void RotatePageContent(PageViewModel page, int delta)
    {
        double w = page.WidthPt, h = page.HeightPt;
        delta = ((delta % 360) + 360) % 360;
        Func<double, double, (double X, double Y)> f = delta switch
        {
            90 => (x, y) => (h - y, x),
            180 => (x, y) => (w - x, h - y),
            270 => (x, y) => (y, w - x),
            _ => (x, y) => (x, y),
        };
        foreach (var stroke in page.Strokes)
        {
            var data = InkTools.ToData(stroke);
            data.Points = data.Points.Select(p =>
            {
                var (x, y) = f(p.X, p.Y);
                return new InkPoint((float)x, (float)y, p.Pressure);
            }).ToList();
            // stilografica ed evidenziatore hanno la punta orientata: si scambiano le dimensioni
            if (delta is 90 or 270) (data.Width, data.Height) = (data.Height, data.Width);
            if (InkTools.ToStroke(data) is not { } rotated) continue;
            stroke.StylusPoints = rotated.StylusPoints;
            stroke.DrawingAttributes = rotated.DrawingAttributes;
        }
        foreach (var a in page.Annotations)
            a.RotateWithPage(f, delta == 270 ? -90 : delta);
        if (delta is 90 or 270) page.SetSize(h, w);
        page.InkWords = null;
        page.RaiseAnnotationsChanged();
    }

    /// <summary>Immagine (foto raddrizzata) come nuova pagina A4 dopo la pagina corrente.</summary>
    public async Task InsertImagePageAsync(string imagePath)
    {
        if (!CanEditPages) return;
        var temp = AppPaths.NewTempFile("foto");
        try
        {
            await Task.Run(() => _store.CreateFromImages(temp, new[] { imagePath }));
            await InsertPdfAsync(PageOrCurrent(null), temp);
        }
        catch (Exception ex)
        {
            _view?.ShowError(L.T("Impossibile aggiungere la pagina:\n") + ex.Message);
        }
        finally
        {
            TryDeleteTemp(temp);
        }
    }

    /// <summary>Salva in un nuovo file le pagine indicate (indici da 0), con le annotazioni attuali.</summary>
    public async Task ExtractPagesAsync(IReadOnlyList<int> pages, string? target = null)
    {
        if (Session == null || _view == null || pages.Count == 0) return;
        var baseName = Path.GetFileNameWithoutExtension(Session.DisplayName);
        target ??= _view.AskSaveFile(pages.Count == 1
            ? L.T("{0} - pagina {1}.pdf", baseName, pages[0] + 1)
            : L.T("{0} - pagine {1}.pdf", baseName, FormatRanges(pages)));
        if (target == null) return;

        SetBusy(L.T("Estrazione delle pagine…"));
        var full = AppPaths.NewTempFile("extract");
        try
        {
            var session = Session;
            var request = FullSaveRequest(full);
            var list = pages.Select(i => i + 1).ToList();
            await Task.Run(() =>
            {
                _store.Save(request);
                _store.ExtractPages(full, session.Password, list, target);
            });
            ShowStatus(L.T("Salvato \"{0}\"", Path.GetFileName(target)));
        }
        catch (Exception ex)
        {
            AppPaths.Log("Estrazione fallita: " + ex);
            _view.ShowError(L.T("Impossibile estrarre le pagine:\n{0}", ex.Message));
        }
        finally
        {
            TryDeleteTemp(full);
            ClearBusy();
        }
    }

    /// <summary>Divide il documento in più file (intervalli di pagine o ogni N pagine).</summary>
    public async Task SplitAsync()
    {
        if (Session == null || _view == null || Pages.Count == 0) return;
        var groups = _view.AskSplit(Pages.Count);
        if (groups == null || groups.Count == 0) return;
        var folder = _view.AskFolder(L.T("Cartella in cui salvare le parti"));
        if (folder == null) return;

        var baseName = Path.GetFileNameWithoutExtension(Session.DisplayName);
        SetBusy(L.T("Divisione del documento…"));
        var full = AppPaths.NewTempFile("split");
        try
        {
            var session = Session;
            var request = FullSaveRequest(full);
            var written = await Task.Run(() =>
            {
                _store.Save(request);
                var n = 0;
                foreach (var g in groups)
                {
                    var name = L.T("{0} - pagine {1}.pdf", baseName, FormatRanges(g));
                    _store.ExtractPages(full, session.Password, g.Select(i => i + 1).ToList(), Path.Combine(folder, name));
                    n++;
                }
                return n;
            });
            ShowStatus(L.T("Creati {0} file in \"{1}\"", written, folder));
        }
        catch (Exception ex)
        {
            AppPaths.Log("Divisione fallita: " + ex);
            _view.ShowError(L.T("Impossibile dividere il documento:\n{0}", ex.Message));
        }
        finally
        {
            TryDeleteTemp(full);
            ClearBusy();
        }
    }

    /// <summary>Nuovo PDF con un'immagine per pagina (A4, orientamento secondo l'immagine).</summary>
    public async Task NewFromImagesAsync()
    {
        if (_view == null) return;
        var files = _view.AskImageFiles();
        if (files == null || files.Length == 0) return;
        if (!ConfirmCloseCurrent()) return;

        CloseDocument(force: true);
        SetBusy(L.T("Creazione del PDF dalle immagini…"));
        try
        {
            var path = AppPaths.NewTempFile("immagini");
            var renderDoc = await Task.Run(() =>
            {
                _store.CreateFromImages(path, files);
                return _renderer.Open(File.ReadAllBytes(path), null);
            });
            var session = new DocumentSession(null, path, null, _renderer, renderDoc);
            LoadSession(session, new Dictionary<int, List<InkStrokeData>>());
            MarkDirty();
        }
        catch (Exception ex)
        {
            AppPaths.Log("PDF da immagini fallito: " + ex);
            _view.ShowError(L.T("Impossibile creare il PDF dalle immagini:\n{0}", ex.Message));
        }
        finally
        {
            ClearBusy();
        }
    }

    // ================================================================== supporto

    private SaveRequest FullSaveRequest(string target) => new()
    {
        SourcePath = Session!.WorkingPath,
        TargetPath = target,
        Password = Session.Password,
        AppendMode = false,
        Author = UserDisplayName,
        Strokes = CollectStrokes(),
        Annotations = CollectAnnotations(),
    };

    private static void TryDeleteTemp(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch { /* pulizia alla prossima apertura */ }
    }

    /// <summary>"1-3, 5" per gli indici 0,1,2,4.</summary>
    public static string FormatRanges(IReadOnlyList<int> indexes)
    {
        var sorted = indexes.Distinct().OrderBy(i => i).ToList();
        var parts = new List<string>();
        for (var i = 0; i < sorted.Count; i++)
        {
            var start = sorted[i];
            while (i + 1 < sorted.Count && sorted[i + 1] == sorted[i] + 1) i++;
            parts.Add(start == sorted[i] ? $"{start + 1}" : $"{start + 1}-{sorted[i] + 1}");
        }
        return string.Join(", ", parts);
    }

    /// <summary>
    /// Interpreta "1-3, 5, 7-9": ogni elemento separato da virgola o punto e virgola diventa un file.
    /// Restituisce gli indici da 0; null se il testo non è valido.
    /// </summary>
    public static List<List<int>>? ParseRanges(string text, int pageCount)
    {
        var groups = new List<List<int>>();
        foreach (var raw in text.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var bounds = raw.Split('-', StringSplitOptions.TrimEntries);
            if (bounds.Length is < 1 or > 2) return null;
            if (!int.TryParse(bounds[0], out var a)) return null;
            var b = a;
            if (bounds.Length == 2 && !int.TryParse(bounds[1], out b)) return null;
            if (a < 1 || b < 1 || a > pageCount || b > pageCount) return null;
            var step = a <= b ? 1 : -1;
            var g = new List<int>();
            for (var p = a; ; p += step)
            {
                g.Add(p - 1);
                if (p == b) break;
            }
            groups.Add(g);
        }
        return groups.Count > 0 ? groups : null;
    }

    /// <summary>Gruppi di N pagine consecutive.</summary>
    public static List<List<int>> EveryN(int n, int pageCount)
    {
        n = Math.Max(1, n);
        var groups = new List<List<int>>();
        for (var start = 0; start < pageCount; start += n)
            groups.Add(Enumerable.Range(start, Math.Min(n, pageCount - start)).ToList());
        return groups;
    }
}
