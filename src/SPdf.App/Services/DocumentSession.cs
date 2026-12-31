using System.IO;
using SPdf.Core;
using SPdf.Core.Documents;
using SPdf.Core.Settings;

namespace SPdf.App.Services;

/// <summary>
/// Documento aperto. S-PDF lavora su una copia (in Data\Temp) senza le proprie annotazioni,
/// che diventano tratti modificabili; l'originale non viene toccato fino al salvataggio.
/// </summary>
public sealed class DocumentSession : IDisposable
{
    public string SessionId { get; } = Guid.NewGuid().ToString("N")[..12];

    /// <summary>File originale; null per un documento nuovo mai salvato.</summary>
    public string? OriginalPath { get; set; }

    public string WorkingPath { get; }
    public string? Password { get; }
    public bool HasSignatures { get; init; }
    public bool ReadOnly { get; init; }
    public string? ReadOnlyReason { get; init; }
    public NewDocumentOptions? Template { get; set; }

    /// <summary>Pagine aggiunte o tolte rispetto all'originale: il salvataggio parte dalla copia di lavoro.</summary>
    public bool StructureChanged { get; set; }

    public IPdfRenderDocument Renderer { get; private set; }

    public bool IsNew => OriginalPath == null;

    /// <summary>Nome proposto al primo salvataggio (es. PDF estratto da un .p7m).</summary>
    public string? SuggestedName { get; set; }

    /// <summary>Documento estratto da un file firmato .p7m (firme non verificate).</summary>
    public SPdf.Core.Documents.P7mContent? P7m { get; set; }

    public string DisplayName => OriginalPath != null ? Path.GetFileName(OriginalPath) : SuggestedName ?? L.T("Nuovo documento");

    public string RecoveryKey => RecoveryStore.KeyFor(OriginalPath, SessionId);

    private readonly IPdfRenderer _renderer;

    public DocumentSession(string? originalPath, string workingPath, string? password, IPdfRenderer renderer,
        IPdfRenderDocument renderDocument)
    {
        OriginalPath = originalPath;
        WorkingPath = workingPath;
        Password = password;
        _renderer = renderer;
        Renderer = renderDocument;
    }

    /// <summary>Ricarica la visualizzazione dopo una modifica della copia di lavoro. Restituisce il vecchio documento da chiudere.</summary>
    public IPdfRenderDocument ReloadRenderer()
    {
        var old = Renderer;
        Renderer = _renderer.Open(File.ReadAllBytes(WorkingPath), Password);
        return old;
    }

    public void Dispose()
    {
        try { Renderer.Dispose(); } catch { /* ignorato */ }
        try
        {
            if (File.Exists(WorkingPath) && WorkingPath.StartsWith(AppPaths.TempDir, StringComparison.OrdinalIgnoreCase))
                File.Delete(WorkingPath);
        }
        catch
        {
            // file in uso: verrà eliminato alla prossima pulizia
        }
    }
}
