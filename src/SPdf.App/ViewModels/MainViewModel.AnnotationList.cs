using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using CommunityToolkit.Mvvm.Input;
using SPdf.Core.Annotations;
using SPdf.Core.Settings;
using SPdf.Core;

namespace SPdf.App.ViewModels;

/// <summary>Riga dell'elenco delle annotazioni.</summary>
public sealed class AnnotationRow
{
    public required PageViewModel Page { get; init; }
    public required PageAnnotation Annotation { get; init; }
    public required string Kind { get; init; }
    public required string Text { get; init; }
    public string Author => Annotation.Author ?? "";
    public string Info => L.T("Pag. {0} · {1}", Page.Number, Kind) + (string.IsNullOrEmpty(Author) ? "" : " · " + Author);
}

/// <summary>Elenco di tutte le annotazioni del documento, filtrabile ed esportabile.</summary>
public sealed partial class MainViewModel
{
    public ObservableCollection<AnnotationRow> AnnotationList { get; } = new();
    public ObservableCollection<string> AnnotationAuthors { get; } = new();

    public static IReadOnlyList<string> AnnotationKinds { get; } = new[]
    {
        L.T("Tutti i tipi"), L.T("Evidenziazioni"), L.T("Note"), L.T("Caselle di testo"), L.T("Forme"), L.T("Timbri e firme"), L.T("Immagini"),
    };

    private string _annotationAuthor = L.T("Tutti gli autori");
    public string AnnotationAuthorFilter
    {
        get => _annotationAuthor;
        set { if (SetProperty(ref _annotationAuthor, value ?? L.T("Tutti gli autori"))) RefreshAnnotationList(); }
    }

    private int _annotationKind;
    public int AnnotationKindFilter
    {
        get => _annotationKind;
        set { if (SetProperty(ref _annotationKind, value)) RefreshAnnotationList(); }
    }

    public string AnnotationCountText => AnnotationList.Count == 0 ? L.T("Nessuna annotazione") : L.T("{0} annotazioni", AnnotationList.Count);

    public static (string Kind, int Group, string Text) Describe(PageAnnotation a) => a switch
    {
        MarkupAnnotation m => (m.Type switch { MarkupType.Underline => L.T("Sottolineato"), MarkupType.StrikeOut => L.T("Barrato"), _ => L.T("Evidenziato") }, 1, m.Text ?? ""),
        NoteAnnotation n => (L.T("Nota"), 2, n.Text),
        TextBoxAnnotation t => (L.T("Casella di testo"), 3, t.Text),
        ShapeAnnotation s => (s.Type switch
        {
            ShapeType.Ellipse => L.T("Ellisse"), ShapeType.Line => L.T("Linea"), ShapeType.Arrow => L.T("Freccia"),
            ShapeType.Cloud => L.T("Nuvola"), ShapeType.Dimension => L.T("Quota"), ShapeType.Callout => L.T("Richiamo"), ShapeType.Marker => L.T("Marcatore"),
            _ => L.T("Rettangolo"),
        }, 4, s.Type == ShapeType.Dimension ? s.DimensionLabel : s.Text ?? ""),
        StampAnnotation { Kind: StampKind.Image } => (L.T("Immagine"), 6, ""),
        StampAnnotation { Kind: StampKind.Signature } st => (L.T("Firma"), 5, st.Title),
        StampAnnotation st => (L.T("Timbro"), 5, string.IsNullOrEmpty(st.Subtitle) ? st.Title : $"{st.Title} — {st.Subtitle}"),
        _ => (L.T("Annotazione"), 0, ""),
    };

    public void RefreshAnnotationList()
    {
        AnnotationList.Clear();
        var authors = new SortedSet<string>(StringComparer.CurrentCultureIgnoreCase);
        foreach (var page in Pages)
        {
            foreach (var a in page.Annotations.OrderBy(a => a.Bounds.Y).ThenBy(a => a.Bounds.X))
            {
                if (!string.IsNullOrEmpty(a.Author)) authors.Add(a.Author!);
                var (kind, group, text) = Describe(a);
                if (_annotationKind > 0 && group != _annotationKind) continue;
                if (_annotationAuthor != L.T("Tutti gli autori") && a.Author != _annotationAuthor) continue;
                if (!MatchesActiveTag(a)) continue;
                AnnotationList.Add(new AnnotationRow { Page = page, Annotation = a, Kind = kind, Text = text.Replace('\n', ' ').Trim() });
            }
        }
        var keep = _annotationAuthor;
        AnnotationAuthors.Clear();
        AnnotationAuthors.Add(L.T("Tutti gli autori"));
        foreach (var a in authors) AnnotationAuthors.Add(a);
        if (!AnnotationAuthors.Contains(keep)) _annotationAuthor = L.T("Tutti gli autori");
        OnPropertyChanged(nameof(AnnotationAuthorFilter));
        RefreshTags();
        OnPropertyChanged(nameof(AnnotationCountText));
    }

    /// <summary>Va alla pagina e seleziona l'annotazione.</summary>
    public void ShowAnnotation(AnnotationRow? row)
    {
        if (row == null || !Pages.Contains(row.Page)) return;
        GoToPage(row.Page.Index);
        if (row.Page.Annotations.Contains(row.Annotation))
        {
            Tool = ToolKind.Select;
            SelectAnnotation(row.Page, row.Annotation);
        }
    }

    private IRelayCommand? _exportAnnotationsCommand;
    public IRelayCommand ExportAnnotationsCommand => _exportAnnotationsCommand ??= new RelayCommand(ExportAnnotations);

    /// <summary>Elenco delle annotazioni (filtro attuale) in un file CSV per Excel.</summary>
    private void ExportAnnotations()
    {
        if (_view == null || Session == null) return;
        RefreshAnnotationList();
        var target = _view.AskSaveAny(L.T("Esporta elenco annotazioni"), Path.GetFileNameWithoutExtension(Session.DisplayName) + L.T(" - annotazioni.csv"));
        if (target == null) return;
        static string Q(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";
        var sb = new StringBuilder();
        sb.AppendLine(L.T("Pagina;Tipo;Autore;Data;Testo"));
        foreach (var r in AnnotationList)
            sb.AppendLine(string.Join(";", r.Page.Number, Q(r.Kind), Q(r.Author), Q(r.Annotation.Modified.ToString("dd/MM/yyyy HH:mm")), Q(r.Text)));
        try
        {
            // BOM UTF-8: Excel riconosce gli accenti
            File.WriteAllText(target, sb.ToString(), new UTF8Encoding(true));
            ShowStatus(L.T("Esportate {0} annotazioni", AnnotationList.Count));
        }
        catch (Exception ex)
        {
            _view.ShowError(L.T("Impossibile salvare: ") + ex.Message);
        }
    }

    public void SetBusyPublic(string text) => SetBusy(text);
    public void ClearBusyPublic() => ClearBusy();
}
