using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SPdf.Core;

/// <summary>
/// Testi nella lingua scelta. L'italiano è scritto nei sorgenti e fa da chiave; le altre lingue stanno in
/// Lingue\xx.json accanto al programma, un file per lingua: "testo italiano": "traduzione".
/// La lingua si imposta una volta all'avvio (prima di creare qualunque finestra); il cambio vale dal riavvio.
/// </summary>
public static class L
{
    public static readonly (string Code, string Name)[] Available =
        [("it", "Italiano"), ("en", "English"), ("es", "Español"), ("fr", "Français"), ("de", "Deutsch")];

    public static string Folder { get; set; } = Path.Combine(AppContext.BaseDirectory, "Lingue");

    /// <summary>Lingua e formati di Windows, letti prima di cambiarli.</summary>
    private static readonly CultureInfo SystemUi = CultureInfo.CurrentUICulture, SystemFormats = CultureInfo.CurrentCulture;

    public static string Current { get; private set; } = "it";
    public static CultureInfo Culture { get; private set; } = CultureInfo.GetCultureInfo("it-IT");
    public static bool IsItalian => Current == "it";

    private static Dictionary<string, string> _texts = new();
    private static List<(Regex Pattern, string Translation)> _patterns = new();
    private static readonly Dictionary<string, string> Cache = new();

    public static bool Exists(string? code) => Available.Any(l => l.Code == code);

    /// <summary>Lingua di Windows se è tra quelle disponibili, altrimenti inglese.</summary>
    public static string FromWindows => Exists(SystemUi.TwoLetterISOLanguageName) ? SystemUi.TwoLetterISOLanguageName : "en";

    /// <summary>Nome della lingua per Windows (riconoscimento della scrittura, OCR): "it-IT", "en-US"…</summary>
    public static string WindowsTag => WindowsTagOf(Current);

    public static string WindowsTagOf(string code) => code switch
    {
        "it" => "it-IT", "es" => "es-ES", "fr" => "fr-FR", "de" => "de-DE",
        _ => SystemUi.TwoLetterISOLanguageName == "en" ? SystemUi.Name : "en-US",
    };

    /// <param name="choice">"auto" (o vuoto) per la lingua di Windows, altrimenti il codice di una lingua</param>
    public static void Set(string? choice)
    {
        var c = Exists(choice) ? choice! : FromWindows;
        _texts = c == "it" ? new() : Read(Path.Combine(Folder, c + ".json"));
        _patterns = new();
        Cache.Clear();
        foreach (var (k, v) in _texts)
        {
            if (!k.Contains('{') || !Regex.IsMatch(k, @"\{\d")) continue;
            // "Pagina {0} di {1}" → riconosce anche testi già composti (messaggi creati altrove)
            var rx = "^" + Regex.Replace(Regex.Escape(k), @"\\\{(\d+)(?:[^}]*)\}", m => $"(?<p{m.Groups[1].Value}>.*?)") + "$";
            try { _patterns.Add((new Regex(rx, RegexOptions.Singleline | RegexOptions.CultureInvariant), v)); }
            catch (ArgumentException) { /* chiave ripetuta: si salta */ }
        }
        Current = c;
        Culture = SystemFormats.TwoLetterISOLanguageName == c
            ? SystemFormats
            : CultureInfo.GetCultureInfo(c switch { "it" => "it-IT", "es" => "es-ES", "fr" => "fr-FR", "de" => "de-DE", _ => "en-GB" });
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = Culture;
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = Culture;
    }

    private static Dictionary<string, string> Read(string file)
    {
        try { return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file)) ?? new(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new(); } // resta l'italiano
    }

    /// <summary>Traduce un testo scritto in italiano nei sorgenti; con valori, è un formato come string.Format.</summary>
    public static string T(string it, params object?[] values)
    {
        var t = _texts.Count == 0 ? it : _texts.GetValueOrDefault(it) ?? it;
        if (values.Length == 0) return t;
        try { return string.Format(Culture, t, values); }
        catch (FormatException)
        {
            try { return string.Format(Culture, it, values); } catch (FormatException) { return it; }
        }
    }

    /// <summary>
    /// Traduce un testo già pronto (es. un'etichetta letta da un'interfaccia): prima per intero, poi riconoscendo
    /// i testi composti con valori ("Pagina 3 di 10"), infine traducendo l'inizio ("Errore:\n…").
    /// </summary>
    public static string Translate(string? text, bool allowPrefix = true)
    {
        if (string.IsNullOrEmpty(text) || _texts.Count == 0) return text ?? "";
        if (_texts.TryGetValue(text, out var exact)) return exact;
        lock (Cache)
        {
            if (Cache.TryGetValue(text, out var cached)) return cached;
            var result = TranslateComposed(text, allowPrefix);
            if (Cache.Count > 5000) Cache.Clear();
            Cache[text] = result;
            return result;
        }
    }

    private static string TranslateComposed(string text, bool allowPrefix)
    {
        foreach (var (rx, tr) in _patterns)
        {
            var m = rx.Match(text);
            if (!m.Success) continue;
            return Regex.Replace(tr, @"\{(\d+)(?:[^}]*)\}", x => m.Groups["p" + x.Groups[1].Value] is { Success: true } g ? g.Value : x.Value);
        }
        if (!allowPrefix) return text;
        // inizio noto seguito da un dettaglio (tipicamente il messaggio di un errore)
        var best = "";
        foreach (var k in _texts.Keys)
            if (k.Length > best.Length && k.Length >= 8 && text.StartsWith(k, StringComparison.Ordinal) && (k.EndsWith(' ') || k.EndsWith('\n') || k.EndsWith(':') || k.EndsWith('('))) best = k;
        if (best.Length > 0) return _texts[best] + text[best.Length..];
        return text;
    }
}
