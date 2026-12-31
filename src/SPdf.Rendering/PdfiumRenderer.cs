using System.Runtime.InteropServices;
using SPdf.Core;
using static SPdf.Rendering.PdfiumNative;

namespace SPdf.Rendering;

public sealed class PdfiumRenderer : IPdfRenderer
{
    public IPdfRenderDocument Open(byte[] data, string? password) => new PdfiumDocument(data, password);
}

/// <summary>
/// Documento PDFium caricato in memoria: il file su disco non resta bloccato,
/// così S-PDF può sovrascriverlo al salvataggio.
/// </summary>
public sealed unsafe class PdfiumDocument : IPdfRenderDocument
{
    private IntPtr _buffer;
    private IntPtr _doc;
    private readonly (double W, double H)[] _sizes;

    public int PageCount { get; }

    public PdfiumDocument(byte[] data, string? password)
    {
        EnsureInitialized();
        _buffer = Marshal.AllocHGlobal(data.Length);
        Marshal.Copy(data, 0, _buffer, data.Length);

        lock (Sync)
        {
            _doc = FPDF_LoadMemDocument64(_buffer, (nuint)data.Length, string.IsNullOrEmpty(password) ? null : password);
            if (_doc == IntPtr.Zero)
            {
                var err = FPDF_GetLastError();
                Marshal.FreeHGlobal(_buffer);
                _buffer = IntPtr.Zero;
                if (err == FPDF_ERR_PASSWORD)
                    throw new PdfPasswordRequiredException(!string.IsNullOrEmpty(password));
                throw new PdfOpenException(err switch
                {
                    2 => L.T("Il file non è un PDF valido o è danneggiato."),
                    3 => L.T("Formato del file non riconosciuto."),
                    5 => L.T("Il documento usa una protezione non supportata."),
                    _ => L.T("Impossibile aprire il PDF (errore PDFium {0}).", err),
                });
            }

            PageCount = FPDF_GetPageCount(_doc);
            _sizes = new (double, double)[PageCount];
            for (var i = 0; i < PageCount; i++)
            {
                if (FPDF_GetPageSizeByIndexF(_doc, i, out var s) != 0 && s.Width > 0 && s.Height > 0)
                    _sizes[i] = (s.Width, s.Height);
                else
                    _sizes[i] = (595, 842);
            }
        }
    }

    public (double Width, double Height) GetPageSize(int pageIndex) => _sizes[pageIndex];

    public RenderedPage RenderPage(int pageIndex, int pixelWidth, int pixelHeight)
    {
        pixelWidth = Math.Max(1, pixelWidth);
        pixelHeight = Math.Max(1, pixelHeight);

        lock (Sync)
        {
            ThrowIfDisposed();
            var page = FPDF_LoadPage(_doc, pageIndex);
            if (page == IntPtr.Zero) throw new PdfOpenException(L.T("Pagina {0} non leggibile.", pageIndex + 1));
            var bitmap = IntPtr.Zero;
            try
            {
                bitmap = FPDFBitmap_CreateEx(pixelWidth, pixelHeight, FPDFBitmap_BGRA, IntPtr.Zero, 0);
                if (bitmap == IntPtr.Zero) throw new OutOfMemoryException(L.T("Memoria insufficiente per disegnare la pagina."));
                FPDFBitmap_FillRect(bitmap, 0, 0, pixelWidth, pixelHeight, 0xFFFFFFFF);
                FPDF_RenderPageBitmap(bitmap, page, 0, 0, pixelWidth, pixelHeight, 0, FPDF_ANNOT);

                var stride = FPDFBitmap_GetStride(bitmap);
                var buffer = FPDFBitmap_GetBuffer(bitmap);
                var pixels = new byte[stride * pixelHeight];
                Marshal.Copy(buffer, pixels, 0, pixels.Length);
                return new RenderedPage(pixelWidth, pixelHeight, stride, pixels);
            }
            finally
            {
                if (bitmap != IntPtr.Zero) FPDFBitmap_Destroy(bitmap);
                FPDF_ClosePage(page);
            }
        }
    }

