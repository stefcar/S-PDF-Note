using System.IO;
using SPdf.App.Services;
using SPdf.Core;
using SPdf.Core.Settings;

namespace SPdf.App.ViewModels;

/// <summary>Confronto del testo con un altro PDF: le differenze si scorrono come i risultati di una ricerca (F3).</summary>
public sealed partial class MainViewModel
{
    private sealed record Word(string Text, PageRect Box);

    /// <summary>Confronta pagina per pagina. Restituisce un riepilogo, o null se annullato.</summary>
    public async Task<string?> CompareWithAsync(string otherPath)
    {
        if (_view == null || Session == null) return null;
        string? password = null;
        byte[] bytes;
        try { bytes = await Task.Run(() => File.ReadAllBytes(otherPath)); }
        catch (Exception ex) { _view.ShowError(L.T("Impossibile leggere il file:\n") + ex.Message); return null; }

        IPdfRenderDocument? other = null;
        while (other == null)
        {
            try { other = _renderer.Open(bytes, password); }
            catch (PdfPasswordRequiredException ex)
            {
                password = _view.AskPassword(Path.GetFileName(otherPath), ex.WrongPassword);
                if (password == null) return null;
            }
        }

        SetBusy(L.T("Confronto dei documenti…"));
        try
        {
            var mine = Session.Renderer;
            var count = Math.Min(mine.PageCount, other.PageCount);
            var (hits, changedPages) = await Task.Run(() =>
            {
                var list = new List<SearchHit>();
                var pages = 0;
                for (var i = 0; i < count; i++)
                {
                    var a = Words(mine.GetChars(i));
                    var b = Words(other.GetChars(i));
                    var diff = Diff(a, b);
                    if (diff.Count == 0) continue;
                    pages++;
                    // riquadri vicini sulla stessa riga uniti in un solo risultato
                    foreach (var group in GroupByLine(diff)) list.Add(new SearchHit(i, group));
                }
                return (list, pages);
            });

            ShowResults(hits, hits.Count == 0 ? L.T("Nessuna differenza") : null);
            var name = Path.GetFileName(otherPath);
            var extra = mine.PageCount != other.PageCount
                ? L.T("\nAttenzione: questo documento ha {0} pagine, \"{1}\" ne ha {2} (confrontate le prime {3}).", mine.PageCount, name, other.PageCount, count)
                : "";
            return hits.Count == 0
                ? L.T("Il testo coincide con \"{0}\".{1}\n\n(Il confronto riguarda il testo, non disegni e immagini.)", name, extra)
                : L.T("Trovate {0} differenze in {1} pagine rispetto a \"{2}\": sono evidenziate in giallo; F3 / Maiusc+F3 per scorrerle.{3}", hits.Count, changedPages, name, extra);
        }
        finally
        {
            other.Dispose();
            ClearBusy();
        }
    }

    /// <summary>Mostra un elenco di riquadri come risultati navigabili (stessa grafica della ricerca).</summary>
    private void ShowResults(List<SearchHit> results, string? status)
    {
        foreach (var p in Pages) p.SearchRects.Clear();
        _searchResults = results;
        _searchIndex = -1;
        foreach (var hit in results)
        {
            var page = Pages[hit.PageIndex];
            foreach (var r in hit.Rects)
                page.SearchRects.Add(new HitRect { X = r.X, Y = r.Y, Width = r.Width, Height = r.Height });
        }
        if (results.Count > 0)
        {
            _searchIndex = 0;
            ShowSearchHit(0);
        }
        else SearchStatus = status ?? "";
    }

    private static List<Word> Words(IReadOnlyList<TextChar> chars)
    {
        var words = new List<Word>();
        var sb = new System.Text.StringBuilder();
        double l = 0, t = 0, r = 0, b = 0;
        void Flush()
        {
            if (sb.Length > 0) words.Add(new Word(sb.ToString(), new PageRect(l, t, r - l, b - t)));
            sb.Clear();
        }
        foreach (var c in chars)
        {
            if (char.IsWhiteSpace(c.Ch) || !c.HasBox)
            {
                Flush();
                continue;
            }
            if (sb.Length == 0) { l = c.Box.X; t = c.Box.Y; r = c.Box.X + c.Box.Width; b = c.Box.Y + c.Box.Height; }
            else
            {
                l = Math.Min(l, c.Box.X); t = Math.Min(t, c.Box.Y);
                r = Math.Max(r, c.Box.X + c.Box.Width); b = Math.Max(b, c.Box.Y + c.Box.Height);
            }
            sb.Append(c.Ch);
        }
        Flush();
        return words;
    }

    /// <summary>Parole di questo documento assenti nell'altro (sottosequenza comune più lunga).</summary>
    private static List<PageRect> Diff(List<Word> a, List<Word> b)
    {
        var result = new List<PageRect>();
        if (a.Count == 0) return result;
        if (b.Count == 0) return a.Select(w => w.Box).ToList();
        // pagine molto lunghe: confronto a blocchi per contenere la memoria
        if ((long)a.Count * b.Count > 16_000_000)
        {
            var setB = b.Select(w => w.Text).ToHashSet();
            return a.Where(w => !setB.Contains(w.Text)).Select(w => w.Box).ToList();
        }
        var n = a.Count;
        var m = b.Count;
        var lcs = new int[n + 1, m + 1];
        for (var i = n - 1; i >= 0; i--)
        for (var j = m - 1; j >= 0; j--)
            lcs[i, j] = a[i].Text == b[j].Text ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
        int x = 0, y = 0;
        while (x < n && y < m)
        {
            if (a[x].Text == b[y].Text) { x++; y++; }
            else if (lcs[x + 1, y] >= lcs[x, y + 1]) { result.Add(a[x].Box); x++; }
            else y++;
        }
        for (; x < n; x++) result.Add(a[x].Box);
        return result;
    }

    private static IEnumerable<List<PageRect>> GroupByLine(List<PageRect> rects)
    {
        var group = new List<PageRect>();
        foreach (var r in rects)
        {
            if (group.Count > 0)
            {
                var last = group[^1];
                var sameLine = Math.Abs(r.Y - last.Y) < Math.Max(r.Height, last.Height) * 0.5;
                if (!sameLine || r.X - (last.X + last.Width) > 40)
                {
                    yield return group;
                    group = new List<PageRect>();
                }
            }
            group.Add(r);
        }
        if (group.Count > 0) yield return group;
    }
}
