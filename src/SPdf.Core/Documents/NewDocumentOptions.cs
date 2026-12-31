namespace SPdf.Core.Documents;

/// <summary>Sfondo delle pagine per appunti.</summary>
public enum PaperTemplate
{
    Blank = 0,
    Lines = 1,
    Grid = 2,
    Dots = 3,
}

public enum PaperFormat
{
    A4 = 0,
    A3 = 1,
}

public enum PaperOrientation
{
    Portrait = 0,
    Landscape = 1,
}

/// <summary>Opzioni per creare un nuovo PDF per appunti o aggiungere pagine.</summary>
public sealed record NewDocumentOptions(
    PaperTemplate Template = PaperTemplate.Lines,
    PaperFormat Format = PaperFormat.A4,
    PaperOrientation Orientation = PaperOrientation.Portrait,
    int PageCount = 1)
{
    /// <summary>Dimensioni della pagina in punti (larghezza, altezza).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public (float Width, float Height) PageSizePoints
    {
        get
        {
            var (w, h) = Format switch
            {
                PaperFormat.A3 => (842f, 1190f),
                _ => (595f, 842f),
            };
            return Orientation == PaperOrientation.Landscape ? (h, w) : (w, h);
        }
    }

    /// <summary>Serializzazione compatta salvata nelle informazioni del PDF.</summary>
    public string Serialize() => $"{(int)Template};{(int)Format};{(int)Orientation}";

    public static NewDocumentOptions? TryParse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var parts = value.Split(';');
        if (parts.Length < 3) return null;
        if (!int.TryParse(parts[0], out var t) || !int.TryParse(parts[1], out var f) || !int.TryParse(parts[2], out var o))
            return null;
        if (!Enum.IsDefined(typeof(PaperTemplate), t) || !Enum.IsDefined(typeof(PaperFormat), f) || !Enum.IsDefined(typeof(PaperOrientation), o))
            return null;
        return new NewDocumentOptions((PaperTemplate)t, (PaperFormat)f, (PaperOrientation)o, 1);
    }
}
