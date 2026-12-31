namespace SPdf.Core.Documents;

/// <summary>
/// Intestazione, piè di pagina e filigrana. Segnaposto nei testi: {pagina}, {totale}, {data}, {file}.
/// </summary>
public sealed record HeaderFooterOptions
{
    public string HeaderLeft { get; init; } = "";
    public string HeaderCenter { get; init; } = "";
    public string HeaderRight { get; init; } = "";
    public string FooterLeft { get; init; } = "";
    public string FooterCenter { get; init; } = "";
    public string FooterRight { get; init; } = "";
    public double FontSize { get; init; } = 9;

    /// <summary>Distanza dal bordo, in punti.</summary>
    public double Margin { get; init; } = 22;

    public uint Color { get; init; } = 0xFF3A3F4B;

    /// <summary>Testo in diagonale al centro della pagina (vuoto = nessuna filigrana).</summary>
    public string Watermark { get; init; } = "";

    public uint WatermarkColor { get; init; } = 0xFFE5484D;
    public double WatermarkOpacity { get; init; } = 0.15;

    /// <summary>Prima e ultima pagina (da 1; 0 = fino all'ultima).</summary>
    public int FromPage { get; init; } = 1;
    public int ToPage { get; init; }

    /// <summary>Nome del file per {file}.</summary>
    public string FileName { get; init; } = "";

    public bool IsEmpty => string.IsNullOrWhiteSpace(string.Concat(HeaderLeft, HeaderCenter, HeaderRight,
        FooterLeft, FooterCenter, FooterRight, Watermark));
}

/// <summary>Protezione con password e permessi.</summary>
public sealed record ProtectionOptions
{
    /// <summary>Password per aprire il documento (vuota = si apre senza password).</summary>
    public string OpenPassword { get; init; } = "";

    /// <summary>Password per cambiare i permessi (obbligatoria).</summary>
    public string OwnerPassword { get; init; } = "";

    public bool AllowPrint { get; init; } = true;
    public bool AllowCopy { get; init; } = true;
    public bool AllowModify { get; init; }
    public bool AllowAnnotate { get; init; } = true;
}

/// <summary>File allegato al PDF.</summary>
public sealed record AttachmentInfo(string Key, string FileName, long Size, string? Description);
