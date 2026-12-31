using System.Windows;
using SPdf.Core.Documents;
using SPdf.Core;

namespace SPdf.App.ViewModels;

/// <summary>
/// Selezione di più pagine nelle miniature (Maiusc = intervallo, Ctrl = aggiungi/togli) e operazioni di gruppo.
/// Ogni operazione di gruppo è un solo passo di Annulla.
/// </summary>
public sealed partial class MainViewModel
{
    private PageViewModel? _selectionAnchor;
    private bool _pageSelectMode;

    public IReadOnlyList<PageViewModel> SelectedPages => Pages.Where(p => p.IsSelected).ToList();
    public int SelectedPageCount => Pages.Count(p => p.IsSelected);
    public bool HasPageSelection => SelectedPageCount > 0;
    public string PageSelectionText => SelectedPageCount == 1 ? L.T("1 pagina selezionata") : L.T("{0} pagine selezionate", SelectedPageCount);

    /// <summary>Modalità selezione (per penna e dito): ogni tocco aggiunge o toglie una pagina.</summary>
    public bool PageSelectMode
    {
        get => _pageSelectMode;
        set
        {
            if (!SetProperty(ref _pageSelectMode, value)) return;
            if (!value) ClearPageSelection();
            else ShowStatus(L.T("Tocca le miniature per selezionare o deselezionare le pagine"));
        }
    }

    internal void OnPageSelectionChanged()
    {
        OnPropertyChanged(nameof(SelectedPageCount));
        OnPropertyChanged(nameof(HasPageSelection));
        OnPropertyChanged(nameof(PageSelectionText));
    }

    public void ClearPageSelection()
    {
        foreach (var p in Pages) p.IsSelected = false;
    }

    public void SelectAllPages()
    {
        foreach (var p in Pages) p.IsSelected = true;
    }

    /// <summary>Clic su una miniatura con i tasti premuti.</summary>
    public void ThumbnailClicked(PageViewModel page, bool shift, bool ctrl)
    {
        var current = Pages.Count > 0 ? Pages[Math.Clamp(CurrentPageIndex, 0, Pages.Count - 1)] : page;
        if (shift)
        {
            var anchor = _selectionAnchor ?? current;
            int a = Math.Min(anchor.Index, page.Index), b = Math.Max(anchor.Index, page.Index);
            if (!ctrl) ClearPageSelection();
            for (var i = a; i <= b; i++) Pages[i].IsSelected = true;
            return;
        }
        if (ctrl || _pageSelectMode)
        {
            // la prima volta entra nella selezione anche la pagina corrente
            if (!HasPageSelection && ctrl && current != page) current.IsSelected = true;
            page.IsSelected = !page.IsSelected;
            _selectionAnchor = page;
            return;
        }
        ClearPageSelection();
        _selectionAnchor = page;
        GoToPageCommand.Execute(page.Index);
    }

    /// <summary>Le pagine su cui agisce il menu: la selezione se la pagina ne fa parte, altrimenti solo lei.</summary>
    public IReadOnlyList<PageViewModel> PagesForMenu(PageViewModel page) =>
        page.IsSelected && SelectedPageCount > 1 ? SelectedPages : new[] { page };

    // ================================================================== operazioni di gruppo

    /// <summary>"1-3, 5": elenco compatto di pagine (indici in base 0).</summary>
    public static string FormatRanges(IEnumerable<int> indexes)
    {
        var list = indexes.Distinct().OrderBy(i => i).Select(i => i + 1).ToList();
        var parts = new List<string>();
        for (var i = 0; i < list.Count;)
        {
            var j = i;
            while (j + 1 < list.Count && list[j + 1] == list[j] + 1) j++;
            parts.Add(j > i ? $"{list[i]}-{list[j]}" : $"{list[i]}");
            i = j + 1;
        }
        return string.Join(", ", parts);
    }


    public async Task RotatePagesAsync(IReadOnlyList<PageViewModel> pages, int delta)
    {
        if (pages.Count == 0 || !CanEditPages) return;
        if (pages.Count == 1) { await RotatePageAsync(pages[0], delta); return; }
        var ops = pages.Select(p => (PageOp)new RotatePageOp(p.Index + 1, delta)).ToList();
        await RunPageOpsAsync(L.T("Rotazione di {0} pagine…", pages.Count), ops, Pages.ToList(),
            pages.Select(p => (p, delta)).ToList(), null);
    }

    public async Task DeletePagesAsync(IReadOnlyList<PageViewModel> pages)
    {
        if (pages.Count == 0 || !CanEditPages || _view == null) return;
        if (pages.Count == 1) { await DeletePageAsync(pages[0]); return; }
        if (pages.Count >= Pages.Count)
        {
            _view.ShowInfo(L.T("Il documento deve avere almeno una pagina: non puoi eliminarle tutte."));
            return;
        }
        if (_view.Ask(L.T("Eliminare {0} pagine ({1})?\n\nPuoi annullare con Ctrl+Z.", pages.Count, FormatRanges(pages.Select(p => p.Index))),
                MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;
        // dalla più alta alla più bassa: i numeri delle altre non cambiano
        var ops = pages.OrderByDescending(p => p.Index).Select(p => (PageOp)new DeletePageOp(p.Index + 1)).ToList();
        var order = Pages.Where(p => !pages.Contains(p)).ToList();
        var first = pages.Min(p => p.Index);
        ClearPageSelection();
        await RunPageOpsAsync(L.T("Eliminazione di {0} pagine…", pages.Count), ops, order,
            Array.Empty<(PageViewModel, int)>(), order[Math.Min(first, order.Count - 1)]);
    }

    /// <summary>Sposta il gruppo (in ordine) perché inizi alla posizione indicata del documento risultante.</summary>
    public async Task MovePagesAsync(IReadOnlyList<PageViewModel> pages, int targetStart)
    {
        if (pages.Count == 0 || !CanEditPages) return;
        var group = pages.OrderBy(p => p.Index).ToList();
        var rest = Pages.Where(p => !group.Contains(p)).ToList();
        targetStart = Math.Clamp(targetStart, 0, rest.Count);
        var desired = rest.Take(targetStart).Concat(group).Concat(rest.Skip(targetStart)).ToList();
        if (desired.SequenceEqual(Pages)) return;

        // operazioni di spostamento che portano dall'ordine attuale a quello voluto
        var sim = Pages.ToList();
        var ops = new List<PageOp>();
        for (var k = 0; k < desired.Count; k++)
        {
            var pos = sim.IndexOf(desired[k]);
            if (pos == k) continue;
            ops.Add(new MovePageOp(pos + 1, k + 1));
            sim.RemoveAt(pos);
            sim.Insert(k, desired[k]);
        }
        await RunPageOpsAsync(group.Count == 1 ? L.T("Spostamento pagina…") : L.T("Spostamento di {0} pagine…", group.Count), ops, desired,
            Array.Empty<(PageViewModel, int)>(), group[0]);
    }

    /// <summary>Una o più pagine vuote prima o dopo la pagina indicata.</summary>
    public async Task InsertBlankPageBeforeAsync(PageViewModel page)
    {
        if (!CanEditPages || Session == null) return;
        var order = Pages.ToList();
        var blank = new PageViewModel(this, page.Index, page.WidthPt, page.HeightPt);
        order.Insert(page.Index, blank);
        await RunPageOpsAsync(L.T("Inserimento pagina…"), new PageOp[] { new InsertBlankPageOp(page.Index, Session.Template) },
            order, Array.Empty<(PageViewModel, int)>(), blank);
    }
}
