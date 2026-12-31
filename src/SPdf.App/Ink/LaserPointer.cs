using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace SPdf.App.Ink;

/// <summary>Modalità del puntatore laser.</summary>
public enum LaserMode { Dot = 0, Trail = 1, Spotlight = 2 }

/// <summary>
/// Puntatore laser per presentazioni e riunioni: non scrive nulla nel documento.
/// - Punto: un punto luminoso segue penna o mouse; tenendo premuto lascia una scia che svanisce in un attimo.
/// - Scia: quello che tracci resta visibile qualche secondo (per cerchiare o sottolineare) e poi sparisce.
/// - Riflettore: oscura la pagina tranne un cerchio attorno al puntatore.
/// </summary>
public sealed class LaserPointer : FrameworkElement
{
    /// <summary>Colore e modalità condivisi da tutte le pagine (li imposta lo strumento Laser).</summary>
    public static uint LaserColor { get; set; } = 0xFFFF2D2D;
    public static LaserMode Mode { get; set; } = LaserMode.Dot;

    private readonly List<(Point P, DateTime T, bool Break)> _trail = new();
    private readonly DispatcherTimer _timer;
    private Point? _pointer;
    private bool _down;
    private bool _newStroke = true;

    /// <summary>Durante la presentazione: c'è stato un tratto (il clic non deve cambiare pagina).</summary>
    public bool WasDrawing { get; set; }

    public LaserPointer()
    {
        Cursor = Cursors.None;
        Focusable = false;
        _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
        _timer.Tick += (_, _) =>
        {
            var limit = DateTime.UtcNow - Lifetime;
            _trail.RemoveAll(t => t.T < limit);
            InvalidateVisual();
            if (_trail.Count == 0) _timer.Stop();
        };
        IsVisibleChanged += (_, _) => { if (!IsVisible) Clear(); };
    }

    private static TimeSpan Lifetime => Mode == LaserMode.Trail ? TimeSpan.FromSeconds(3) : TimeSpan.FromMilliseconds(700);

    private static Color BaseColor => Color.FromRgb((byte)(LaserColor >> 16), (byte)(LaserColor >> 8), (byte)LaserColor);

    public void Clear()
    {
        _trail.Clear();
        _pointer = null;
        _down = false;
        InvalidateVisual();
    }

    protected override HitTestResult HitTestCore(PointHitTestParameters p) => new PointHitTestResult(this, p.HitPoint);

    private void MoveTo(Point p, bool drawing)
    {
        _pointer = p;
        if (drawing && Mode != LaserMode.Spotlight)
        {
            _trail.Add((p, DateTime.UtcNow, _newStroke));
            _newStroke = false;
            if (!_timer.IsEnabled) _timer.Start();
        }
        InvalidateVisual();
    }

    private void Press(Point p)
    {
        _down = true;
        _newStroke = true;
        MoveTo(p, true);
    }

    private void Release()
    {
        if (_down && _trail.Count > 3) WasDrawing = true;
        _down = false;
        _newStroke = true;
    }

    // penna: anche in volo il punto segue la punta
    protected override void OnStylusDown(StylusDownEventArgs e) { Press(e.GetPosition(this)); CaptureStylus(); e.Handled = true; }
    protected override void OnStylusMove(StylusEventArgs e) { MoveTo(e.GetPosition(this), _down); e.Handled = true; }
    protected override void OnStylusInAirMove(StylusEventArgs e) => MoveTo(e.GetPosition(this), false);
    protected override void OnStylusUp(StylusEventArgs e) { Release(); ReleaseStylusCapture(); e.Handled = true; }
    protected override void OnStylusOutOfRange(StylusEventArgs e) { _pointer = null; InvalidateVisual(); }

    // mouse (i movimenti generati dalla penna sono già gestiti sopra)
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (e.StylusDevice != null) return;
        Press(e.GetPosition(this));
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (e.StylusDevice != null) return;
        MoveTo(e.GetPosition(this), _down && e.LeftButton == MouseButtonState.Pressed);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (e.StylusDevice != null) return;
        Release();
        ReleaseMouseCapture();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        if (_down) return;
        _pointer = null;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var bounds = new Rect(RenderSize);
        var color = BaseColor;

        if (Mode == LaserMode.Spotlight)
        {
            var dim = new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0));
            if (_pointer is { } c)
            {
                var radius = Math.Clamp(Math.Min(bounds.Width, bounds.Height) * 0.12, 60, 160);
                var hole = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(bounds), new EllipseGeometry(c, radius, radius));
                dc.DrawGeometry(dim, null, hole);
                dc.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb(0x80, color.R, color.G, color.B)), 2), c, radius, radius);
            }
            else dc.DrawRectangle(Brushes.Transparent, null, bounds);
            return;
        }

        dc.DrawRectangle(Brushes.Transparent, null, bounds);
        var now = DateTime.UtcNow;
        var life = Lifetime.TotalMilliseconds;
        for (var i = 1; i < _trail.Count; i++)
        {
            if (_trail[i].Break) continue;
            var age = (now - _trail[i].T).TotalMilliseconds / life;
            // nella scia lunga resta piena e svanisce solo alla fine
            var k = Mode == LaserMode.Trail ? Math.Clamp((1 - age) / 0.3, 0, 1) : Math.Clamp(1 - age, 0, 1);
            var a = (byte)(255 * k);
            var glow = new Pen(new SolidColorBrush(Color.FromArgb((byte)(a / 4), color.R, color.G, color.B)), 12) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            var core = new Pen(new SolidColorBrush(Color.FromArgb(a, color.R, color.G, color.B)), 4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            dc.DrawLine(glow, _trail[i - 1].P, _trail[i].P);
            dc.DrawLine(core, _trail[i - 1].P, _trail[i].P);
        }

        if (_pointer is { } p)
        {
            var halo = new RadialGradientBrush(Color.FromArgb(0xD0, color.R, color.G, color.B), Color.FromArgb(0, color.R, color.G, color.B));
            dc.DrawEllipse(halo, null, p, 16, 16);
            dc.DrawEllipse(new SolidColorBrush(color), null, p, 5, 5);
            dc.DrawEllipse(Brushes.White, null, p, 2, 2);
        }
    }
}
