using SPdf.Core;
namespace SPdf.Core.Annotations;

/// <summary>Modello di timbro della libreria (predefinito o creato dall'utente).</summary>
public sealed class StampTemplate
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public StampKind Kind { get; set; } = StampKind.Text;
    public string Title { get; set; } = "";

    /// <summary>Aggiunge sotto il titolo nome utente e data/ora al momento dell'apposizione.</summary>
    public bool Dynamic { get; set; }

    public uint Color { get; set; } = 0xFFE5484D;

    public string? ImageBase64 { get; set; }

    /// <summary>Dimensioni iniziali sulla pagina, in punti.</summary>
    public double Width { get; set; } = 150;
    public double Height { get; set; } = 46;

    public bool BuiltIn { get; set; }

    public static List<StampTemplate> Standard() => new()
    {
        new() { Id = "approvato", Title = L.T("APPROVATO"), Color = 0xFF1E8E3E, Dynamic = true, BuiltIn = true },
        new() { Id = "visto", Title = L.T("VISTO"), Color = 0xFF1F2B5B, Dynamic = true, BuiltIn = true },
        new() { Id = "verificato", Title = L.T("VERIFICATO"), Color = 0xFF2563EB, Dynamic = true, BuiltIn = true },
        new() { Id = "bozza", Title = L.T("BOZZA"), Color = 0xFF6B7280, BuiltIn = true },
        new() { Id = "riservato", Title = L.T("RISERVATO"), Color = 0xFFE5484D, BuiltIn = true },
        new() { Id = "annullato", Title = L.T("ANNULLATO"), Color = 0xFFE5484D, Dynamic = true, BuiltIn = true },
        new() { Id = "non-approvato", Title = L.T("NON APPROVATO"), Color = 0xFFC4282E, Dynamic = true, BuiltIn = true, Width = 180 },
        new() { Id = "copia-conforme", Title = L.T("COPIA CONFORME"), Color = 0xFF1F2B5B, Dynamic = true, BuiltIn = true, Width = 180 },
    };

    /// <summary>Crea l'annotazione centrata nel punto indicato.</summary>
    public StampAnnotation CreateAt(double centerX, double centerY, string? author, string dateFormat = "dd/MM/yyyy HH:mm")
    {
        var w = Width;
        var h = Kind == StampKind.Text && !Dynamic ? Math.Min(Height, 36) : Height;
        return new StampAnnotation
        {
            Kind = Kind,
            Color = Color,
            Title = Title,
            Subtitle = Dynamic ? $"{author} · {Format(DateTime.Now, dateFormat)}".Trim(' ', '·') : null,
            ImageBase64 = ImageBase64,
            Rect = new PageRect(centerX - w / 2, centerY - h / 2, w, h),
            Author = author,
        };
    }

    /// <summary>Data nel formato scelto; se il formato non è valido usa quello predefinito.</summary>
    public static string Format(DateTime when, string? format)
    {
        try { return when.ToString(string.IsNullOrWhiteSpace(format) ? "dd/MM/yyyy HH:mm" : format); }
        catch (FormatException) { return when.ToString("dd/MM/yyyy HH:mm"); }
    }
}
