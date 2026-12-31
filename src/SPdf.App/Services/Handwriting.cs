using System.Numerics;
using SPdf.Core;
using SPdf.Core.Ink;
using SPdf.Core.Settings;
using WinInk = global::Windows.UI.Input.Inking;
using WinFoundation = global::Windows.Foundation;

namespace SPdf.App.Services;

/// <summary>Parola riconosciuta nella scrittura a mano, con il suo riquadro sulla pagina (punti).</summary>
public sealed record InkWord(string Text, PageRect Box, IReadOnlyList<string> Alternatives);

/// <summary>
/// Riconoscimento della scrittura a mano con il motore di Windows (Windows.UI.Input.Inking),
/// nella lingua del programma se il riconoscitore è installato. Usato per la ricerca negli appunti e per "Converti in testo".
/// </summary>
public static class Handwriting
{
    /// <summary>I punti PDF sono piccoli per il riconoscitore: si ingrandisce il tratto.</summary>
    private const float Scale = 2.5f;

    private static WinInk.InkRecognizerContainer? _container;
    private static string? _recognizerName;

    public static string? RecognizerName => _recognizerName;

    /// <summary>Parole con cui i riconoscitori di Windows indicano la propria lingua (il nome è scritto nella lingua stessa).</summary>
    private static string[] NameHints(string tag) => tag[..2] switch
    {
        "it" => new[] { "Ital" }, // no-L
        "es" => new[] { "Espa", "Spani" }, // no-L
        "fr" => new[] { "Fran", "French" }, // no-L
        "de" => new[] { "Deutsch", "German" }, // no-L
        _ => tag.Equals("en-GB", StringComparison.OrdinalIgnoreCase) ? new[] { "(UK)", "United Kingdom", "English" } : new[] { "(US)", "United States", "English" }, // no-L
    };

    private static WinInk.InkRecognizer? Find(IReadOnlyList<WinInk.InkRecognizer> all, string tag)
    {
        foreach (var hint in NameHints(tag))
        {
            var r = all.FirstOrDefault(x => x.Name.Contains(hint, StringComparison.OrdinalIgnoreCase));
            if (r != null) return r;
        }
        return null;
    }

    /// <summary>Vero se in Windows c'è il riconoscitore della scrittura per la lingua indicata ("it-IT"…).</summary>
    public static bool HasRecognizer(string tag)
    {
        try { return Find(new WinInk.InkRecognizerContainer().GetRecognizers(), tag) != null; }
        catch (Exception) { return false; }
    }

    private static WinInk.InkRecognizerContainer Container()
    {
        if (_container != null) return _container;
        var c = new WinInk.InkRecognizerContainer();
        try
        {
            // la lingua del programma; se manca, quella di Windows; altrimenti il primo disponibile
            var all = c.GetRecognizers();
            var chosen = Find(all, L.WindowsTag) ?? Find(all, System.Globalization.CultureInfo.InstalledUICulture.Name) ?? all.FirstOrDefault();
            if (chosen != null)
            {
                c.SetDefaultRecognizer(chosen);
                _recognizerName = chosen.Name;
            }
        }
        catch (Exception ex)
        {
            AppPaths.Log("Riconoscitori di scrittura non disponibili: " + ex.Message);
        }
        return _container = c;
    }

    /// <summary>Parole riconosciute (nell'ordine di lettura del riconoscitore). Va chiamato dal thread dell'interfaccia.</summary>
    public static async Task<List<InkWord>> RecognizeAsync(IEnumerable<InkStrokeData> strokes)
    {
        var words = new List<InkWord>();
        var builder = new WinInk.InkStrokeBuilder();
        var store = new WinInk.InkStrokeContainer();
        var any = false;
        foreach (var s in strokes)
        {
            if (s.Kind == PenKind.Highlighter || s.Points.Count < 2) continue;
            var pts = s.Points.Select(p => new WinInk.InkPoint(new WinFoundation.Point(p.X * Scale, p.Y * Scale), Math.Clamp(p.Pressure, 0.05f, 1f)));
            store.AddStroke(builder.CreateStrokeFromInkPoints(pts, Matrix3x2.Identity));
            any = true;
        }
        if (!any) return words;

        IReadOnlyList<WinInk.InkRecognitionResult> results;
        try
        {
            results = await Container().RecognizeAsync(store, WinInk.InkRecognitionTarget.All);
        }
        catch (Exception ex)
        {
            AppPaths.Log("Riconoscimento della scrittura non riuscito: " + ex.Message);
            return words;
        }

        foreach (var r in results)
        {
            var candidates = r.GetTextCandidates();
            if (candidates.Count == 0) continue;
            var b = r.BoundingRect;
            words.Add(new InkWord(candidates[0],
                new PageRect(b.X / Scale, b.Y / Scale, b.Width / Scale, b.Height / Scale),
                candidates.Skip(1).Take(4).ToList()));
        }
        return words;
    }

    /// <summary>Testo riconosciuto, con gli a capo dove le righe cambiano.</summary>
    public static string ToText(IReadOnlyList<InkWord> words)
    {
        if (words.Count == 0) return "";
        var sb = new System.Text.StringBuilder(words[0].Text);
        for (var i = 1; i < words.Count; i++)
        {
            var prev = words[i - 1].Box;
            var cur = words[i].Box;
            var newLine = cur.Y > prev.Y + prev.Height * 0.6 || cur.X < prev.X - prev.Height;
            sb.Append(newLine ? "\n" : " ").Append(words[i].Text);
        }
        return sb.ToString();
    }
}
