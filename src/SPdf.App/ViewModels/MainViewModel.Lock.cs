using SPdf.Core;
namespace SPdf.App.ViewModels;

/// <summary>Blocca pagina: niente scorrimento o zoom accidentali mentre si scrive.</summary>
public sealed partial class MainViewModel
{
    private bool _pageLocked;

    /// <summary>
    /// Pagina bloccata: dita, rotellina, Ctrl+rotellina, strumento Mano, barre di scorrimento e
    /// pagina automatica non spostano più la vista. Miniature, numero di pagina, PagSu/PagGiù restano attivi.
    /// </summary>
    public bool PageLocked
    {
        get => _pageLocked;
        set
        {
            if (!SetProperty(ref _pageLocked, value)) return;
            OnPropertyChanged(nameof(PageLockText));
            ShowStatus(value ? L.T("Pagina bloccata: scorrimento e zoom disattivati") : L.T("Pagina sbloccata"));
        }
    }

    public string PageLockText => _pageLocked ? L.T("Pagina bloccata") : L.T("Blocca pagina");

    private DateTime _lockHintShown;

    /// <summary>Ricorda (non troppo spesso) che la pagina è bloccata.</summary>
    public void ShowLockHint()
    {
        if ((DateTime.Now - _lockHintShown).TotalSeconds < 3) return;
        _lockHintShown = DateTime.Now;
        ShowStatus(L.T("Pagina bloccata: tocca il lucchetto in basso per sbloccare"));
    }
}
