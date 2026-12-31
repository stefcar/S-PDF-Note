using iText.Kernel.Colors;
using iText.Kernel.Geom;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas;
using SPdf.Core.Documents;

namespace SPdf.Writer;

/// <summary>Disegna lo sfondo delle pagine per appunti (righe, quadretti, puntini) come grafica vettoriale.</summary>
internal static class TemplatePainter
{
    private const float Mm = 72f / 25.4f;

    private static readonly DeviceRgb LineColor = new(196, 206, 228);
    private static readonly DeviceRgb MarginColor = new(240, 160, 162);
    private static readonly DeviceRgb DotColor = new(150, 160, 185);

    public static PdfPage AddPage(PdfDocument doc, NewDocumentOptions options)
    {
        var (w, h) = options.PageSizePoints;
        var page = doc.AddNewPage(new PageSize(w, h));
        Paint(page, options.Template);
        return page;
    }

    public static void Paint(PdfPage page, PaperTemplate template)
    {
        if (template == PaperTemplate.Blank) return;

        var size = page.GetPageSize();
        var w = size.GetWidth();
        var h = size.GetHeight();
        var x0 = size.GetLeft();
        var y0 = size.GetBottom();
        var canvas = new PdfCanvas(page);
        canvas.SaveState();

        switch (template)
        {
            case PaperTemplate.Lines:
            {
                var spacing = 8 * Mm;
                var top = y0 + h - 25 * Mm;
                canvas.SetStrokeColor(LineColor).SetLineWidth(0.6f);
                for (var y = top; y > y0 + 12 * Mm; y -= spacing)
                    canvas.MoveTo(x0 + 12 * Mm, y).LineTo(x0 + w - 12 * Mm, y);
                canvas.Stroke();
                // margine sinistro
                canvas.SetStrokeColor(MarginColor).SetLineWidth(0.8f);
                canvas.MoveTo(x0 + 25 * Mm, y0 + 10 * Mm).LineTo(x0 + 25 * Mm, y0 + h - 10 * Mm).Stroke();
                break;
            }
            case PaperTemplate.Grid:
            {
                // solo quadretti interi, centrati nei margini, con il bordo chiuso su tutti i lati
                var step = 5 * Mm;
                var (left, bottom, cols, rows) = Fit(x0, y0, w, h, 10 * Mm, step);
                var right = left + cols * step;
                var top = bottom + rows * step;
                canvas.SetStrokeColor(LineColor).SetLineWidth(0.4f).SetLineCapStyle(PdfCanvasConstants.LineCapStyle.BUTT);
                for (var i = 1; i < cols; i++)
                    canvas.MoveTo(left + i * step, bottom).LineTo(left + i * step, top);
                for (var i = 1; i < rows; i++)
                    canvas.MoveTo(left, bottom + i * step).LineTo(right, bottom + i * step);
                canvas.Stroke();
                // bordo continuo
                canvas.SetLineJoinStyle(PdfCanvasConstants.LineJoinStyle.MITER);
                canvas.Rectangle(left, bottom, right - left, top - bottom).Stroke();
                break;
            }
            case PaperTemplate.Dots:
            {
                var step = 5 * Mm;
                var (left, bottom, cols, rows) = Fit(x0, y0, w, h, 10 * Mm, step);
                canvas.SetFillColor(DotColor);
                for (var i = 0; i <= cols; i++)
                    for (var k = 0; k <= rows; k++)
                        canvas.Circle(left + i * step, bottom + k * step, 0.55f);
                canvas.Fill();
                break;
            }
        }

        canvas.RestoreState();
        canvas.Release();
    }

    /// <summary>Area con un numero intero di passi, centrata tra i margini.</summary>
    private static (float Left, float Bottom, int Cols, int Rows) Fit(float x0, float y0, float w, float h, float margin, float step)
    {
        var cols = Math.Max(1, (int)Math.Floor((w - 2 * margin) / step + 0.001));
        var rows = Math.Max(1, (int)Math.Floor((h - 2 * margin) / step + 0.001));
        var left = x0 + (w - cols * step) / 2;
        var bottom = y0 + (h - rows * step) / 2;
        return (left, bottom, cols, rows);
    }
}
