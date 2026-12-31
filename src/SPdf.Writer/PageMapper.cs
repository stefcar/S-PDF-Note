using iText.Kernel.Pdf;

namespace SPdf.Writer;

/// <summary>
/// Converte tra coordinate di visualizzazione (punti, origine in alto a sinistra, rotazione della pagina applicata,
/// le stesse usate da PDFium e dall'interfaccia) e lo spazio utente PDF (origine in basso a sinistra, pagina non ruotata).
/// </summary>
internal sealed class PageMapper
{
    private readonly float _left;
    private readonly float _top;
    private readonly float _w;
    private readonly float _h;
    private readonly int _rotation;

    public PageMapper(PdfPage page)
    {
        var crop = page.GetCropBox();
        _left = crop.GetLeft();
        _top = crop.GetTop();
        _w = crop.GetWidth();
        _h = crop.GetHeight();
        _rotation = ((page.GetRotation() % 360) + 360) % 360;
    }

    /// <summary>Visualizzazione → spazio utente PDF.</summary>
    public (float X, float Y) ToPdf(float x, float y)
    {
        float u, v; // coordinate della pagina non ruotata, origine in alto a sinistra
        switch (_rotation)
        {
            case 90: u = y; v = _h - x; break;
            case 180: u = _w - x; v = _h - y; break;
            case 270: u = _w - y; v = x; break;
            default: u = x; v = y; break;
        }
        return (_left + u, _top - v);
    }

    /// <summary>Spazio utente PDF → visualizzazione.</summary>
    public (float X, float Y) ToDisplay(float px, float py)
    {
        var u = px - _left;
        var v = _top - py;
        return _rotation switch
        {
            90 => (_h - v, u),
            180 => (_w - u, _h - v),
            270 => (v, _w - u),
            _ => (u, v),
        };
    }
}
