using System.IO;
using System.Windows.Ink;
using SPdf.App.Services;
using SPdf.Core;
using SPdf.Core.Annotations;
using SPdf.Core.Documents;
using SPdf.Core.Settings;

namespace SPdf.App.ViewModels;

/// <summary>
/// Duplica pagine e copia/incolla pagine tra le schede, con tratti e annotazioni (che restano modificabili).
/// Ogni operazione è un solo passo di Annulla.
/// </summary>
public sealed partial class MainViewModel
{
    /// <summary>Pagine copiate: valgono per tutte le schede, che girano nello stesso processo.</summary>
    private sealed record CopiedPage(double Width, double Height, List<Stroke> Strokes, List<PageAnnotation> Annotations);

    private sealed record PageClipboard(string File, List<CopiedPage> Pages);

    private static PageClipboard? _pageClipboard;

    public static bool HasCopiedPages => _pageClipboard != null && File.Exists(_pageClipboard.File);

    public static int CopiedPageCount => _pageClipboard?.Pages.Count ?? 0;

    private static List<CopiedPage> Snapshot(IEnumerable<PageViewModel> pages) =>
        pages.Select(p => new CopiedPage(p.WidthPt, p.HeightPt,
            p.Strokes.Select(s => s.Clone()).ToList(),
            p.Annotations.Select(a => a.Clone()).ToList())).ToList();

    /// <summary>Estrae dalla copia di lavoro le pagine indicate (in ordine) in un PDF temporaneo.</summary>
    private async Task<string?> ExtractToTempAsync(IReadOnlyList<PageViewModel> pages, string prefix)
    {
        if (Session == null) return null;
        var session = Session;
        var temp = AppPaths.NewTempFile(prefix);
        var list = pages.Select(p => p.Index + 1).ToList();
        await Task.Run(() => _store.ExtractPages(session.WorkingPath, session.Password, list, temp));
        return temp;
    }

    /// <summary>Inserisce le pagine del file dopo la posizione indicata, con le copie di tratti e annotazioni.</summary>
    private async Task InsertCopiesAsync(string busy, string file, IReadOnlyList<CopiedPage> copies, int afterIndex)
    {
        var order = Pages.ToList();
        var inserted = new List<PageViewModel>();
        for (var i = 0; i < copies.Count; i++)
        {
            var c = copies[i];
            var vm = new PageViewModel(this, afterIndex + 1 + i, c.Width, c.Height);
            vm.ReplaceStrokes(c.Strokes.Select(s => s.Clone()));
            vm.ReplaceAnnotations(c.Annotations.Select(a => a.Clone()));
            inserted.Add(vm);
        }
        order.InsertRange(afterIndex + 1, inserted);
        await RunPageOpsAsync(busy, new PageOp[] { new InsertPdfOp(afterIndex + 1, file, null) },
            order, Array.Empty<(PageViewModel, int)>(), inserted.FirstOrDefault());
    }

    /// <summary>Duplica le pagine: le copie vanno subito dopo l'ultima del gruppo, nello stesso ordine.</summary>
    public async Task DuplicatePagesAsync(IReadOnlyList<PageViewModel> pages)
    {
        if (pages.Count == 0 || !CanEditPages || _view == null) return;
        var group = pages.OrderBy(p => p.Index).ToList();
        string? temp = null;
        try
        {
            SetBusy(L.T("Duplicazione delle pagine…"));
            temp = await ExtractToTempAsync(group, "dup");
            ClearBusy();
            if (temp == null) return;
            ClearPageSelection();
            await InsertCopiesAsync(L.T("Duplicazione delle pagine…"), temp, Snapshot(group), group[^1].Index);
            ShowStatus(group.Count == 1 ? L.T("Pagina duplicata") : L.T("Duplicate {0} pagine", group.Count));
        }
        catch (Exception ex)
        {
            ClearBusy();
            AppPaths.Log("Duplicazione pagine fallita: " + ex);
            _view.ShowError(L.T("Duplicazione non riuscita:\n{0}", ex.Message));
        }
        finally
        {
            if (temp != null) TryDeleteTemp(temp);
        }
    }

    /// <summary>Copia le pagine (Ctrl+C sulle miniature): si incollano in questa o in un'altra scheda.</summary>
    public async Task CopyPagesAsync(IReadOnlyList<PageViewModel> pages)
    {
        if (pages.Count == 0 || Session == null || _view == null) return;
        var group = pages.OrderBy(p => p.Index).ToList();
        try
        {
            SetBusy(L.T("Copia delle pagine…"));
            var temp = await ExtractToTempAsync(group, "pages");
            if (temp == null) return;
            var old = _pageClipboard;
            _pageClipboard = new PageClipboard(temp, Snapshot(group));
            if (old != null) TryDeleteTemp(old.File);
            ShowStatus(group.Count == 1 ? L.T("Pagina copiata: incollala con Ctrl+V nelle miniature, anche in un'altra scheda")
                                        : L.T("{0} pagine copiate: incollale con Ctrl+V nelle miniature, anche in un'altra scheda", group.Count));
            RefreshCommands();
        }
        catch (Exception ex)
        {
            AppPaths.Log("Copia pagine fallita: " + ex);
            _view.ShowError(L.T("Copia non riuscita:\n{0}", ex.Message));
        }
        finally
        {
            ClearBusy();
        }
    }

    /// <summary>Incolla le pagine copiate dopo la pagina indicata (di solito la corrente).</summary>
    public Task PastePagesAsync(PageViewModel? after) => PastePagesAtAsync(after?.Index ?? Pages.Count - 1);

    /// <param name="afterIndex">indice della pagina dopo cui incollare; −1 = all'inizio</param>
    public async Task PastePagesAtAsync(int afterIndex)
    {
        var clip = _pageClipboard;
        if (clip == null || !File.Exists(clip.File) || !CanEditPages || _view == null) return;
        try
        {
            afterIndex = Math.Clamp(afterIndex, -1, Pages.Count - 1);
            ClearPageSelection();
            // si lavora su una copia: lo stesso contenuto può essere incollato più volte
            var temp = AppPaths.NewTempFile("paste");
            File.Copy(clip.File, temp, true);
            try
            {
                await InsertCopiesAsync(L.T("Incolla pagine…"), temp, clip.Pages, afterIndex);
            }
            finally
            {
                TryDeleteTemp(temp);
            }
            ShowStatus(clip.Pages.Count == 1 ? L.T("Pagina incollata") : L.T("Incollate {0} pagine", clip.Pages.Count));
        }
        catch (Exception ex)
        {
            AppPaths.Log("Incolla pagine fallito: " + ex);
            _view.ShowError(L.T("Incolla non riuscito:\n{0}", ex.Message));
        }
    }
}
