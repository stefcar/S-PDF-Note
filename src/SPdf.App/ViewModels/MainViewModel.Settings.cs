using System.Windows;
using SPdf.Core;

namespace SPdf.App.ViewModels;

/// <summary>Funzioni legate alle impostazioni: autore delle annotazioni, file temporanei in uso.</summary>
public sealed partial class MainViewModel
{
    /// <summary>
    /// Imposta l'autore delle impostazioni su tutte le annotazioni di S-PDF del documento
    /// (i tratti a penna lo ricevono comunque al salvataggio). Si può annullare.
    /// </summary>
    public void SetMeAsAuthor()
    {
        if (_view == null || !HasDocument || IsReadOnly) return;
        var me = UserDisplayName;
        var others = Pages.SelectMany(p => p.Annotations).Count(a => a.Author != me);
        if (others == 0)
        {
            ShowStatus(L.T("Tutte le annotazioni hanno già \"{0}\" come autore (i tratti lo ricevono al salvataggio)", me));
            MarkDirty();
            return;
        }
        if (_view.Ask(L.T("Impostare \"{0}\" come autore di {1} annotazioni di questo documento?\n\nI tratti a penna lo riceveranno al prossimo salvataggio.", me, others),
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        foreach (var page in Pages)
        {
            if (page.Annotations.All(a => a.Author == me)) continue;
            page.ChangeAnnotations(() =>
            {
                foreach (var a in page.Annotations) a.Author = me;
            });
        }
        MarkDirty();
        ShowStatus(L.T("Autore impostato: {0}. Salva per applicarlo al file", me));
    }

    /// <summary>File temporanei da non cancellare (documento aperto).</summary>
    public IReadOnlyCollection<string> OpenWorkingPaths() =>
        Session == null ? Array.Empty<string>() : new[] { Session.WorkingPath };
}
