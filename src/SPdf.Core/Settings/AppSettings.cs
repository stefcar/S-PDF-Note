using System.Text.Json;
using System.Text.Json.Serialization;
using SPdf.Core.Annotations;
using SPdf.Core.Documents;

namespace SPdf.Core.Settings;

/// <summary>Strumenti della barra.</summary>
public enum ToolKind
{
    Hand = 0,
    Ballpoint = 1,
    Fountain = 2,
    Pencil = 3,
    Marker = 4,
    Highlighter = 5,
    Line = 6,
    Eraser = 7,
    Lasso = 8,
    Select = 9,
    Text = 10,
    Note = 11,
    TextBox = 12,
    Shape = 13,
    Stamp = 14,
    Measure = 15,
    Laser = 16,
}

/// <summary>Penna preferita della tavolozza personale.</summary>
public sealed class FavoritePen
{
    public ToolKind Tool { get; set; }
    public uint Color { get; set; }
    public double Width { get; set; }
}

public enum MeasureMode { Distance = 0, Perimeter = 1, Area = 2 }

public enum EraserMode
{
    Stroke = 0,
    Point = 1,
}

/// <summary>Funzione del tasto laterale della penna.</summary>
public enum BarrelAction
{
    StraightLine = 0,
    Eraser = 1,
    None = 2,
}

/// <summary>Zoom quando si apre un documento.</summary>
/// <summary>Tema dell'interfaccia.</summary>
public enum AppTheme { Light, Dark, System }

public enum InitialZoom
{
    FitWidth = 0,
    FitPage = 1,
    Actual = 2,
}

/// <summary>Colore e spessore ricordati per ogni strumento.</summary>
public sealed class ToolState
{
    public uint Color { get; set; }
    public double Width { get; set; }
}

/// <summary>Impostazioni salvate in Data\settings.json.</summary>
public sealed class AppSettings
{
    public Dictionary<ToolKind, ToolState> Tools { get; set; } = DefaultTools();

    public ToolKind LastTool { get; set; } = ToolKind.Ballpoint;

    public EraserMode EraserMode { get; set; } = EraserMode.Stroke;

    public double EraserSize { get; set; } = 12;

    public MarkupType LastMarkup { get; set; } = MarkupType.Highlight;
    public ShapeType LastShape { get; set; } = ShapeType.Rectangle;
    public bool ShapeFilled { get; set; }
    public double TextBoxFontSize { get; set; } = 12;

    /// <summary>Timbri personalizzati (testo o immagine).</summary>
    public List<StampTemplate> CustomStamps { get; set; } = new();

    public string? LastStampId { get; set; }

    /// <summary>Solo la penna disegna; il dito scorre la pagina.</summary>
    public bool PenOnly { get; set; } = true;

    public bool ShowThumbnails { get; set; } = true;

    public List<string> RecentFiles { get; set; } = new();

    public NewDocumentOptions LastNewDocument { get; set; } = new();

    // ------------------------------------------------------------ profilo

    /// <summary>Autore delle annotazioni e nome nei timbri. Vuoto = da rilevare al primo avvio.</summary>
    public string AuthorName { get; set; } = "";

    public string AuthorInitials { get; set; } = "";

    /// <summary>Formato di data e ora nei timbri e nelle note.</summary>
    public string DateFormat { get; set; } = "dd/MM/yyyy HH:mm";

    // ------------------------------------------------------------ penna e tocco

    /// <summary>Curva della pressione: &lt;1 tratto più spesso con poca pressione, &gt;1 serve premere di più.</summary>
    public double PressureCurve { get; set; } = 1.0;

    public BarrelAction BarrelAction { get; set; } = BarrelAction.StraightLine;

    /// <summary>Il retro della Surface Pen cancella.</summary>
    public bool EraserEnd { get; set; } = true;

    /// <summary>Levigatura del tratto: 0 nessuna, 1 leggera, 2 forte.</summary>
    public int Smoothing { get; set; } = 1;

    // ------------------------------------------------------------ visualizzazione

    /// <summary>Lingua dell'interfaccia: "auto" = come Windows, oppure it, en, es, fr, de. Vuoto = non ancora scelta.</summary>
    public string Language { get; set; } = "";

    /// <summary>Controlla all'avvio se c'è una versione nuova (una volta al giorno).</summary>
    public bool CheckUpdates { get; set; } = true;

    public DateTime LastUpdateCheck { get; set; }

    public InitialZoom InitialZoom { get; set; } = InitialZoom.FitWidth;

    /// <summary>Tema chiaro, scuro o come Windows (si applica al riavvio).</summary>
    public AppTheme Theme { get; set; } = AppTheme.Light;

    /// <summary>Pulsanti nascosti nella barra degli strumenti (chiavi di ToolbarItems).</summary>
    public List<string> HiddenToolbarItems { get; set; } = new();

    public bool ReopenLastDocument { get; set; }

    public int RecentCount { get; set; } = 12;

    // ------------------------------------------------------------ salvataggio

    public int RecoveryIntervalSeconds { get; set; } = 60;

    /// <summary>Copia .bak dell'originale prima di sovrascriverlo.</summary>
    public bool BackupOnSave { get; set; }

    /// <summary>Cartella proposta per salvare i nuovi quaderni (vuota = Documenti).</summary>
    public string NotebookFolder { get; set; } = "";

