using System.IO;
using System.Windows;
using System.Windows.Ink;
using SPdf.Core;
using SPdf.Core.Annotations;
using SPdf.Core.Settings;
using SPdf.Writer;

namespace SPdf.App.ViewModels;

/// <summary>
/// Appiattimento: appunti e annotazioni diventano parte delle pagine (non più modificabili).
/// Sul documento si può annullare finché non si salva; la copia appiattita lascia intatto l'originale.
/// </summary>
public sealed partial class MainViewModel
{
    public async Task FlattenCopyAsync()
    {
        if (_view == null || Session == null) return;
        var target = _view.AskSaveFile(Path.GetFileNameWithoutExtension(Session.DisplayName) + L.T(" - appiattito.pdf"));
        if (target == null) return;
        SetBusy(L.T("Creazione della copia appiattita…"));
        string? temp = null;
        try
        {
            temp = await SaveFullCopyAsync();
            var pwd = Session.Password;
            var (n, before, after) = await Task.Run(() =>
            {
                var count = 0;
                PdfTools.Edit(temp!, pwd, doc => count = PdfTools.Flatten(doc, null));
                File.Copy(temp!, target, true);
                return (count, 0L, new FileInfo(target).Length);
            });
            ShowStatus(L.T("Salvata la copia appiattita \"{0}\" ({1} elementi resi parte delle pagine)", Path.GetFileName(target), n));
        }
        catch (Exception ex)
        {
            AppPaths.Log("Copia appiattita fallita: " + ex);
            _view.ShowError(L.T("Impossibile creare la copia appiattita:\n") + ex.Message);
        }
        finally
        {
            if (temp != null) TryDeleteTemp(temp);
            ClearBusy();
        }
    }

    /// <summary>Appiattisce la pagina indicata, o tutto il documento se page è null.</summary>
    public Task FlattenAsync(PageViewModel? page) => FlattenPagesAsync(page == null ? null : new[] { page });

    /// <summary>Appiattisce le pagine indicate, o tutto il documento se pages è null.</summary>
    public async Task FlattenPagesAsync(IReadOnlyList<PageViewModel>? pages)
    {
        if (_view == null || Session == null || IsReadOnly) return;
        var targets = pages?.ToList() ?? Pages.ToList();
        var withContent = targets.Where(p => p.Strokes.Count > 0 || p.Annotations.Count > 0).ToList();
        if (withContent.Count == 0)
        {
            ShowStatus(pages == null ? L.T("Il documento non ha appunti o annotazioni da appiattire") : L.T("Nessun appunto da appiattire nelle pagine scelte"));
            return;
        }
        var question = pages == null
            ? L.T("Rendere tutti gli appunti e le annotazioni parte integrante del documento?")
            : targets.Count == 1
                ? L.T("Rendere appunti e annotazioni della pagina {0} parte integrante della pagina?", targets[0].Number)
                : L.T("Rendere appunti e annotazioni delle {0} pagine selezionate parte integrante delle pagine?", targets.Count);
        if (_view.Ask(question + L.T("\n\nNon saranno più modificabili né cancellabili con la gomma, e la ricerca nella scrittura a mano non li troverà più. ") +
                      L.T("Puoi annullare con Ctrl+Z finché non salvi; dopo il salvataggio è definitivo.\n\nContinuare?"),
                MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;

        // contenuto in memoria delle pagine (stessi oggetti: l'annulla li rimette)
        var saved = withContent.Select(p => (Page: p, Strokes: p.Strokes.ToList(), Annotations: p.Annotations.ToList())).ToList();
        var indexes = targets.Select(p => p.Index).ToHashSet();
        var strokes = CollectStrokes().Where(kv => indexes.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value);
        var annots = CollectAnnotations().Where(kv => indexes.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value);
        var pageNumbers = indexes.Select(i => i + 1).ToHashSet();
        var author = UserDisplayName;
        var count = 0;

        var ok = await RunFileOpAsync(pages != null ? L.T("Appiattimento delle pagine…") : L.T("Appiattimento del documento…"),
            (path, pwd) =>
            {
                // 1) gli appunti in memoria vengono scritti nel file di lavoro, 2) poi appiattiti
                var tmp = path + ".flat";
                try
                {
                    _store.Save(new SaveRequest
                    {
                        SourcePath = path, TargetPath = tmp, Password = pwd, AppendMode = false,
                        Author = author, Strokes = strokes, Annotations = annots,
                    });
                    PdfTools.Edit(tmp, pwd, doc => count = PdfTools.Flatten(doc, pageNumbers));
                    File.Move(tmp, path, true);
                }
                finally
                {
                    if (File.Exists(tmp)) File.Delete(tmp);
                }
            },
            Pages.ToList(), Array.Empty<(PageViewModel, int)>(), null,
            onApply: () =>
            {
                using (Undo.Suspend())
                {
                    foreach (var s in saved)
                    {
                        var present = new StrokeCollection(s.Strokes.Where(x => s.Page.Strokes.Contains(x)));
                        if (present.Count > 0) s.Page.Strokes.Remove(present);
                        s.Page.Annotations.Clear();
                        s.Page.RaiseAnnotationsChanged();
                    }
                }
            },
            onRevert: () =>
            {
                using (Undo.Suspend())
                {
                    foreach (var s in saved)
                    {
                        var missing = new StrokeCollection(s.Strokes.Where(x => !s.Page.Strokes.Contains(x)));
                        if (missing.Count > 0) s.Page.Strokes.Add(missing);
                        s.Page.ReplaceAnnotations(s.Annotations);
                        s.Page.RaiseAnnotationsChanged();
                    }
                }
            });
        if (ok) ShowStatus(pages == null ? L.T("Documento appiattito ({0} elementi)", count) : targets.Count == 1 ? L.T("Pagina {0} appiattita", targets[0].Number) : L.T("{0} pagine appiattite", targets.Count));
    }
}
