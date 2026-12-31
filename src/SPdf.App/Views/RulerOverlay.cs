using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace SPdf.App.Views;

/// <summary>
/// Righello e goniometro sullo schermo: banda semitrasparente con tacche in millimetri (alla scala dello zoom)
/// e angolo in gradi. Un dito lo sposta, due dita lo ruotano (aggancio a 15°); col mouse: trascina e rotellina.
/// Scrivendo lungo il bordo superiore il tratto diventa una linea perfetta.
/// </summary>
public sealed class RulerOverlay : FrameworkElement
{
    private const double Thickness = 64;
    private const double Length = 1100;

    private Point _center = new(560, 300);
    private double _angle;
    private Point? _mouseDrag;

    /// <summary>Punti DIP per millimetro di carta (dipende dallo zoom).</summary>
    public double PixelsPerMm { get; set; } = 72 / 25.4 * 96 / 72;

    public RulerOverlay()
    {
        IsManipulationEnabled = true;
        Cursor = Cursors.SizeAll;
        Focusable = false;
    }

    public void Reset(Size area)
    {
        _center = new Point(area.Width / 2, area.Height / 2);
        _angle = 0;
        InvalidateVisual();
    }

    private Matrix Transform
    {
        get
        {
            var m = Matrix.Identity;
            m.Rotate(_angle);
            m.Translate(_center.X, _center.Y);
            return m;
        }
    }

    /// <summary>Bordo di scrittura (lato superiore) nelle coordinate dell'elemento indicato.</summary>
    public (Point A, Point B)? EdgeIn(Visual target)
    {
        if (Visibility != Visibility.Visible || !IsLoaded) return null;
        var m = Transform;
        var a = m.Transform(new Point(-Length / 2, -Thickness / 2));
        var b = m.Transform(new Point(Length / 2, -Thickness / 2));
        try
        {
            var t = TransformToVisual(target);
            return (t.Transform(a), t.Transform(b));
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    protected override HitTestResult? HitTestCore(PointHitTestParameters p)
    {
        var inv = Transform;
        inv.Invert();
        var q = inv.Transform(p.HitPoint);
        return Math.Abs(q.X) <= Length / 2 && Math.Abs(q.Y) <= Thickness / 2 ? new PointHitTestResult(this, p.HitPoint) : null;
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.PushTransform(new MatrixTransform(Transform));
        var body = new Rect(-Length / 2, -Thickness / 2, Length, Thickness);
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xC8, 0xF4, 0xF6, 0xFA)),
            new Pen(new SolidColorBrush(Color.FromArgb(0x80, 0x1F, 0x2B, 0x5B)), 1), body, 6, 6);

        // tacche ogni millimetro (ogni 5 se lo zoom è basso), numeri ogni centimetro
        var tick = new Pen(new SolidColorBrush(Color.FromRgb(0x1F, 0x2B, 0x5B)), 1);
        var mm = PixelsPerMm;
        var step = mm < 3 ? 5 : 1;
        var count = (int)(Length / mm);
        var x0 = -Length / 2 + 12;
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var face = new Typeface("Segoe UI");
        for (var i = 0; i <= count; i += step)
        {
            var x = x0 + i * mm;
            if (x > Length / 2 - 8) break;
            var h = i % 10 == 0 ? 16 : i % 5 == 0 ? 11 : 6;
            dc.DrawLine(tick, new Point(x, -Thickness / 2), new Point(x, -Thickness / 2 + h));
            if (i % 10 == 0 && (mm >= 1.2 || i % 50 == 0))
            {
                var ft = new FormattedText((i / 10).ToString(), CultureInfo.CurrentCulture, FlowDirection.LeftToRight, face, 10, tick.Brush, dpi);
                dc.DrawText(ft, new Point(x - ft.Width / 2, -Thickness / 2 + 17));
            }
        }

        // goniometro: angolo attuale al centro
        var deg = ((-_angle % 360) + 360) % 360;
        var label = new FormattedText($"{deg:0}°", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
            15, new SolidColorBrush(Color.FromRgb(0xE5, 0x48, 0x4D)), dpi);
        dc.DrawText(label, new Point(-label.Width / 2, Thickness / 2 - label.Height - 6));
        dc.Pop();
    }

    protected override void OnManipulationStarting(ManipulationStartingEventArgs e)
    {
        e.ManipulationContainer = (IInputElement)Parent ?? this;
        e.Mode = ManipulationModes.Translate | ManipulationModes.Rotate;
        e.Handled = true;
    }

    protected override void OnManipulationDelta(ManipulationDeltaEventArgs e)
    {
        _center += e.DeltaManipulation.Translation;
        _angle += e.DeltaManipulation.Rotation;
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnManipulationCompleted(ManipulationCompletedEventArgs e)
    {
        Snap();
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (e.StylusDevice != null) return;
        _mouseDrag = e.GetPosition((IInputElement)Parent ?? this);
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_mouseDrag is not { } last || e.StylusDevice != null) return;
        var p = e.GetPosition((IInputElement)Parent ?? this);
        _center += p - last;
        _mouseDrag = p;
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (_mouseDrag == null) return;
        _mouseDrag = null;
        ReleaseMouseCapture();
        e.Handled = true;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        _angle += e.Delta > 0 ? -15 : 15;
        Snap();
        e.Handled = true;
    }

    /// <summary>Aggancio a multipli di 15° quando l'angolo è vicino.</summary>
    private void Snap()
    {
        var nearest = Math.Round(_angle / 15) * 15;
        if (Math.Abs(_angle - nearest) < 3) _angle = nearest;
        InvalidateVisual();
    }
}
