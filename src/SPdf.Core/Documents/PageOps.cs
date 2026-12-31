namespace SPdf.Core.Documents;

/// <summary>Operazione sulle pagine (numeri di pagina in base 1, riferiti al documento al momento dell'operazione).</summary>
public abstract record PageOp;

/// <summary>Ruota la pagina di un quarto di giro: +90 orario, -90 antiorario.</summary>
public sealed record RotatePageOp(int Page, int Delta) : PageOp;

public sealed record DeletePageOp(int Page) : PageOp;

/// <summary>Sposta la pagina in modo che finisca nella posizione indicata.</summary>
public sealed record MovePageOp(int Page, int NewPosition) : PageOp;

/// <summary>Inserisce una pagina vuota (o col modello del quaderno) dopo la pagina indicata (0 = in testa).</summary>
public sealed record InsertBlankPageOp(int After, NewDocumentOptions? Template) : PageOp;

/// <summary>Inserisce tutte le pagine di un altro PDF dopo la pagina indicata (0 = in testa).</summary>
public sealed record InsertPdfOp(int After, string Path, string? Password) : PageOp;
