using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.Input;
using SPdf.Core.Settings;
using SPdf.Core;

namespace SPdf.App.ViewModels;

/// <summary>Una voce del navigatore della cartella dei blocchi appunti.</summary>
public sealed record FolderEntry(string Name, string FullPath, bool IsFolder, string Info);

/// <summary>Navigatore della cartella dei blocchi appunti nella schermata iniziale.</summary>
public sealed partial class MainViewModel
{
    public ObservableCollection<FolderEntry> NotebookEntries { get; } = new();

    private string? _browsePath;

    /// <summary>Cartella mostrata (dentro la cartella dei blocchi appunti).</summary>
    public string BrowsePath => _browsePath ?? NotebookFolderPath;

    /// <summary>Percorso leggibile: Blocchi appunti › Cantieri › 406.</summary>
    public string BrowseBreadcrumb
    {
        get
        {
            var root = NotebookFolderPath.TrimEnd('\\');
            var rel = Path.GetRelativePath(root, BrowsePath);
            var name = Path.GetFileName(root);
            return rel == "." ? name : name + " › " + rel.Replace("\\", " › ");
        }
    }

    public bool CanBrowseUp => !string.Equals(Path.GetFullPath(BrowsePath).TrimEnd('\\'),
        Path.GetFullPath(NotebookFolderPath).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    public bool HasNotebookEntries => NotebookEntries.Count > 0;

    public void RefreshNotebookBrowser()
    {
        NotebookEntries.Clear();
        try
        {
            if (_browsePath != null && !Directory.Exists(_browsePath)) _browsePath = null;
            if (_browsePath == null) EnsureNotebookFolder();
            var dir = new DirectoryInfo(BrowsePath);
            if (dir.Exists)
            {
                foreach (var d in dir.EnumerateDirectories().Where(d => (d.Attributes & FileAttributes.Hidden) == 0)
                             .OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase))
                {
                    int n;
                    try { n = d.EnumerateFiles("*.pdf").Count(); } catch { n = 0; }
                    NotebookEntries.Add(new FolderEntry(d.Name, d.FullName, true, n == 1 ? L.T("1 blocco") : L.T("{0} blocchi", n)));
                }
                foreach (var f in dir.EnumerateFiles("*.pdf").OrderByDescending(f => f.LastWriteTime))
                    NotebookEntries.Add(new FolderEntry(Path.GetFileNameWithoutExtension(f.Name), f.FullName, false,
                        "Modificato " + f.LastWriteTime.ToString("d MMM yyyy HH:mm", System.Globalization.CultureInfo.GetCultureInfo("it-IT"))));
            }
        }
        catch (Exception ex)
        {
            AppPaths.Log("Cartella dei blocchi appunti non leggibile: " + ex.Message);
        }
        OnPropertyChanged(nameof(BrowsePath));
        OnPropertyChanged(nameof(BrowseBreadcrumb));
        OnPropertyChanged(nameof(CanBrowseUp));
        OnPropertyChanged(nameof(HasNotebookEntries));
    }

    private IAsyncRelayCommand<FolderEntry>? _browseEntryCommand;
    private IRelayCommand? _browseUpCommand, _newNotebookFolderCommand, _browseHomeCommand;

    public IAsyncRelayCommand<FolderEntry> BrowseEntryCommand => _browseEntryCommand ??= new AsyncRelayCommand<FolderEntry>(async e =>
    {
        if (e == null) return;
        if (e.IsFolder)
        {
            _browsePath = e.FullPath;
            RefreshNotebookBrowser();
        }
        else await OpenFromUserAsync(e.FullPath);
    });

    public IRelayCommand BrowseUpCommand => _browseUpCommand ??= new RelayCommand(() =>
    {
        if (!CanBrowseUp) return;
        _browsePath = Path.GetDirectoryName(Path.GetFullPath(BrowsePath).TrimEnd('\\'));
        RefreshNotebookBrowser();
    });

    public IRelayCommand BrowseHomeCommand => _browseHomeCommand ??= new RelayCommand(() =>
    {
        _browsePath = null;
        RefreshNotebookBrowser();
    });

    public IRelayCommand NewNotebookFolderCommand => _newNotebookFolderCommand ??= new RelayCommand(() =>
    {
        if (_view == null) return;
        var name = _view.AskText(L.T("Nuova cartella"), L.T("Nome della cartella in ") + BrowseBreadcrumb, "")?.Trim();
        if (string.IsNullOrEmpty(name)) return;
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            _view.ShowError(L.T("Il nome contiene caratteri non ammessi (\\ / : * ? \" < > |)."));
            return;
        }
        try
        {
            Directory.CreateDirectory(Path.Combine(BrowsePath, name));
            RefreshNotebookBrowser();
        }
        catch (Exception ex) { _view.ShowError(L.T("Impossibile creare la cartella: ") + ex.Message); }
    });

    /// <summary>Cartella proposta al primo salvataggio di un nuovo blocco: quella che si sta sfogliando.</summary>
    public string NotebookSaveFolder => Directory.Exists(BrowsePath) ? BrowsePath : NotebookFolderPath;
}
