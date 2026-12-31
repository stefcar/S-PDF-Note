using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SPdf.App.ViewModels;
using SPdf.Core;
using SPdf.Core.Settings;

namespace SPdf.App.Services;

/// <summary>
/// Disegna le pagine su un thread dedicato (PDFium non è thread-safe).
/// Le pagine richieste per ultime vengono disegnate per prime; le miniature dopo le pagine.
/// </summary>
public sealed class RenderService : IDisposable
{
    private sealed record Job(PageViewModel Page, int Version, bool Thumbnail, int PixelWidth, int PixelHeight, double Scale, int Token);

    /// <summary>Lato massimo in pixel di una pagina disegnata (limita la memoria con tavole grandi e zoom alti).</summary>
    public const int MaxPixelSide = 7000;

    private readonly object _gate = new();
    private readonly LinkedList<Job> _pages = new();
    private readonly LinkedList<Job> _thumbs = new();
    private readonly AutoResetEvent _signal = new(false);
    private readonly Dispatcher _dispatcher;
    private readonly Thread _thread;
    private IPdfRenderDocument? _doc;
    private int _version;
    private volatile bool _stop;

    public RenderService(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        _thread = new Thread(Loop) { IsBackground = true, Name = "S-PDF render", Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    public void SetDocument(IPdfRenderDocument? doc)
    {
        lock (_gate)
        {
            _doc = doc;
            _version++;
            _pages.Clear();
            _thumbs.Clear();
        }
    }

    /// <param name="pixelsPerPoint">Pixel per punto PDF (zoom × 96/72 × scala DPI del monitor).</param>
    public void RequestPage(PageViewModel page, double pixelsPerPoint, int token)
    {
        var scale = pixelsPerPoint;
        var maxSide = Math.Max(page.WidthPt, page.HeightPt) * scale;
        if (maxSide > MaxPixelSide) scale *= MaxPixelSide / maxSide;
        var w = (int)Math.Ceiling(page.WidthPt * scale);
        var h = (int)Math.Ceiling(page.HeightPt * scale);

        lock (_gate)
        {
            RemoveJobs(_pages, page);
            _pages.AddFirst(new Job(page, _version, false, w, h, pixelsPerPoint, token));
        }
        _signal.Set();
    }

    public void RequestThumbnail(PageViewModel page, int pixelWidth)
    {
        var h = (int)Math.Ceiling(pixelWidth * page.HeightPt / page.WidthPt);
        lock (_gate)
        {
            RemoveJobs(_thumbs, page);
            _thumbs.AddFirst(new Job(page, _version, true, pixelWidth, h, 0, 0));
        }
        _signal.Set();
    }

    public void Cancel(PageViewModel page)
    {
        lock (_gate) RemoveJobs(_pages, page);
    }

    private static void RemoveJobs(LinkedList<Job> list, PageViewModel page)
    {
        var node = list.First;
        while (node != null)
        {
            var next = node.Next;
            if (ReferenceEquals(node.Value.Page, page)) list.Remove(node);
            node = next;
        }
    }

    private void Loop()
    {
        while (!_stop)
        {
            _signal.WaitOne(500);
            while (!_stop)
            {
                Job? job;
                IPdfRenderDocument? doc;
                lock (_gate)
                {
                    var list = _pages.Count > 0 ? _pages : _thumbs;
                    if (list.Count == 0) break;
                    job = list.First!.Value;
                    list.RemoveFirst();
                    if (job.Version != _version) continue;
                    doc = _doc;
                }
                if (doc == null) continue;

                try
                {
                    var r = doc.RenderPage(job.Page.Index, job.PixelWidth, job.PixelHeight);
                    var bmp = BitmapSource.Create(r.PixelWidth, r.PixelHeight, 96, 96, PixelFormats.Bgra32, null, r.Pixels, r.Stride);
                    bmp.Freeze();
                    var j = job;
                    _dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
                    {
                        if (j.Thumbnail) j.Page.Thumbnail = bmp;
                        else j.Page.ApplyRender(bmp, j.Scale, j.Token);
                    });
                }
                catch (ObjectDisposedException)
                {
                    // documento chiuso nel frattempo
                }
                catch (Exception ex)
                {
                    AppPaths.Log($"Errore di disegno pagina {job.Page.Index + 1}: {ex.Message}");
                }
            }
        }
    }

    public void Dispose()
    {
        _stop = true;
        _signal.Set();
        _thread.Join(1000);
        _signal.Dispose();
    }
}