    // ------------------------------------------------------------ quaderni, penne preferite, misure

    /// <summary>Quaderni: quando scrivi in fondo all'ultima pagina se ne aggiunge una nuova.</summary>
    public bool AutoAddPage { get; set; }

    /// <summary>Versione delle impostazioni salvate, per aggiornare i valori predefiniti cambiati.</summary>
    /// <summary>Indicatore della penna sul foglio: 0 standard di Windows, 1 piccolo, 2 medio, 3 grande, 4 molto grande.</summary>
    public int PointerSize { get; set; } = 2;

    /// <summary>Puntatore laser: 0 punto, 1 scia (resta qualche secondo), 2 riflettore.</summary>
    public int LaserMode { get; set; }

    /// <summary>Colori personalizzati delle tavolozze: per tavolozza (strumento), colore di ogni posizione (0 = originale).</summary>
    public Dictionary<string, List<uint>> CustomPalettes { get; set; } = new();

    /// <summary>Ultimi colori personalizzati scelti (al massimo 8).</summary>
    public List<uint> RecentCustomColors { get; set; } = new();

    public int SettingsVersion { get; set; } = 3;

    public List<FavoritePen> FavoritePens { get; set; } = new();

    /// <summary>Forme disegnate a mano trasformate in forme pulite.</summary>
    public bool RecognizeShapes { get; set; }

    /// <summary>Scala delle misure: 1 : MeasureScale (es. 100 per 1:100).</summary>
    public double MeasureScale { get; set; } = 100;

    /// <summary>Unità delle misure: m, cm o mm.</summary>
    public string MeasureUnit { get; set; } = "m";

    public MeasureMode MeasureMode { get; set; } = MeasureMode.Distance;

    // ------------------------------------------------------------ incolla

    public int MaxPastePixels { get; set; } = 3000;

    public bool AutoLockPasted { get; set; }

    public double WindowWidth { get; set; } = 1400;
    public double WindowHeight { get; set; } = 900;
    public bool WindowMaximized { get; set; } = true;

    public static Dictionary<ToolKind, ToolState> DefaultTools() => new()
    {
        [ToolKind.Ballpoint] = new() { Color = 0xFF1F2B5B, Width = 0.8 },
        [ToolKind.Fountain] = new() { Color = 0xFF14213D, Width = 0.8 },
        [ToolKind.Pencil] = new() { Color = 0xFF3A3F4B, Width = 0.8 },
        [ToolKind.Marker] = new() { Color = 0xFFE5484D, Width = 4.0 },
        [ToolKind.Highlighter] = new() { Color = 0xFFFFD43B, Width = 14.0 },
        [ToolKind.Line] = new() { Color = 0xFFE5484D, Width = 0.8 },
        [ToolKind.Text] = new() { Color = 0xFFFFD43B, Width = 1 },
        [ToolKind.Note] = new() { Color = 0xFFFFD43B, Width = 1 },
        [ToolKind.TextBox] = new() { Color = 0xFF1F2B5B, Width = 12 },
        [ToolKind.Shape] = new() { Color = 0xFFE5484D, Width = 2.0 },
        [ToolKind.Measure] = new() { Color = 0xFF1F6FEB, Width = 1.2 },
        [ToolKind.Laser] = new() { Color = 0xFFFF2D2D, Width = 1 },
    };

    public void AddRecent(string path)
    {
        RecentFiles.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        RecentFiles.Insert(0, path);
        var max = Math.Clamp(RecentCount, 1, 30);
        if (RecentFiles.Count > max) RecentFiles.RemoveRange(max, RecentFiles.Count - max);
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(AppPaths.SettingsFile))
            {
                var json = File.ReadAllText(AppPaths.SettingsFile);
                var s = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (s != null)
                {
                    foreach (var (k, v) in DefaultTools())
                        s.Tools.TryAdd(k, v);
                    // versione 2: "pagine infinite" disattivata di default
                    if (!json.Contains("SettingsVersion", StringComparison.OrdinalIgnoreCase) || s.SettingsVersion < 2)
                    {
                        s.AutoAddPage = false;
                        s.SettingsVersion = 2;
                    }
                    // versione 3: penne e linea sottili (0,8) di default
                    if (s.SettingsVersion < 3)
                    {
                        foreach (var k in new[] { ToolKind.Ballpoint, ToolKind.Fountain, ToolKind.Pencil, ToolKind.Line })
                            if (s.Tools.TryGetValue(k, out var t)) t.Width = 0.8;
                        s.SettingsVersion = 3;
                    }
                    Current = s;
                    return s;
                }
            }
        }
        catch (Exception ex)
        {
            AppPaths.Log("Impostazioni non leggibili, uso i valori predefiniti: " + ex.Message);
        }
        return Current = new AppSettings();
    }

    /// <summary>Impostazioni in uso (per le parti che non ricevono l'istanza).</summary>
    [JsonIgnore]
    public static AppSettings Current { get; private set; } = new();

    public void Save()
    {
        try
        {
            var json = JsonSerializer.Serialize(this, JsonOptions);
            var tmp = AppPaths.SettingsFile + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, AppPaths.SettingsFile, true);
        }
        catch (Exception ex)
        {
            AppPaths.Log("Impossibile salvare le impostazioni: " + ex.Message);
        }
    }
}
