namespace SPdf.Core.Documents;

/// <summary>Firmatario letto da una busta .p7m (CAdES). La firma NON è verificata.</summary>
public sealed record P7mSigner(
    string Name,
    string? TaxCode,
    string? Organization,
    string? Issuer,
    DateTime? SigningTime,
    DateTime? CertificateFrom,
    DateTime? CertificateTo,
    int Level);

/// <summary>Contenuto estratto da un file firmato .p7m (anche con più buste annidate).</summary>
public sealed class P7mContent
{
    public required string SourcePath { get; init; }

    /// <summary>Documento contenuto (dopo tutte le buste).</summary>
    public required byte[] Content { get; init; }

    /// <summary>Nome del documento contenuto (es. "Contratto.pdf").</summary>
    public required string FileName { get; init; }

    /// <summary>Numero di buste di firma (1 = .p7m, 2 = .p7m.p7m ...).</summary>
    public int Levels { get; init; }

    public List<P7mSigner> Signers { get; } = new();

    public bool IsPdf => Content.Length > 4 && Content[0] == (byte)'%' && Content[1] == (byte)'P' && Content[2] == (byte)'D' && Content[3] == (byte)'F';

    /// <summary>"Mario Rossi, Anna Bianchi"</summary>
    public string SignerNames => string.Join(", ", Signers.Select(s => s.Name).Distinct());
}
