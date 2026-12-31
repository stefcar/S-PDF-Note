using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SPdf.App.Ink;
using SPdf.App.ViewModels;
using SPdf.Core;
using SPdf.Core.Annotations;
using SPdf.Core.Ink;
using SPdf.Core.Settings;

namespace SPdf.App.Views;

/// <summary>
/// Livello delle annotazioni di una pagina (testo evidenziato, note, caselle, forme, timbri):
/// le disegna e gestisce selezione, spostamento, ridimensionamento e creazione.
/// Lavora in punti PDF: la scala di zoom è applicata dal contenitore.
/// </summary>
public sealed class AnnotationLayer : FrameworkElement
{
    private enum Mode { None, Move, Resize, Rotate, TextSelect, CreateShape, CreateTextBox, MeasureDrag }

    private static readonly Typeface Regular = new(new FontFamily("Arial"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface Bold = new(new FontFamily("Arial"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    private static readonly ConditionalWeakTable<string, ImageSource> ImageByString = new();
    private static readonly Dictionary<(int Hash, int Length), WeakReference<ImageSource>> ImageByContent = new();
    private static readonly Brush SelectionBrush = Frozen(new SolidColorBrush(Color.FromArgb(0x55, 0x3B, 0x82, 0xF6)));
    private static readonly Brush AccentBrush = Frozen(new SolidColorBrush(Color.FromRgb(0xE5, 0x48, 0x4D)));

    private PageViewModel? _page;
    private MainViewModel? _owner;
    private Mode _mode = Mode.None;
    private Point _start, _last;

    /// <summary>Vertici della misura in corso (perimetro, area).</summary>
    private readonly List<Point> _measure = new();
    private Point _measureHover;
    private bool _moved;
    private List<PageAnnotation>? _before;
    private PageRect _resizeOrigin;
    private Point _resizeAnchor;   // angolo opposto fisso (timbri, anche ruotati)
    private double _startRotation;
    private int _selStart = -1, _selEnd = -1;

    private static Brush Frozen(Brush b) { b.Freeze(); return b; }

    /// <summary>
    /// Livello usato nelle miniature: disegna solo le annotazioni della pagina del DataContext,
    /// senza selezioni né interazione.
    /// </summary>
    public bool IsThumbnail
    {
        get => _isThumbnail;
        set
        {
            _isThumbnail = value;
            if (!value) return;
            IsHitTestVisible = false;
            DataContextChanged += (_, e) => Attach(e.NewValue as PageViewModel);
            Loaded += (_, _) => Attach(DataContext as PageViewModel);
            Unloaded += (_, _) => Attach(null);
        }
    }

    private bool _isThumbnail;

    public void Attach(PageViewModel? page)
    {
        if (_page != null) _page.AnnotationsChanged -= OnAnnotationsChanged;
        if (_owner != null) _owner.PropertyChanged -= OnOwnerChanged;
        _page = page;
        _owner = page?.Owner;
        if (_page != null) _page.AnnotationsChanged += OnAnnotationsChanged;
        if (_owner != null) _owner.PropertyChanged += OnOwnerChanged;
        InvalidateVisual();
    }

    private void OnAnnotationsChanged(object? sender, EventArgs e) => InvalidateVisual();

    private void OnOwnerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.Tool)) _measure.Clear();
        if (e.PropertyName is nameof(MainViewModel.Tool) or nameof(MainViewModel.DisplayScale)
            or nameof(MainViewModel.SelectedAnnotation))
            InvalidateVisual();
    }

    private double Scale => _owner?.DisplayScale ?? 1;

    // ================================================================== disegno

    protected override void OnRender(DrawingContext dc)
    {
        // sfondo trasparente: rende il livello sensibile al tocco su tutta la pagina
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
        if (_page == null || _owner == null) return;

        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        foreach (var a in _page.Annotations.OfType<MarkupAnnotation>()) DrawAnnotation(dc, a, dpi);
        foreach (var a in _page.Annotations.Where(a => a is not MarkupAnnotation)) DrawAnnotation(dc, a, dpi);
        if (IsThumbnail) return; // miniatura: solo il contenuto, niente selezioni o anteprime

        // selezione di testo (copia)
        if (ReferenceEquals(_owner.TextSelectionPage, _page))
            foreach (var r in _owner.TextSelectionRects) dc.DrawRectangle(SelectionBrush, null, ToRect(r));

        // anteprime durante il trascinamento
        switch (_mode)
        {
            case Mode.TextSelect:
                foreach (var r in SelectionRects(out _)) dc.DrawRectangle(SelectionBrush, null, ToRect(r));
                break;
            case Mode.CreateShape:
                DrawAnnotation(dc, PreviewShape(), dpi);
                break;
            case Mode.CreateTextBox:
            {
                var pen = new Pen(AccentBrush, 1 / Scale) { DashStyle = DashStyles.Dash };
                dc.DrawRectangle(null, pen, new Rect(_start, _last));
                break;
            }
            case Mode.MeasureDrag:
                DrawMeasure(dc, PreviewMeasure(new[] { _start, _last }), dpi);
                break;
        }
        if (_measure.Count > 0 && _owner.IsMeasureTool)
            DrawMeasure(dc, PreviewMeasure(_measure.Append(_measureHover).ToList()), dpi);

        // oggetto selezionato
        if (ReferenceEquals(_owner.SelectedPage, _page) && _owner.SelectedAnnotation is { } sel && _owner.IsSelectTool)
            DrawSelection(dc, sel);
    }

    private void DrawSelection(DrawingContext dc, PageAnnotation sel)
    {
        var pen = new Pen(sel.Locked ? Brushes.SlateGray : AccentBrush, 1.5 / Scale) { DashStyle = DashStyles.Dash };
        if (sel is RotatableAnnotation st)
        {
            // cornice ruotata come l'oggetto
            var pad = 3 / Scale;
            dc.PushTransform(new RotateTransform(st.Rotation, st.CenterX, st.CenterY));
            var r = ToRect(st.Rect);
            r.Inflate(pad, pad);
            dc.DrawRectangle(null, pen, r);
            dc.Pop();
        }
        else
        {
            var b = ToRect(sel.Bounds);
            b.Inflate(3 / Scale, 3 / Scale);
            dc.DrawRectangle(null, pen, b);
        }

        if (sel.Locked)
        {
            DrawLockBadge(dc, sel);
            return;
        }
        if (_owner!.IsReadOnly) return;

        var handlePen = new Pen(AccentBrush, 1.5 / Scale);
        if (sel.CanResize)
        {
            var c = ResizeHandleCenter(sel);
            var size = 12 / Scale;
            dc.DrawRectangle(Brushes.White, handlePen, new Rect(c.X - size / 2, c.Y - size / 2, size, size));
        }
        if (sel is RotatableAnnotation stamp)
        {
            var top = RotatePoint(new Point(stamp.CenterX, stamp.Rect.Y - 3 / Scale), stamp);
            var knob = RotateHandleCenter(stamp);
            dc.DrawLine(handlePen, top, knob);
            dc.DrawEllipse(Brushes.White, handlePen, knob, 6.5 / Scale, 6.5 / Scale);
            // freccia circolare stilizzata
            var arc = new Pen(AccentBrush, 1.2 / Scale);
            dc.DrawEllipse(null, arc, knob, 3 / Scale, 3 / Scale);
        }
    }

    private void DrawLockBadge(DrawingContext dc, PageAnnotation sel)
    {
        var b = sel.Bounds;
        var s = 1 / Scale;
        var c = new Point(b.X + b.Width, b.Y);
        dc.DrawEllipse(Brushes.SlateGray, new Pen(Brushes.White, 1.5 * s), c, 11 * s, 11 * s);
        // lucchetto: corpo + archetto
        var body = new Rect(c.X - 5 * s, c.Y - 1 * s, 10 * s, 7 * s);
        dc.DrawRoundedRectangle(Brushes.White, null, body, 1.2 * s, 1.2 * s);
        var shackle = new StreamGeometry();
        using (var g = shackle.Open())
        {
            g.BeginFigure(new Point(c.X - 3 * s, c.Y - 1 * s), false, false);
            g.LineTo(new Point(c.X - 3 * s, c.Y - 3.5 * s), true, false);
            g.ArcTo(new Point(c.X + 3 * s, c.Y - 3.5 * s), new Size(3 * s, 3 * s), 0, false, SweepDirection.Clockwise, true, false);
            g.LineTo(new Point(c.X + 3 * s, c.Y - 1 * s), true, false);
        }
        dc.DrawGeometry(null, new Pen(Brushes.White, 1.6 * s), shackle);
    }

    /// <summary>Ruota un punto del riquadro non ruotato di un timbro attorno al suo centro.</summary>
    private static Point RotatePoint(Point p, RotatableAnnotation s)
    {
        var rad = s.Rotation * Math.PI / 180;
        double cos = Math.Cos(rad), sin = Math.Sin(rad);
        var dx = p.X - s.CenterX;
        var dy = p.Y - s.CenterY;
        return new Point(s.CenterX + dx * cos - dy * sin, s.CenterY + dx * sin + dy * cos);
    }

    /// <summary>Riporta un punto della pagina nel riferimento non ruotato del timbro.</summary>
    private static Point UnrotatePoint(Point p, RotatableAnnotation s)
    {
        var rad = -s.Rotation * Math.PI / 180;
        double cos = Math.Cos(rad), sin = Math.Sin(rad);
        var dx = p.X - s.CenterX;
        var dy = p.Y - s.CenterY;
        return new Point(s.CenterX + dx * cos - dy * sin, s.CenterY + dx * sin + dy * cos);
    }

    private Point ResizeHandleCenter(PageAnnotation a)
    {
        var pad = 3 / Scale;
        if (a is RotatableAnnotation s)
            return RotatePoint(new Point(s.Rect.X + s.Rect.Width + pad, s.Rect.Y + s.Rect.Height + pad), s);
        var b = a.Bounds;
        return new Point(b.X + b.Width + pad, b.Y + b.Height + pad);
    }

    private Point RotateHandleCenter(RotatableAnnotation s)
        => RotatePoint(new Point(s.CenterX, s.Rect.Y - 26 / Scale), s);

    private static bool Near(Point p, Point c, double radius) => (p - c).Length <= radius;

    private static Rect ToRect(PageRect r) => new(r.X, r.Y, Math.Max(0, r.Width), Math.Max(0, r.Height));

    private static Brush BrushOf(uint argb, double opacity = 1)
    {
        var c = InkTools.ToColor(argb);
        var b = new SolidColorBrush(Color.FromArgb((byte)(c.A * opacity), c.R, c.G, c.B));
        b.Freeze();
        return b;
    }

    private void DrawAnnotation(DrawingContext dc, PageAnnotation a, double dpi)
    {
        switch (a)
        {
            case MarkupAnnotation m:
                foreach (var r in m.Rects)
                {
                    var rect = ToRect(r);
                    if (m.Type == MarkupType.Highlight)
                    {
                        dc.DrawRectangle(BrushOf(m.Color, 0.42), null, rect);
                    }
                    else
                    {
                        var y = rect.Top + rect.Height * (m.Type == MarkupType.Underline ? 0.92 : 0.55);
                        dc.DrawLine(new Pen(BrushOf(m.Color), Math.Max(0.6, rect.Height * 0.07)),
                            new Point(rect.Left, y), new Point(rect.Right, y));
                    }
                }
                break;

            case NoteAnnotation n:
            {
                var r = ToRect(n.Bounds);
                r.Inflate(-1.5, -1.5);
                dc.DrawRoundedRectangle(BrushOf(n.Color), new Pen(new SolidColorBrush(Color.FromRgb(120, 100, 30)), 0.8), r, 3, 3);
                var linePen = new Pen(new SolidColorBrush(Color.FromRgb(90, 80, 40)), 1.2);
                for (var i = 0; i < 3; i++)
                {
                    var y = r.Top + 6.5 + i * 4.5;
                    dc.DrawLine(linePen, new Point(r.Left + 4.5, y), new Point(i == 2 ? r.Right - 9.5 : r.Right - 4.5, y));
                }
                break;
            }

            case TextBoxAnnotation t:
            {
                var r = ToRect(t.Rect);
                var turned = t.IsRotated;
                if (turned) dc.PushTransform(new RotateTransform(t.Rotation, t.CenterX, t.CenterY));
                Brush? fill = t.Fill != 0 ? BrushOf(t.Fill) : null;
                Pen? border = t.Border ? new Pen(BrushOf(t.Color), 1) : null;
                if (fill != null || border != null) dc.DrawRectangle(fill, border, r);
                if (r.Width > 8 && r.Height > 4 && !string.IsNullOrEmpty(t.Text))
                {
                    var ft = new FormattedText(t.Text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                        t.Bold ? Bold : Regular, t.FontSize, BrushOf(t.Color), dpi)
                    {
                        MaxTextWidth = r.Width - 8,
                        MaxTextHeight = Math.Max(1, r.Height - 4),
                        LineHeight = t.FontSize * 1.15,
                        Trimming = TextTrimming.None,
                    };
                    dc.PushClip(new RectangleGeometry(r));
                    dc.DrawText(ft, new Point(r.Left + 4, r.Top + 2));
                    dc.Pop();
                }
                else if (string.IsNullOrEmpty(t.Text))
                {
                    dc.DrawRectangle(null, new Pen(Brushes.Gray, 0.5) { DashStyle = DashStyles.Dot }, r);
                }
                if (turned) dc.Pop();
                break;
            }

            case ShapeAnnotation s:
                DrawShape(dc, s, dpi);
                break;

            case StampAnnotation st:
                DrawStamp(dc, st, dpi);
                break;

            case MeasureAnnotation me:
                DrawMeasure(dc, me, dpi);
                break;
        }
    }

    private MeasureAnnotation PreviewMeasure(IReadOnlyList<Point> pts) => new()
    {
        Mode = _owner!.MeasureMode == MeasureMode.Area && pts.Count < 3 ? MeasureMode.Perimeter : _owner.MeasureMode,
        Points = pts.Select(p => new PagePoint(p.X, p.Y)).ToList(),
        Scale = _owner.Settings.MeasureScale,
        Unit = _owner.Settings.MeasureUnit,
        Color = _owner.CurrentColor != 0 ? _owner.CurrentColor : 0xFF1F6FEB,
    };

    private void DrawMeasure(DrawingContext dc, MeasureAnnotation m, double dpi)
    {
        if (m.Points.Count < 2) return;
        var brush = BrushOf(m.Color);
        var pen = new Pen(brush, Math.Max(0.6, m.StrokeWidth)) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        var geo = new StreamGeometry();
        var closed = m.Mode == MeasureMode.Area && m.Points.Count > 2;
        using (var g = geo.Open())
        {
            g.BeginFigure(new Point(m.Points[0].X, m.Points[0].Y), closed, closed);
            for (var i = 1; i < m.Points.Count; i++) g.LineTo(new Point(m.Points[i].X, m.Points[i].Y), true, true);
        }
        Brush? fill = null;
        if (closed)
        {
            var c = (SolidColorBrush)brush;
            fill = new SolidColorBrush(Color.FromArgb(0x26, c.Color.R, c.Color.G, c.Color.B));
        }
        dc.DrawGeometry(fill, pen, geo);
        foreach (var p in m.Points) dc.DrawEllipse(brush, null, new Point(p.X, p.Y), 1.8, 1.8);

        // etichetta su fondo bianco, dimensione costante sullo schermo
        var a = m.LabelAnchor;
        var size = 11 / Scale;
        var ft = new FormattedText(m.Label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Bold, size, brush, dpi);
        var box = new Rect(a.X - ft.Width / 2 - 4 / Scale, a.Y - ft.Height / 2 - 2 / Scale, ft.Width + 8 / Scale, ft.Height + 4 / Scale);
        dc.DrawRoundedRectangle(Brushes.White, new Pen(brush, 0.8 / Scale), box, 3 / Scale, 3 / Scale);
        dc.DrawText(ft, new Point(box.X + 4 / Scale, box.Y + 2 / Scale));
    }

    /// <summary>Annulla la misura in corso (Esc o cambio di strumento).</summary>
    public void CancelMeasure()
    {
        if (_measure.Count == 0) return;
        _measure.Clear();
        InvalidateVisual();
    }

    private Point SnapMeasure(Point p)
    {
        var from = _mode == Mode.MeasureDrag ? _start : _measure.Count > 0 ? _measure[^1] : p;
        return (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? InkTools.SnapAngle(from, p) : p;
    }

    /// <summary>Punti di controllo dei festoni di una nuvola di revisione (stessa forma nel PDF).</summary>
    public static List<(Point A, Point C1, Point C2, Point B)> CloudArcs(Rect r, double width)
    {
        var arcs = new List<(Point, Point, Point, Point)>();
        var size = Math.Max(10, width * 5);
        var corners = new[] { r.TopLeft, r.TopRight, r.BottomRight, r.BottomLeft };
        var center = new Point(r.X + r.Width / 2, r.Y + r.Height / 2);
        for (var e = 0; e < 4; e++)
        {
            var a = corners[e];
            var b = corners[(e + 1) % 4];
            var len = (b - a).Length;
            var n = Math.Max(1, (int)Math.Round(len / size));
            var d = (b - a) / n;
            // normale verso l'esterno
            var normal = new Vector(d.Y, -d.X);
            normal.Normalize();
            var mid = a + (b - a) / 2;
            if ((mid + normal - center).Length < (mid - center).Length) normal = -normal;
            var bulge = d.Length * 0.6;
            for (var i = 0; i < n; i++)
            {
                var p = a + d * i;
                var q = a + d * (i + 1);
                arcs.Add((p, p + normal * bulge, q + normal * bulge, q));
            }
        }
        return arcs;
    }

    private static void DrawShape(DrawingContext dc, ShapeAnnotation s, double dpi)
    {
        if (s.Type is ShapeType.Cloud or ShapeType.Dimension or ShapeType.Callout or ShapeType.Marker)
        {
            DrawConstructionShape(dc, s, dpi);
            return;
        }
        var pen = new Pen(BrushOf(s.Color), Math.Max(0.3, s.StrokeWidth))
        {
            StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round,
        };
        Brush? fill = !s.IsLinear && s.Fill != 0 ? BrushOf(s.Fill) : null;
        var p1 = new Point(s.X1, s.Y1);
        var p2 = new Point(s.X2, s.Y2);
        switch (s.Type)
        {
            case ShapeType.Rectangle:
                dc.DrawRectangle(fill, pen, new Rect(p1, p2));
                break;
            case ShapeType.Ellipse:
            {
                var r = new Rect(p1, p2);
                dc.DrawEllipse(fill, pen, new Point(r.Left + r.Width / 2, r.Top + r.Height / 2), r.Width / 2, r.Height / 2);
                break;
            }
            default:
                dc.DrawLine(pen, p1, p2);
                if (s.Type == ShapeType.Arrow)
                {
                    var angle = Math.Atan2(p2.Y - p1.Y, p2.X - p1.X);
                    var len = Math.Max(8, s.StrokeWidth * 4);
                    var spread = 28 * Math.PI / 180;
                    var a = new Point(p2.X - len * Math.Cos(angle - spread), p2.Y - len * Math.Sin(angle - spread));
                    var b = new Point(p2.X - len * Math.Cos(angle + spread), p2.Y - len * Math.Sin(angle + spread));
                    dc.DrawLine(pen, p2, a);
                    dc.DrawLine(pen, p2, b);
                }
                break;
        }
    }

    /// <summary>Nuvola, quota, richiamo e marcatore numerato.</summary>
    private static void DrawConstructionShape(DrawingContext dc, ShapeAnnotation s, double dpi)
    {
        var brush = BrushOf(s.Color);
        var pen = new Pen(brush, Math.Max(0.3, s.StrokeWidth)) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        var p1 = new Point(s.X1, s.Y1);
        var p2 = new Point(s.X2, s.Y2);
        void ArrowHead(Point tip, Point from, bool filled)
        {
            var angle = Math.Atan2(tip.Y - from.Y, tip.X - from.X);
            var len = Math.Max(7, s.StrokeWidth * 4);
            var spread = 22 * Math.PI / 180;
            var a = new Point(tip.X - len * Math.Cos(angle - spread), tip.Y - len * Math.Sin(angle - spread));
            var b = new Point(tip.X - len * Math.Cos(angle + spread), tip.Y - len * Math.Sin(angle + spread));
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(a, filled, filled);
                c.LineTo(tip, true, true);
                c.LineTo(b, true, true);
            }
            dc.DrawGeometry(filled ? brush : null, pen, g);
        }

        switch (s.Type)
        {
            case ShapeType.Cloud:
            {
                var g = new StreamGeometry();
                var arcs = CloudArcs(new Rect(p1, p2), s.StrokeWidth);
                if (arcs.Count == 0) break;
                using (var c = g.Open())
                {
                    c.BeginFigure(arcs[0].A, s.Fill != 0, true);
                    foreach (var (_, c1, c2, b) in arcs) c.BezierTo(c1, c2, b, true, true);
                }
                dc.DrawGeometry(s.Fill != 0 ? BrushOf(s.Fill) : null, pen, g);
                break;
            }
            case ShapeType.Dimension:
            {
                dc.DrawLine(pen, p1, p2);
                ArrowHead(p1, p2, true);
                ArrowHead(p2, p1, true);
                // trattini di estremità
                var v = p2 - p1;
                if (v.Length < 1) break;
                var n = new Vector(-v.Y, v.X);
                n.Normalize();
                var t = Math.Max(5, s.StrokeWidth * 3);
                dc.DrawLine(pen, p1 - n * t, p1 + n * t);
                dc.DrawLine(pen, p2 - n * t, p2 + n * t);
                // misura sopra la linea, sempre leggibile
                var angle = Math.Atan2(v.Y, v.X) * 180 / Math.PI;
                if (angle > 90 || angle < -90) angle += 180;
                var ft = new FormattedText(s.DimensionLabel, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Bold,
                    Math.Max(7, s.StrokeWidth * 3 + 6), brush, dpi);
                var mid = p1 + v / 2;
                dc.PushTransform(new RotateTransform(angle, mid.X, mid.Y));
                var box = new Rect(mid.X - ft.Width / 2 - 2, mid.Y - ft.Height - 2, ft.Width + 4, ft.Height);
                dc.DrawRectangle(Brushes.White, null, box);
                dc.DrawText(ft, new Point(box.X + 2, box.Y));
                dc.Pop();
                break;
            }
            case ShapeType.Callout:
            {
                var box = s.CalloutBox;
                var r = new Rect(box.X, box.Y, box.Width, box.Height);
                var start = new Point(p2.X >= p1.X ? r.Left : r.Right, r.Top + r.Height / 2);
                dc.DrawLine(pen, start, p1);
                ArrowHead(p1, start, true);
                dc.DrawRectangle(Brushes.White, pen, r);
                var fs = Math.Max(8, s.StrokeWidth * 4 + 6);
                var ft = new FormattedText(s.Text ?? "", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Regular, fs, brush, dpi)
                {
                    MaxTextWidth = Math.Max(1, r.Width - 8),
                };
                dc.DrawText(ft, new Point(r.X + 4, r.Y + 4));
                break;
            }
            case ShapeType.Marker:
            {
                var radius = s.MarkerRadius;
                dc.DrawEllipse(s.Fill != 0 ? BrushOf(s.Fill) : Brushes.White, pen, p1, radius, radius);
                var ft = new FormattedText(s.Text ?? "", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Bold, radius * 1.1, brush, dpi);
                dc.DrawText(ft, new Point(p1.X - ft.Width / 2, p1.Y - ft.Height / 2));
                break;
            }
        }
    }

    private static void DrawStamp(DrawingContext dc, StampAnnotation s, double dpi)
    {
        var r = ToRect(s.Rect);
        if (r.Width < 1 || r.Height < 1) return;
        var rotated = Math.Abs(s.Rotation % 360) > 0.01;
        if (rotated) dc.PushTransform(new RotateTransform(s.Rotation, s.CenterX, s.CenterY));
        DrawStampContent(dc, s, r, dpi);
        if (rotated) dc.Pop();
    }

    /// <summary>Immagine decodificata, con cache per istanza della stringa e per contenuto (annulla/ripeti crea copie).</summary>
    public static ImageSource? CachedImage(string base64)
    {
        if (ImageByString.TryGetValue(base64, out var img)) return img;
        var key = (base64.GetHashCode(), base64.Length);
        if (ImageByContent.TryGetValue(key, out var weak) && weak.TryGetTarget(out var cached))
        {
            ImageByString.AddOrUpdate(base64, cached);
            return cached;
        }
        img = MainViewModel.DecodeImage(base64);
        if (img == null) return null;
        ImageByString.AddOrUpdate(base64, img);
        if (ImageByContent.Count > 64)
            foreach (var dead in ImageByContent.Where(kv => !kv.Value.TryGetTarget(out _)).Select(kv => kv.Key).ToList())
                ImageByContent.Remove(dead);
        ImageByContent[key] = new WeakReference<ImageSource>(img);
        return img;
    }

    private static void DrawStampContent(DrawingContext dc, StampAnnotation s, Rect r, double dpi)
    {
        switch (s.Kind)
        {
            case StampKind.Image:
            {
                if (s.ImageBase64 == null) break;
                var img = CachedImage(s.ImageBase64);
                if (img != null) dc.DrawImage(img, r);
                break;
            }
            case StampKind.Signature:
            {
                if (s.Strokes == null) break;
                foreach (var stroke in s.Strokes)
                {
                    var brush = BrushOf(stroke.Color | 0xFF000000);
                    var baseWidth = Math.Max(0.2, stroke.Width * r.Width);
                    var pts = stroke.Points;
                    if (pts.Count == 1)
                    {
                        dc.DrawEllipse(brush, null, new Point(r.Left + pts[0].X * r.Width, r.Top + pts[0].Y * r.Height), baseWidth / 2, baseWidth / 2);
                        continue;
                    }
                    for (var i = 1; i < pts.Count; i++)
                    {
                        var f = stroke.IgnorePressure ? 1 : InkStrokeData.PressureFactor((pts[i - 1].Pressure + pts[i].Pressure) / 2);
                        var pen = new Pen(brush, baseWidth * f) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                        dc.DrawLine(pen,
                            new Point(r.Left + pts[i - 1].X * r.Width, r.Top + pts[i - 1].Y * r.Height),
                            new Point(r.Left + pts[i].X * r.Width, r.Top + pts[i].Y * r.Height));
                    }
                }
                break;
            }
            default:
            {
                var brush = BrushOf(s.Color, 0.9);
                var inner = r;
                inner.Inflate(-1.5, -1.5);
                var radius = Math.Min(8, r.Height / 4);
                dc.DrawRoundedRectangle(null, new Pen(brush, 2.2), inner, radius, radius);

                var hasSub = !string.IsNullOrEmpty(s.Subtitle);
                var titleArea = hasSub ? r.Height * 0.58 : r.Height;
                var probe = new FormattedText(s.Title, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Bold, 1, brush, dpi);
                var size = Math.Min(titleArea * 0.55, probe.Width > 0 ? (r.Width - 14) / probe.Width : 20);
                size = Math.Max(4, size);
                var title = new FormattedText(s.Title, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Bold, size, brush, dpi);
                var titleTop = r.Top + (titleArea - title.Height) / 2 + (hasSub ? 1 : 0);
                dc.DrawText(title, new Point(r.Left + (r.Width - title.Width) / 2, titleTop));

                if (hasSub)
                {
                    var subProbe = new FormattedText(s.Subtitle!, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Regular, 1, brush, dpi);
                    var subSize = Math.Max(3.5, Math.Min(r.Height * 0.2, subProbe.Width > 0 ? (r.Width - 14) / subProbe.Width : 8));
                    var sub = new FormattedText(s.Subtitle!, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Regular, subSize, brush, dpi);
                    dc.DrawText(sub, new Point(r.Left + (r.Width - sub.Width) / 2, r.Bottom - r.Height * 0.16 - sub.Height * 0.85));
                }
                break;
            }
        }
    }

    // ================================================================== selezione e trascinamento

    private PageAnnotation? HitTestAnnotation(Point p)
    {
        if (_page == null) return null;
        var tolerance = 4 / Scale;
        for (var i = _page.Annotations.Count - 1; i >= 0; i--)
        {
            var a = _page.Annotations[i];
            switch (a)
            {
                case MarkupAnnotation m when m.Rects.Any(r => ToRect(r).Contains(p)):
                    return a;
                case ShapeAnnotation s when s.IsLinear:
                    if (DistanceToSegment(p, new Point(s.X1, s.Y1), new Point(s.X2, s.Y2)) <= s.StrokeWidth / 2 + tolerance)
                        return a;
                    break;
                case MarkupAnnotation:
                    break;
                case RotatableAnnotation st:
                {
                    var q = UnrotatePoint(p, st);
                    var r = ToRect(st.Rect);
                    r.Inflate(tolerance, tolerance);
                    if (r.Contains(q)) return a;
                    break;
                }
                default:
                {
                    var b = ToRect(a.Bounds);
                    b.Inflate(tolerance, tolerance);
                    if (b.Contains(p)) return a;
                    break;
                }
            }
        }
        return null;
    }

    private static double DistanceToSegment(Point p, Point a, Point b)
    {
        var dx = b.X - a.X; var dy = b.Y - a.Y;
        var len2 = dx * dx + dy * dy;
        var t = len2 < 1e-9 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len2, 0, 1);
        var cx = a.X + t * dx; var cy = a.Y + t * dy;
        return Math.Sqrt((p.X - cx) * (p.X - cx) + (p.Y - cy) * (p.Y - cy));
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (_page == null || _owner == null || !_owner.HasDocument) return;
        var p = e.GetPosition(this);
        _start = _last = p;
        _moved = false;
        e.Handled = true;

        switch (_owner.Tool)
        {
            case ToolKind.Select:
            {
                var sel = ReferenceEquals(_owner.SelectedPage, _page) ? _owner.SelectedAnnotation : null;
                if (sel != null && !sel.Locked && !_owner.IsReadOnly)
                {
                    var grab = 10 / Scale;
                    if (sel is RotatableAnnotation rs && Near(p, RotateHandleCenter(rs), grab))
                    {
                        _mode = Mode.Rotate;
                        _startRotation = rs.Rotation;
                        _before = _page.Snapshot();
                        CaptureMouse();
                        return;
                    }
                    if (sel.CanResize && Near(p, ResizeHandleCenter(sel), grab))
                    {
                        _mode = Mode.Resize;
                        _resizeOrigin = sel.Bounds;
                        if (sel is RotatableAnnotation ss)
                        {
                            _resizeOrigin = ss.Rect;
                            _resizeAnchor = RotatePoint(new Point(ss.Rect.X, ss.Rect.Y), ss);
                        }
                        _before = _page.Snapshot();
                        CaptureMouse();
                        return;
                    }
                }
                var hit = HitTestAnnotation(p);
                _owner.SelectAnnotation(_page, hit);
                if (hit == null) return;
                if (e.ClickCount >= 2)
                {
                    _owner.EditAnnotation(_page, hit);
                    return;
                }
                if (_owner.IsReadOnly) return;
                if (hit.Locked)
                {
                    _owner.ShowStatus(L.T("Oggetto bloccato: sbloccalo dalla barra per spostarlo o modificarlo"));
                    return;
                }
                _mode = Mode.Move;
                _before = _page.Snapshot();
                CaptureMouse();
                return;
            }
            case ToolKind.Text:
                _owner.CharsFor(_page);
                _selStart = _selEnd = NearestChar(p);
                if (_selStart < 0) return;
                _mode = Mode.TextSelect;
                CaptureMouse();
                InvalidateVisual();
                return;
            case ToolKind.Note:
                _owner.CreateNote(_page, p);
                return;
            case ToolKind.TextBox:
                _mode = Mode.CreateTextBox;
                CaptureMouse();
                return;
            case ToolKind.Shape:
                _mode = Mode.CreateShape;
                CaptureMouse();
                return;
            case ToolKind.Stamp:
                _owner.PlaceStamp(_page, p);
                return;
            case ToolKind.Measure:
            {
                if (_owner.MeasureMode == MeasureMode.Distance)
                {
                    _mode = Mode.MeasureDrag;
                    _start = _last = p;
                    CaptureMouse();
                    return;
                }
                var q = SnapMeasure(p);
                var closeArea = _owner.MeasureMode == MeasureMode.Area && _measure.Count >= 3 && (q - _measure[0]).Length < 10 / Scale;
                if (e.ClickCount >= 2 || closeArea)
                {
                    if (!closeArea && (_measure.Count == 0 || (q - _measure[^1]).Length > 2 / Scale)) _measure.Add(q);
                    var pts = _measure.ToList();
                    _measure.Clear();
                    _owner.CreateMeasure(_page, pts);
                }
                else
                {
                    _measure.Add(q);
                    _measureHover = q;
                }
                InvalidateVisual();
                e.Handled = true;
                return;
            }
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var p = e.GetPosition(this);
        if (_mode == Mode.None)
        {
            if (_measure.Count > 0 && _owner?.IsMeasureTool == true)
            {
                _measureHover = SnapMeasure(p);
                InvalidateVisual();
            }
            UpdateCursor(p);
            return;
        }
        if (_mode == Mode.MeasureDrag)
        {
            _last = SnapMeasure(p);
            InvalidateVisual();
            return;
        }
        if (_page == null || _owner == null) return;
        if ((p - _start).Length > 2 / Scale) _moved = true;

        switch (_mode)
        {
            case Mode.Move when _owner.SelectedAnnotation is { } a:
                a.Offset(p.X - _last.X, p.Y - _last.Y);
                break;
            case Mode.Resize when _owner.SelectedAnnotation is { } a:
                Resize(a, p);
                break;
            case Mode.Rotate when _owner.SelectedAnnotation is RotatableAnnotation s:
            {
                var angle = Math.Atan2(p.Y - s.CenterY, p.X - s.CenterX) * 180 / Math.PI + 90;
                angle = (angle % 360 + 360) % 360;
                var snapped = Math.Round(angle / 15) * 15;
                if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0 || Math.Abs(angle - snapped) < 4) angle = snapped;
                s.Rotation = angle % 360;
                _owner.ShowStatus(L.T("Rotazione {0:0}°", s.Rotation));
                break;
            }
            case Mode.TextSelect:
            {
                var i = NearestChar(p);
                if (i >= 0) _selEnd = i;
                break;
            }
            case Mode.CreateShape:
                if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0 && _owner.ShapeKind is ShapeType.Line or ShapeType.Arrow or ShapeType.Dimension or ShapeType.Callout)
                    p = InkTools.SnapAngle(_start, p);
                break;
        }
        _last = p;
        InvalidateVisual();
    }

    private void Resize(PageAnnotation a, Point p)
    {
        var o = _resizeOrigin;
        if (a is RotatableAnnotation s)
        {
            // l'angolo in alto a sinistra (ruotato) resta fermo; la maniglia segue la penna nel riferimento del timbro
            var pad = 3 / Scale;
            var rad = -s.Rotation * Math.PI / 180;
            double cos = Math.Cos(rad), sin = Math.Sin(rad);
            var vx = p.X - _resizeAnchor.X;
            var vy = p.Y - _resizeAnchor.Y;
            var lw = Math.Max(8, vx * cos - vy * sin - pad);
            var lh = Math.Max(6, vx * sin + vy * cos - pad);
            if (s is StampAnnotation && o.Width > 0 && o.Height > 0)
            {
                // proporzioni fisse: si usa la proiezione sulla diagonale
                var k = (lw * o.Width + lh * o.Height) / (o.Width * o.Width + o.Height * o.Height);
                k = Math.Max(k, 8 / o.Width);
                lw = o.Width * k;
                lh = o.Height * k;
            }
            var rot = s.Rotation * Math.PI / 180;
            double c2 = Math.Cos(rot), s2 = Math.Sin(rot);
            var cx = _resizeAnchor.X + (lw / 2) * c2 - (lh / 2) * s2;
            var cy = _resizeAnchor.Y + (lw / 2) * s2 + (lh / 2) * c2;
            s.Rect = new PageRect(cx - lw / 2, cy - lh / 2, lw, lh);
            return;
        }
        var w = Math.Max(8, p.X - o.X);
        var h = Math.Max(6, p.Y - o.Y);
        if (a is StampAnnotation { Kind: StampKind.Image or StampKind.Signature } && o.Width > 0 && o.Height > 0)
            h = w * o.Height / o.Width; // proporzioni fisse per immagini e firme
        a.Resize(new PageRect(o.X, o.Y, w, h));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_mode == Mode.None || _page == null || _owner == null) return;
        var mode = _mode;
        _mode = Mode.None;
        ReleaseMouseCapture();
        var p = _last;

        switch (mode)
        {
            case Mode.Move:
            case Mode.Resize:
            case Mode.Rotate:
                if (_moved && _before != null) _page.CommitAnnotations(_before);
                break;
            case Mode.TextSelect:
            {
                var rects = SelectionRects(out var text);
                if (rects.Count > 0) _owner.CompleteTextSelection(_page, rects, text);
                break;
            }
            case Mode.CreateShape:
                if ((p - _start).Length > 3 / Scale || _owner.ShapeKind == ShapeType.Marker)
                    _owner.CreateShape(_page, _start, p);
                break;
            case Mode.MeasureDrag:
            {
                var end = SnapMeasure(p);
                if ((end - _start).Length > 3 / Scale)
                    _owner.CreateMeasure(_page, new[] { _start, end });
                break;
            }
            case Mode.CreateTextBox:
            {
                var r = new Rect(_start, p);
                if (r.Width < 20 || r.Height < 12) r = new Rect(_start.X, _start.Y, 200, 40);
                _owner.CreateTextBox(_page, new PageRect(r.X, r.Y, r.Width, r.Height));
                break;
            }
        }
        _before = null;
        _selStart = _selEnd = -1;
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_mode is Mode.Move or Mode.Resize or Mode.Rotate && _moved && _before != null && _page != null)
            _page.CommitAnnotations(_before);
        _mode = Mode.None;
        _before = null;
        InvalidateVisual();
    }

    private void UpdateCursor(Point p)
    {
        if (_owner == null) return;
        Cursor = _owner.Tool switch
        {
            ToolKind.Text => Cursors.IBeam,
            ToolKind.Shape or ToolKind.TextBox => Cursors.Cross,
            ToolKind.Note or ToolKind.Stamp => Cursors.Hand,
            ToolKind.Select => SelectCursor(p),
            _ => null,
        };
    }

    private Cursor? SelectCursor(Point p)
    {
        if (_owner?.SelectedAnnotation is { Locked: false } sel && ReferenceEquals(_owner.SelectedPage, _page) && !_owner.IsReadOnly)
        {
            var grab = 10 / Scale;
            if (sel is RotatableAnnotation rs && Near(p, RotateHandleCenter(rs), grab)) return Cursors.Hand;
            if (sel.CanResize && Near(p, ResizeHandleCenter(sel), grab)) return Cursors.SizeNWSE;
        }
        var hit = HitTestAnnotation(p);
        return hit == null ? null : hit.Locked ? Cursors.Arrow : Cursors.SizeAll;
    }

    private ShapeAnnotation PreviewShape() => new()
    {
        Type = _owner?.ShapeKind ?? ShapeType.Rectangle,
        X1 = _start.X, Y1 = _start.Y, X2 = _last.X, Y2 = _last.Y,
        StrokeWidth = _owner?.CurrentWidth ?? 2,
        Color = _owner?.CurrentColor ?? 0xFFE5484D,
        Fill = _owner is { ShapeFilled: true } ? (0x40u << 24) | ((_owner?.CurrentColor ?? 0) & 0x00FFFFFF) : 0,
        Scale = _owner?.Settings.MeasureScale ?? 100,
        Unit = _owner?.Settings.MeasureUnit ?? "m",
        Text = _owner?.ShapeKind == ShapeType.Marker ? _owner.NextMarkerNumber().ToString() : _owner?.ShapeKind == ShapeType.Callout ? "…" : null,
    };

    // ================================================================== selezione del testo

    private int NearestChar(Point p)
    {
        if (_page?.Chars is not { Count: > 0 } chars) return -1;
        var best = -1;
        var bestDist = double.MaxValue;
        for (var i = 0; i < chars.Count; i++)
        {
            if (!chars[i].HasBox) continue;
            var r = ToRect(chars[i].Box);
            if (r.Contains(p)) return i;
            var dx = Math.Max(0, Math.Max(r.Left - p.X, p.X - r.Right));
            var dy = Math.Max(0, Math.Max(r.Top - p.Y, p.Y - r.Bottom));
            var d = dx * dx + dy * dy * 4; // la distanza verticale pesa di più: si resta sulla riga
            if (d < bestDist)
            {
                bestDist = d;
                best = i;
            }
        }
        return bestDist > 60 * 60 ? -1 : best;
    }

    /// <summary>Riquadri per riga dei caratteri selezionati e testo corrispondente.</summary>
    private List<PageRect> SelectionRects(out string text)
    {
        var rects = new List<PageRect>();
        text = "";
        if (_page?.Chars is not { } chars || _selStart < 0 || _selEnd < 0) return rects;
        var a = Math.Min(_selStart, _selEnd);
        var b = Math.Min(chars.Count - 1, Math.Max(_selStart, _selEnd));

        var sb = new System.Text.StringBuilder();
        Rect? line = null;
        for (var i = a; i <= b; i++)
        {
            var c = chars[i];
            sb.Append(c.Ch);
            if (!c.HasBox) continue;
            var r = ToRect(c.Box);
            if (line is { } l)
            {
                var midY = r.Top + r.Height / 2;
                var sameLine = midY >= l.Top && midY <= l.Bottom && r.Left >= l.Left - r.Height;
                if (sameLine)
                {
                    l.Union(r);
                    line = l;
                    continue;
                }
                rects.Add(Pad(l));
            }
            line = r;
        }
        if (line is { } last) rects.Add(Pad(last));
        text = sb.ToString().Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        return rects;
    }

    private static PageRect Pad(Rect r)
    {
        var pad = r.Height * 0.15;
        return new PageRect(r.X - pad * 0.3, r.Y - pad, r.Width + pad * 0.6, r.Height + 2 * pad);
    }
}
