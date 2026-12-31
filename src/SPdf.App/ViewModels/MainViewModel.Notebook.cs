using System.Collections.ObjectModel;
using System.Windows.Ink;
using System.Windows.Media;
using CommunityToolkit.Mvvm.Input;
using SPdf.App.Ink;
using SPdf.Core.Settings;
using SPdf.Core;

namespace SPdf.App.ViewModels;

/// <summary>Penna preferita mostrata nella barra.</summary>
public sealed class FavoriteItem
{
    public required FavoritePen Pen { get; init; }
    public Brush Brush => new SolidColorBrush(InkTools.ToColor(Pen.Color));
    public double Dot => Math.Clamp(6 + Pen.Width * 1.2, 8, 20);
    public string Tip => L.T("{0} · spessore {1:0.#} (tasto destro per toglierla)", ToolName(Pen.Tool), Pen.Width);

    public static string ToolName(ToolKind t) => t switch
    {
        ToolKind.Fountain => L.T("Stilografica"),
        ToolKind.Pencil => L.T("Matita"),
        ToolKind.Marker => L.T("Pennarello"),
        ToolKind.Highlighter => L.T("Evidenziatore"),
        ToolKind.Line => L.T("Linea"),
        _ => L.T("Penna"),
    };
}

/// <summary>Quaderni: penne preferite, pagine infinite, forme riconosciute, righello.</summary>
public sealed partial class MainViewModel
{
    public ObservableCollection<FavoriteItem> Favorites { get; } = new();

    private bool _favoritesLoaded;

    private void EnsureFavorites()
    {
        if (_favoritesLoaded) return;
        _favoritesLoaded = true;
        foreach (var f in Settings.FavoritePens) Favorites.Add(new FavoriteItem { Pen = f });
    }

    private IRelayCommand? _addFavoriteCommand;
    public IRelayCommand AddFavoriteCommand => _addFavoriteCommand ??= new RelayCommand(() =>
    {
        EnsureFavorites();
        if (!IsInkTool) return;
        if (Favorites.Count >= 10)
        {
            ShowStatus(L.T("Al massimo 10 penne preferite: togline una con il tasto destro"));
            return;
        }
        var pen = new FavoritePen { Tool = _tool, Color = _currentColor, Width = _currentWidth };
        Settings.FavoritePens.Add(pen);
        Favorites.Add(new FavoriteItem { Pen = pen });
        Settings.Save();
        ShowStatus(L.T("Aggiunta ai preferiti: {0}", FavoriteItem.ToolName(pen.Tool)));
    });

    private IRelayCommand<FavoriteItem>? _useFavoriteCommand;
    public IRelayCommand<FavoriteItem> UseFavoriteCommand => _useFavoriteCommand ??= new RelayCommand<FavoriteItem>(f =>
    {
        if (f == null) return;
        Tool = f.Pen.Tool;
        CurrentColor = f.Pen.Color;
        CurrentWidth = f.Pen.Width;
    });

    public void RemoveFavorite(FavoriteItem f)
    {
        Favorites.Remove(f);
        Settings.FavoritePens.Remove(f.Pen);
        Settings.Save();
    }

    // ------------------------------------------------------------------ forme riconosciute

    public bool RecognizeShapes
    {
        get => Settings.RecognizeShapes;
        set
        {
            if (Settings.RecognizeShapes == value) return;
            Settings.RecognizeShapes = value;
            SpdfInkCanvas.RecognizeShapes = value;
            OnPropertyChanged();
            ShowStatus(value ? L.T("Forme automatiche: cerchi, rettangoli, triangoli e linee diventano precisi") : L.T("Forme automatiche disattivate"));
        }
    }

    // ------------------------------------------------------------------ righello

    private bool _showRuler;
    public bool ShowRuler
    {
        get => _showRuler;
        set
        {
            if (!SetProperty(ref _showRuler, value)) return;
            if (value) ShowStatus(L.T("Righello: trascinalo con un dito, ruotalo con due. Scrivi lungo il bordo per una linea dritta"));
        }
    }

    // ------------------------------------------------------------------ pagine infinite

    private bool _autoAdding;

    /// <summary>Un tratto nuovo: nei quaderni, scrivendo in fondo all'ultima pagina se ne aggiunge un'altra.</summary>
    internal void OnStrokeAdded(PageViewModel page, Stroke stroke)
    {
        if (!Settings.AutoAddPage || _autoAdding || PageLocked || Session?.Template == null || IsReadOnly) return;
        if (page.Index != Pages.Count - 1) return;
        var b = stroke.GetBounds();
        if (b.Bottom < page.HeightPt * 0.82) return;
        _autoAdding = true;
        System.Windows.Application.Current.Dispatcher.BeginInvoke(async () =>
        {
            try
            {
                await InsertBlankPageAsync(page, quiet: true);
                ShowStatus(L.T("Nuova pagina aggiunta in fondo"));
            }
            finally
            {
                _autoAdding = false;
            }
        }, System.Windows.Threading.DispatcherPriority.Background);
    }

    // ------------------------------------------------------------------ blocchi appunti

    /// <summary>Cartella dei blocchi appunti: quella delle impostazioni, altrimenti Documenti\Blocchi appunti.</summary>
    public string NotebookFolderPath => string.IsNullOrWhiteSpace(Settings.NotebookFolder)
        ? DefaultNotebookFolder
        : Settings.NotebookFolder;

    public static string DefaultNotebookFolder =>
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Blocchi appunti");

    /// <summary>Crea la cartella se manca; null se non è utilizzabile (es. disco scollegato).</summary>
    public string? EnsureNotebookFolder()
    {
        try
        {
            System.IO.Directory.CreateDirectory(NotebookFolderPath);
            return NotebookFolderPath;
        }
        catch (Exception ex)
        {
            AppPaths.Log("Cartella dei blocchi appunti non disponibile: " + ex.Message);
            return null;
        }
    }

    /// <summary>Blocchi appunti modificati di recente (i PDF della cartella, anche nelle sottocartelle).</summary>
    public ObservableCollection<string> RecentNotebooks { get; } = new();

    public void RefreshRecentNotebooks()
    {
        RecentNotebooks.Clear();
        try
        {
            var dir = NotebookFolderPath;
            if (!System.IO.Directory.Exists(dir)) return;
            var files = new System.IO.DirectoryInfo(dir)
                .EnumerateFiles("*.pdf", new System.IO.EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true })
                .OrderByDescending(f => f.LastWriteTime)
                .Take(8);
            foreach (var f in files) RecentNotebooks.Add(f.FullName);
        }
        catch (Exception ex)
        {
            AppPaths.Log("Elenco dei blocchi appunti non leggibile: " + ex.Message);
        }
    }

    private IAsyncRelayCommand? _openNotebookCommand;

    /// <summary>Apri blocco appunti: la finestra parte dalla cartella dei blocchi appunti.</summary>
    public IAsyncRelayCommand OpenNotebookCommand => _openNotebookCommand ??= new AsyncRelayCommand(async () =>
    {
        if (_view == null) return;
        var folder = EnsureNotebookFolder() ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var path = _view.AskOpenNotebook(folder);
        if (path != null) await OpenFromUserAsync(path);
    });
}
