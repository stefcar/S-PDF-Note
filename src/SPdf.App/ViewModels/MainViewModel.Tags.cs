using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SPdf.App.Ink;
using SPdf.App.Services;
using SPdf.Core.Annotations;
using SPdf.Core.Settings;
using SPdf.Core;

namespace SPdf.App.ViewModels;

/// <summary>Un #tag trovato nel documento.</summary>
public sealed partial class TagChip : ObservableObject
{
    public required string Name { get; init; }
    public int Count { get; set; }
    public string Label => $"{Name}  {Count}";

    [ObservableProperty] private bool _isActive;
}

/// <summary>#tag scritti a mano o nelle annotazioni: raccolti, filtrabili e cercabili.</summary>
public sealed partial class MainViewModel
{
    private static readonly Regex TagRegex = new(@"#\s?([\p{L}\p{N}][\p{L}\p{N}_\-]{1,40})", RegexOptions.Compiled);

    public ObservableCollection<TagChip> Tags { get; } = new();
    public bool HasTags => Tags.Count > 0;

    private string? _activeTag;

    /// <summary>Tag attivo che filtra l'elenco delle annotazioni (null = nessuno).</summary>
    public string? ActiveTag => _activeTag;

    public static IEnumerable<string> FindTags(string? text)
    {
        if (string.IsNullOrEmpty(text)) yield break;
        foreach (Match m in TagRegex.Matches(text))
            yield return "#" + m.Groups[1].Value.ToLowerInvariant();
    }

    /// <summary>Testo di un'annotazione usato per i tag e il filtro.</summary>
    private static string TagText(PageAnnotation a) => a switch
    {
        MarkupAnnotation m => m.Text ?? "",
        NoteAnnotation n => n.Text,
        TextBoxAnnotation t => t.Text,
        ShapeAnnotation s => s.Text ?? "",
        StampAnnotation st => st.Title + " " + st.Subtitle,
        _ => "",
    };

    /// <summary>Ricalcola i tag (la scrittura a mano conta solo se già letta).</summary>
    public void RefreshTags()
    {
        var counts = new Dictionary<string, int>();
        void Add(string? text)
        {
            foreach (var t in FindTags(text)) counts[t] = counts.GetValueOrDefault(t) + 1;
        }
        foreach (var page in Pages)
        {
            foreach (var a in page.Annotations) Add(TagText(a));
            if (page.InkWords is { Count: > 0 } words) Add(Handwriting.ToText(words));
        }
        Tags.Clear();
        foreach (var (name, count) in counts.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key))
            Tags.Add(new TagChip { Name = name, Count = count, IsActive = name == _activeTag });
        if (_activeTag != null && !counts.ContainsKey(_activeTag)) _activeTag = null;
        OnPropertyChanged(nameof(HasTags));
        OnPropertyChanged(nameof(ActiveTag));
    }

    private IAsyncRelayCommand? _scanTagsCommand;
    private IRelayCommand<TagChip>? _tagClickCommand;

    /// <summary>Legge la scrittura di tutte le pagine e raccoglie i tag.</summary>
    public IAsyncRelayCommand ScanTagsCommand => _scanTagsCommand ??= new AsyncRelayCommand(async () =>
    {
        var todo = Pages.Where(p => p.Strokes.Count > 0 && p.InkWords == null).ToList();
        try
        {
            for (var i = 0; i < todo.Count; i++)
            {
                SetBusy(L.T("Lettura della scrittura {0}/{1}…", i + 1, todo.Count));
                todo[i].InkWords = await Handwriting.RecognizeAsync(todo[i].Strokes.Select(InkTools.ToData).ToList());
            }
        }
        catch (Exception ex)
        {
            AppPaths.Log("Lettura dei tag non riuscita: " + ex.Message);
            ShowStatus(L.T("Riconoscimento della scrittura non disponibile"));
        }
        finally { ClearBusy(); }
        RefreshTags();
        ShowStatus(Tags.Count == 0 ? L.T("Nessun #tag trovato: scrivi ad esempio #dafare o #verifica") : L.T("{0} tag trovati", Tags.Count));
    });

    /// <summary>Attiva/disattiva un tag: filtra le annotazioni e cerca il tag nella pagina e nella scrittura.</summary>
    public IRelayCommand<TagChip> TagClickCommand => _tagClickCommand ??= new RelayCommand<TagChip>(chip =>
    {
        if (chip == null) return;
        _activeTag = _activeTag == chip.Name ? null : chip.Name;
        foreach (var t in Tags) t.IsActive = t.Name == _activeTag;
        OnPropertyChanged(nameof(ActiveTag));
        RefreshAnnotationList();
        if (_activeTag != null)
        {
            SearchText = _activeTag;
            SearchCommand.Execute(null);
        }
        else ClearSearchCommand.Execute(null);
    });

    private bool MatchesActiveTag(PageAnnotation a) =>
        _activeTag == null || FindTags(TagText(a)).Contains(_activeTag);
}