    public IReadOnlyList<SearchHit> Search(int pageIndex, string text, bool matchCase)
    {
        var hits = new List<SearchHit>();
        if (string.IsNullOrWhiteSpace(text)) return hits;

        lock (Sync)
        {
            ThrowIfDisposed();
            var page = FPDF_LoadPage(_doc, pageIndex);
            if (page == IntPtr.Zero) return hits;
            var textPage = FPDFText_LoadPage(page);
            try
            {
                if (textPage == IntPtr.Zero) return hits;
                var (w, h) = _sizes[pageIndex];
                // Scala x10 per non perdere precisione nella conversione a interi
                var sizeX = (int)Math.Round(w * 10);
                var sizeY = (int)Math.Round(h * 10);

                var query = text + "\0";
                fixed (char* q = query)
                {
                    var search = FPDFText_FindStart(textPage, q, matchCase ? FPDF_MATCHCASE : 0, 0);
                    if (search == IntPtr.Zero) return hits;
                    try
                    {
                        while (FPDFText_FindNext(search) != 0)
                        {
                            var start = FPDFText_GetSchResultIndex(search);
                            var count = FPDFText_GetSchCount(search);
                            var nRects = FPDFText_CountRects(textPage, start, count);
                            var rects = new List<PageRect>(nRects);
                            for (var r = 0; r < nRects; r++)
                            {
                                if (FPDFText_GetRect(textPage, r, out var l, out var t, out var rr, out var b) == 0)
                                    continue;
                                FPDF_PageToDevice(page, 0, 0, sizeX, sizeY, 0, l, t, out var x1, out var y1);
                                FPDF_PageToDevice(page, 0, 0, sizeX, sizeY, 0, rr, b, out var x2, out var y2);
                                var left = Math.Min(x1, x2) / 10.0;
                                var top = Math.Min(y1, y2) / 10.0;
                                var width = Math.Abs(x2 - x1) / 10.0;
                                var height = Math.Abs(y2 - y1) / 10.0;
                                rects.Add(new PageRect(left - 1, top - 1, width + 2, height + 2));
                            }
                            if (rects.Count > 0) hits.Add(new SearchHit(pageIndex, rects));
                        }
                    }
                    finally
                    {
                        FPDFText_FindClose(search);
                    }
                }
            }
            finally
            {
                if (textPage != IntPtr.Zero) FPDFText_ClosePage(textPage);
                FPDF_ClosePage(page);
            }
        }
        return hits;
    }

    public IReadOnlyList<OutlineItem> GetOutline()
    {
        var items = new List<OutlineItem>();
        lock (Sync)
        {
            ThrowIfDisposed();
            Walk(FPDFBookmark_GetFirstChild(_doc, IntPtr.Zero), 0, "");
        }
        return items;

        void Walk(IntPtr bm, int level, string prefix)
        {
            var i = 0;
            var guard = 0;
            while (bm != IntPtr.Zero && items.Count < 5000 && guard++ < 5000)
            {
                var path = prefix.Length == 0 ? i.ToString() : prefix + "/" + i;
                var len = FPDFBookmark_GetTitle(bm, null, 0);
                var title = "";
                if (len > 2)
                {
                    var buf = new byte[len];
                    FPDFBookmark_GetTitle(bm, buf, len);
                    title = System.Text.Encoding.Unicode.GetString(buf, 0, (int)len - 2);
                }
                var dest = FPDFBookmark_GetDest(_doc, bm);
                if (dest == IntPtr.Zero)
                {
                    var action = FPDFBookmark_GetAction(bm);
                    if (action != IntPtr.Zero) dest = FPDFAction_GetDest(_doc, action);
                }
                var page = dest != IntPtr.Zero ? FPDFDest_GetDestPageIndex(_doc, dest) : -1;
                items.Add(new OutlineItem(title.Trim(), page, level, path));
                if (level < 12) Walk(FPDFBookmark_GetFirstChild(_doc, bm), level + 1, path);
                bm = FPDFBookmark_GetNextSibling(_doc, bm);
                i++;
            }
        }
    }

    public IReadOnlyList<TextChar> GetChars(int pageIndex)
    {
        var chars = new List<TextChar>();
        lock (Sync)
        {
            ThrowIfDisposed();
            var page = FPDF_LoadPage(_doc, pageIndex);
            if (page == IntPtr.Zero) return chars;
            var textPage = FPDFText_LoadPage(page);
            try
            {
                if (textPage == IntPtr.Zero) return chars;
                var (w, h) = _sizes[pageIndex];
                var sizeX = (int)Math.Round(w * 10);
                var sizeY = (int)Math.Round(h * 10);
                var count = FPDFText_CountChars(textPage);
                chars.Capacity = Math.Max(0, count);
                for (var i = 0; i < count; i++)
                {
                    var code = FPDFText_GetUnicode(textPage, i);
                    var ch = code is > 0 and < 0x10000 ? (char)code : ' ';
                    var box = new PageRect(0, 0, 0, 0);
                    if (FPDFText_GetCharBox(textPage, i, out var l, out var r, out var b, out var t) != 0 && r > l && t > b)
                    {
                        FPDF_PageToDevice(page, 0, 0, sizeX, sizeY, 0, l, t, out var x1, out var y1);
                        FPDF_PageToDevice(page, 0, 0, sizeX, sizeY, 0, r, b, out var x2, out var y2);
                        box = new PageRect(Math.Min(x1, x2) / 10.0, Math.Min(y1, y2) / 10.0,
                            Math.Abs(x2 - x1) / 10.0, Math.Abs(y2 - y1) / 10.0);
                    }
                    chars.Add(new TextChar(ch, box));
                }
            }
            finally
            {
                if (textPage != IntPtr.Zero) FPDFText_ClosePage(textPage);
                FPDF_ClosePage(page);
            }
        }
        return chars;
    }

    private void ThrowIfDisposed()
    {
        if (_doc == IntPtr.Zero) throw new ObjectDisposedException(nameof(PdfiumDocument));
    }

    public void Dispose()
    {
        lock (Sync)
        {
            if (_doc != IntPtr.Zero)
            {
                FPDF_CloseDocument(_doc);
                _doc = IntPtr.Zero;
            }
            if (_buffer != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(_buffer);
                _buffer = IntPtr.Zero;
            }
        }
    }
}
