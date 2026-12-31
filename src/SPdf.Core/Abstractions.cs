using SPdf.Core.Annotations;
using SPdf.Core.Documents;
using SPdf.Core.Ink;

namespace SPdf.Core;

/// <summary>Rettangolo in coordinate di visualizzazione della pagina (punti, origine in alto a sinistra).</summary>
public readonly record struct PageRect(double X, double Y, double Width, double Height);

/// <summary>Risultato di una ricerca di testo.</summary>
public sealed record SearchHit(int PageIndex, IReadOnlyList<PageRect> Rects);

/// <summary>Carattere del testo della pagina con il suo riquadro (vuoto per i caratteri generati, es. a capo).</summary>
public readonly record struct TextChar(char Ch, PageRect Box)
{
    public bool HasBox => Box.Width > 0 && Box.Height > 0;
}

/// <summary>Voce dell'indice (segnalibro) del PDF. Path: posizioni dalla radice, es. "0/2".</summary>
public sealed record OutlineItem(string Title, int PageIndex, int Level, string Path);

/// <summary>Immagine di una pagina in formato BGRA 32 bit.</summary>
public sealed record RenderedPage(int PixelWidth, int PixelHeight, int Stride, byte[] Pixels);

/// <summary>Documento aperto per la sola visualizzazione (implementato con PDFium).</summary>
public interface IPdfRenderDocument : IDisposable
{
    int PageCount { get; }

    /// <summary>Dimensioni della pagina come viene mostrata (rotazione applicata), in punti.</summary>
    (double Width, double Height) GetPageSize(int pageIndex);

    RenderedPage RenderPage(int pageIndex, int pixelWidth, int pixelHeight);

    IReadOnlyList<SearchHit> Search(int pageIndex, string text, bool matchCase);

    /// <summary>Caratteri della pagina nell'ordine di lettura, con riquadri in coordinate di visualizzazione.</summary>
    IReadOnlyList<TextChar> GetChars(int pageIndex);

    /// <summary>Indice (segnalibri) del documento, in ordine, con il livello di rientro.</summary>
    IReadOnlyList<OutlineItem> GetOutline();
}

/// <summary>Apre i PDF per la visualizzazione.</summary>
public interface IPdfRenderer
{
    /// <summary>Apre il documento dai byte. Solleva <see cref="PdfPasswordRequiredException"/> se serve una password.</summary>
    IPdfRenderDocument Open(byte[] data, string? password);
}

/// <summary>Esito dell'apertura di un PDF per la modifica.</summary>
public sealed class WorkingCopyResult
{
    /// <summary>Tratti S-PDF estratti dal file, per indice di pagina (base 0).</summary>
    public Dictionary<int, List<InkStrokeData>> Strokes { get; } = new();

    /// <summary>Altre annotazioni S-PDF (testo evidenziato, note, caselle, forme, timbri) per pagina.</summary>
    public Dictionary<int, List<PageAnnotation>> Annotations { get; } = new();

    /// <summary>Il documento contiene firme digitali.</summary>
    public bool HasSignatures { get; set; }

    /// <summary>Il documento non si può modificare (protetto o danneggiato): solo lettura.</summary>
    public bool ReadOnly { get; set; }

    /// <summary>Motivo della sola lettura, da mostrare all'utente.</summary>
    public string? ReadOnlyReason { get; set; }

    /// <summary>Modello di pagina per appunti, se il documento è stato creato da S-PDF.</summary>
    public NewDocumentOptions? Template { get; set; }
}

/// <summary>Richiesta di salvataggio.</summary>
public sealed class SaveRequest
{
    /// <summary>File da cui partire (originale o copia di lavoro).</summary>
    public required string SourcePath { get; init; }

    public required string TargetPath { get; init; }

    public string? Password { get; init; }

    /// <summary>Salvataggio incrementale: conserva intatte le firme digitali esistenti.</summary>
    public bool AppendMode { get; init; }

    public string? Author { get; init; }

    public required IReadOnlyDictionary<int, List<InkStrokeData>> Strokes { get; init; }

    public IReadOnlyDictionary<int, List<PageAnnotation>>? Annotations { get; init; }

    /// <summary>Testo riconosciuto nella scrittura a mano, per pagina: va nel commento del primo tratto (ricercabile).</summary>
    public IReadOnlyDictionary<int, string>? InkText { get; init; }
}

/// <summary>Scrittura del PDF (implementata con iText).</summary>
public interface IPdfDocumentStore
{
    WorkingCopyResult PrepareWorkingCopy(string sourcePath, string workingPath, string? password);

    void Save(SaveRequest request);

    void CreateNew(string path, NewDocumentOptions options);

    /// <summary>Aggiunge una pagina in fondo al file indicato (modificandolo).</summary>
    void AppendPage(string path, string? password, NewDocumentOptions? template);

    /// <summary>Applica in ordine le operazioni sulle pagine al file indicato (modificandolo).</summary>
    void ApplyPageOps(string path, string? password, IReadOnlyList<PageOp> ops);

    /// <summary>Copia le pagine indicate (base 1, nell'ordine dato) in un nuovo PDF.</summary>
    void ExtractPages(string sourcePath, string? password, IReadOnlyList<int> pages, string targetPath);

    /// <summary>Nuovo PDF con un'immagine per pagina (A4, orientamento secondo l'immagine).</summary>
    void CreateFromImages(string targetPath, IReadOnlyList<string> imagePaths);
}

public sealed class PdfPasswordRequiredException : Exception
{
    public bool WrongPassword { get; }

    public PdfPasswordRequiredException(bool wrongPassword)
        : base(wrongPassword ? L.T("Password errata.") : L.T("Il documento è protetto da password."))
    {
        WrongPassword = wrongPassword;
    }
}

public sealed class PdfOpenException : Exception
{
    public PdfOpenException(string message, Exception? inner = null) : base(message, inner) { }
}
