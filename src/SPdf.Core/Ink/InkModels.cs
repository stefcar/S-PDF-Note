namespace SPdf.Core.Ink;

/// <summary>Tipo di penna. Determina resa a schermo e aspetto grafico nel PDF.</summary>
public enum PenKind
{
    Ballpoint = 0,
    Fountain = 1,
    Pencil = 2,
    Marker = 3,
    Highlighter = 4,
}

/// <summary>Punto di un tratto in coordinate di visualizzazione della pagina (punti PDF, origine in alto a sinistra).</summary>
public readonly record struct InkPoint(float X, float Y, float Pressure);

/// <summary>
/// Tratto a mano libera indipendente da WPF. Le coordinate sono in punti (1/72"),
/// riferite alla pagina così come viene mostrata (rotazione già applicata), origine in alto a sinistra.
/// </summary>
public sealed class InkStrokeData
{
    public PenKind Kind { get; set; } = PenKind.Ballpoint;

    /// <summary>Colore ARGB (0xAARRGGBB).</summary>
    public uint Color { get; set; } = 0xFF1F2B5B;

    /// <summary>Larghezza della punta in punti.</summary>
    public float Width { get; set; } = 1.5f;

    /// <summary>Altezza della punta in punti (diversa dalla larghezza per stilografica ed evidenziatore).</summary>
    public float Height { get; set; } = 1.5f;

    /// <summary>True se lo spessore non varia con la pressione.</summary>
    public bool IgnorePressure { get; set; }

    /// <summary>True per i tratti raddrizzati (linea).</summary>
    public bool IsStraight { get; set; }

    public List<InkPoint> Points { get; set; } = new();

    [System.Text.Json.Serialization.JsonIgnore] public byte Alpha => (byte)(Color >> 24);
    [System.Text.Json.Serialization.JsonIgnore] public byte R => (byte)(Color >> 16);
    [System.Text.Json.Serialization.JsonIgnore] public byte G => (byte)(Color >> 8);
    [System.Text.Json.Serialization.JsonIgnore] public byte B => (byte)Color;

    /// <summary>
    /// Fattore di spessore dovuto alla pressione, identico a quello usato da WPF
    /// (mappa la pressione 0..1 sull'intervallo 0,25..1,75).
    /// </summary>
    public static float PressureFactor(float pressure) => 1.5f * Math.Clamp(pressure, 0f, 1f) + 0.25f;
}
