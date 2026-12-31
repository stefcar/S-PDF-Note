using System.Windows;
using System.Windows.Ink;
using CommunityToolkit.Mvvm.Input;
using SPdf.App.Ink;
using SPdf.App.Services;
using SPdf.Core;
using SPdf.Core.Annotations;

namespace SPdf.App.ViewModels;

/// <summary>Scrittura a mano: ricerca negli appunti e conversione in testo.</summary>
public sealed partial class MainViewModel
{
    /// <summary>Riconosce (una volta) la scrittura delle pagine e cerca il testo, anche su più parole vicine.</summary>
    private async Task<List<SearchHit>> SearchInkAsync(string query)
    {
        var hits = new List<SearchHit>();
        var pages = Pages.Where(p => p.Strokes.Count > 0).ToList();
        if (pages.Count == 0) return hits;
        var todo = pages.Where(p => p.InkWords == null).ToList();
        for (var i = 0; i < todo.Count; i++)
        {
            SearchStatus = todo.Count > 1 ? L.T("Lettura scrittura {0}/{1}…", i + 1, todo.Count) : L.T("Lettura scrittura…");
            var page = todo[i];
            page.InkWords = await Handwriting.RecognizeAsync(page.Strokes.Select(InkTools.ToData).ToList());
        }

        var q = Normalize(query);
        foreach (var page in pages)
        {
            var words = page.InkWords!;
            for (var i = 0; i < words.Count; i++)
            {
                var text = "";
                for (var j = i; j < Math.Min(words.Count, i + 6); j++)
                {
                    text = j == i ? Normalize(words[j].Text) : text + " " + Normalize(words[j].Text);
                    var alt = words[i].Alternatives.Any(a => Normalize(a).Contains(q));
                    if (text.Contains(q) || text.Replace("# ", "#").Contains(q) || (j == i && alt))
                    {
                        hits.Add(new SearchHit(page.Index, words.Skip(i).Take(j - i + 1).Select(w => w.Box).ToList()));
                        i = j;
                        break;
                    }
                    if (text.Length > q.Length + 40) break;
                }
            }
        }
        return hits;
    }

    private static string Normalize(string s) => s.Trim().ToLowerInvariant();

    private IAsyncRelayCommand? _inkToTextCommand;

    /// <summary>Tratti selezionati col lazo → casella di testo (il testo va anche negli appunti).</summary>
    public IAsyncRelayCommand InkToTextCommand => _inkToTextCommand ??= new AsyncRelayCommand(InkToTextAsync);

    private async Task InkToTextAsync()
    {
        if (_view == null || IsReadOnly) return;
        var sel = _view.SelectedInk();
        if (sel == null || sel.Value.Strokes.Count == 0)
        {
            ShowStatus(L.T("Seleziona prima la scrittura con il lazo"));
            return;
        }
        var (page, strokes) = sel.Value;
        SetBusy(L.T("Riconoscimento della scrittura…"));
        List<InkWord> words;
        try
        {
            words = await Handwriting.RecognizeAsync(strokes.Select(InkTools.ToData).ToList());
        }
        finally
        {
            ClearBusy();
        }
        if (words.Count == 0)
        {
            _view.ShowInfo(L.T("Non sono riuscito a leggere la scrittura selezionata.") +
                (Handwriting.RecognizerName == null ? L.T("\n\nIn Windows non risulta installato un riconoscitore della scrittura: aggiungilo da Impostazioni → Ora e lingua → Lingua (la tua lingua → Opzioni → Scrittura a mano).") : ""));
            return;
        }

        var text = Handwriting.ToText(words);
        var edited = _view.AskText(L.T("Testo riconosciuto"), L.T("Correggi se serve: diventerà una casella di testo al posto della scrittura."), text);
        if (string.IsNullOrWhiteSpace(edited)) return;

        var bounds = new StrokeCollection(strokes).GetBounds();
        var lineHeight = words.Average(w => w.Box.Height);
        var box = new TextBoxAnnotation
        {
            Rect = new PageRect(bounds.X, bounds.Y, Math.Max(80, bounds.Width), Math.Max(20, bounds.Height)),
            Text = edited.Trim(),
            FontSize = Math.Clamp(Math.Round(lineHeight * 0.75), 8, 36),
            Color = InkTools.ToArgb(strokes[0].DrawingAttributes.Color),
            Author = UserDisplayName,
        };
        _view.DeleteSelection();
        page.ChangeAnnotations(() => page.Annotations.Add(box));
        _view.SetClipboardText(edited.Trim());
        ShowStatus(L.T("Scrittura convertita in testo (copiato anche negli appunti)"));
    }
}
