using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Input.StylusPlugIns;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SPdf.Core.Ink;

namespace SPdf.App.Ink;

/// <summary>
/// Trama della matita: rumore granuloso tinto col colore del tratto, ripetuto ogni 24 punti.
/// I pennelli sono congelati (usabili anche dal thread di disegno della penna) e tenuti in cache per colore.
/// </summary>
public static class PencilTexture
{
    private const int Size = 96;
    private const double TilePoints = 24;
    private static readonly Dictionary<Color, Brush> Cache = new();
    private static byte[]? _noise;

    public static Brush BrushFor(Color color)
    {
        lock (Cache)
        {
            if (Cache.TryGetValue(color, out var cached)) return cached;
            var brush = Create(color);
            Cache[color] = brush;
            return brush;
        }
    }

    private static byte[] Noise()
    {
        if (_noise != null) return _noise;
        // rumore "a grani": valori casuali con qualche granello più marcato, sfumati sul vicino
        var rnd = new Random(12345);
        var raw = new double[Size * Size];
        for (var i = 0; i < raw.Length; i++)
        {
            var v = rnd.NextDouble();
            raw[i] = v < 0.08 ? 0.15 : 0.45 + 0.55 * v;
        }
        var result = new byte[Size * Size];
        for (var y = 0; y < Size; y++)
        for (var x = 0; x < Size; x++)
        {
            var sum = raw[y * Size + x] * 2;
            sum += raw[y * Size + (x + 1) % Size];
            sum += raw[((y + 1) % Size) * Size + x];
            result[y * Size + x] = (byte)Math.Clamp(sum / 4 * 255, 0, 255);
        }
        _noise = result;
        return result;
    }

    private static Brush Create(Color color)
    {
        var noise = Noise();
        var pixels = new byte[Size * Size * 4];
        var baseAlpha = color.A / 255.0;
        for (var i = 0; i < noise.Length; i++)
        {
            var a = baseAlpha * noise[i] / 255.0;
            // BGRA premoltiplicato
            pixels[i * 4] = (byte)(color.B * a);
            pixels[i * 4 + 1] = (byte)(color.G * a);
            pixels[i * 4 + 2] = (byte)(color.R * a);
            pixels[i * 4 + 3] = (byte)(255 * a);
        }
        var bmp = BitmapSource.Create(Size, Size, 96, 96, PixelFormats.Pbgra32, null, pixels, Size * 4);
        bmp.Freeze();
        var brush = new ImageBrush(bmp)
        {
            TileMode = TileMode.Tile,
            Viewport = new Rect(0, 0, TilePoints, TilePoints),
            ViewportUnits = BrushMappingMode.Absolute,
            Stretch = Stretch.Fill,
        };
        RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.NearestNeighbor);
        brush.Freeze();
        return brush;
    }
}

/// <summary>Tratto di matita: stessa forma di un tratto normale, riempito con la trama granulosa.</summary>
public sealed class PencilStroke : Stroke
{
    public PencilStroke(StylusPointCollection points, DrawingAttributes da) : base(points, da) { }

    protected override void DrawCore(DrawingContext drawingContext, DrawingAttributes drawingAttributes)
    {
        var geometry = GetGeometry(drawingAttributes);
        drawingContext.DrawGeometry(PencilTexture.BrushFor(drawingAttributes.Color), null, geometry);
    }

    public override Stroke Clone()
    {
        var clone = new PencilStroke(StylusPoints.Clone(), DrawingAttributes.Clone());
        foreach (var id in GetPropertyDataIds())
            clone.AddPropertyData(id, GetPropertyData(id));
        return clone;
    }
}

/// <summary>Disegno in tempo reale: la matita mostra la grana già mentre si scrive.</summary>
public sealed class SpdfDynamicRenderer : DynamicRenderer
{
    private volatile bool _suppressAll;
    private bool _suppressCurrent;

    /// <summary>Esponente della curva di pressione (1 = lineare). Impostato dalle impostazioni.</summary>
    public static double PressureCurve { get; set; } = 1.0;

    /// <summary>Con il tasto della penna premuto non si disegna (linea dritta o gomma).</summary>
    public static bool BarrelSuppresses { get; set; } = true;

    /// <summary>Applica la curva di pressione ai punti della penna, prima che diventino tratto.</summary>
    private static void ApplyCurve(RawStylusInput input)
    {
        var gamma = PressureCurve;
        if (Math.Abs(gamma - 1) < 0.01) return;
        var pts = input.GetStylusPoints();
        if (!pts.Description.HasProperty(StylusPointProperties.NormalPressure)) return;
        for (var i = 0; i < pts.Count; i++)
        {
            var p = pts[i];
            p.PressureFactor = (float)Math.Clamp(Math.Pow(p.PressureFactor, gamma), 0.0, 1.0);
            pts[i] = p;
        }
        input.SetStylusPoints(pts);
    }

    /// <summary>Spegne il disegno in tempo reale (strumento Linea: si vede solo l'anteprima della linea).</summary>
    public bool SuppressAll
    {
        get => _suppressAll;
        set => _suppressAll = value;
    }

    private static bool BarrelPressed(RawStylusInput input)
    {
        var pts = input.GetStylusPoints();
        return pts.Count > 0
               && pts.Description.HasProperty(StylusPointProperties.BarrelButton)
               && pts[0].GetPropertyValue(StylusPointProperties.BarrelButton) != 0;
    }

    // Con il tasto della penna premuto non si disegna a mano libera: si traccia la linea dritta
    protected override void OnStylusDown(RawStylusInput rawStylusInput)
    {
        ApplyCurve(rawStylusInput);
        _suppressCurrent = _suppressAll || (BarrelSuppresses && BarrelPressed(rawStylusInput));
        if (_suppressCurrent) return;
        base.OnStylusDown(rawStylusInput);
    }

    protected override void OnStylusMove(RawStylusInput rawStylusInput)
    {
        ApplyCurve(rawStylusInput);
        if (_suppressCurrent) return;
        base.OnStylusMove(rawStylusInput);
    }

    protected override void OnStylusUp(RawStylusInput rawStylusInput)
    {
        ApplyCurve(rawStylusInput);
        if (_suppressCurrent)
        {
            _suppressCurrent = false;
            return;
        }
        base.OnStylusUp(rawStylusInput);
    }

    protected override void OnDraw(DrawingContext drawingContext, StylusPointCollection stylusPoints, Geometry geometry, Brush fillBrush)
    {
        var da = DrawingAttributes;
        if (da != null && da.ContainsPropertyData(InkTools.KindProperty)
            && da.GetPropertyData(InkTools.KindProperty) is int k && k == (int)PenKind.Pencil)
        {
            fillBrush = PencilTexture.BrushFor(da.Color);
        }
        base.OnDraw(drawingContext, stylusPoints, geometry, fillBrush);
    }
}

/// <summary>InkCanvas di S-PDF: disegno in tempo reale personalizzato e tratti di matita con trama.</summary>
public sealed class SpdfInkCanvas : InkCanvas
{
    public SpdfInkCanvas()
    {
        LiveRenderer = new SpdfDynamicRenderer();
        DynamicRenderer = LiveRenderer;
    }

    public SpdfDynamicRenderer LiveRenderer { get; }

    /// <summary>Sospende la registrazione di annulla/ripeti durante la sostituzione del tratto.</summary>
    public Func<IDisposable>? SuspendRecording { get; set; }

    /// <summary>Un tratto appena raccolto è stato sostituito (es. dalla versione "matita").</summary>
    public event Action<Stroke, Stroke>? StrokeReplaced;

    /// <summary>Levigatura dei tratti raccolti: 0 nessuna, 1 leggera, 2 forte.</summary>
    public static int Smoothing { get; set; } = 1;

    /// <summary>Media mobile sui punti (estremi fermi): toglie il tremolio senza cambiare la forma.</summary>
    public static void Smooth(Stroke stroke, int level)
    {
        if (level <= 0 || stroke.StylusPoints.Count < 5) return;
        var pts = stroke.StylusPoints;
        var copy = pts.Clone();
        for (var pass = 0; pass < level; pass++)
        {
            for (var i = 1; i < pts.Count - 1; i++)
            {
                var a = copy[i - 1];
                var b = copy[i];
                var c = copy[i + 1];
                var p = pts[i];
                p.X = (a.X + 2 * b.X + c.X) / 4;
                p.Y = (a.Y + 2 * b.Y + c.Y) / 4;
                pts[i] = p;
            }
            copy = pts.Clone();
        }
    }

    /// <summary>Forme disegnate a mano trasformate in forme pulite.</summary>
    public static bool RecognizeShapes { get; set; }

    /// <summary>Bordo del righello in coordinate di questo InkCanvas (null se il righello è nascosto).</summary>
    public static Func<SpdfInkCanvas, (Point A, Point B, double Tolerance)?>? RulerEdge { get; set; }

    /// <summary>Se il tratto corre lungo il bordo del righello lo proietta sul bordo (linea perfetta).</summary>
    private static bool SnapToRuler(Stroke stroke, Point a, Point b, double tolerance)
    {
        var pts = stroke.StylusPoints;
        if (pts.Count < 2) return false;
        var d = b - a;
        var len2 = d.LengthSquared;
        if (len2 < 1) return false;
        double Dist(StylusPoint p) => Math.Abs(d.X * (a.Y - p.Y) - (a.X - p.X) * d.Y) / Math.Sqrt(len2);
        if (Dist(pts[0]) > tolerance || pts.Average(Dist) > tolerance * 1.5) return false;
        var copy = pts.Clone();
        for (var i = 0; i < copy.Count; i++)
        {
            var p = copy[i];
            var t = ((p.X - a.X) * d.X + (p.Y - a.Y) * d.Y) / len2;
            p.X = a.X + t * d.X;
            p.Y = a.Y + t * d.Y;
            copy[i] = p;
        }
        stroke.StylusPoints = copy;
        return true;
    }

    /// <summary>I tratti raccolti vengono scartati (secondo dito: è un gesto di zoom, non scrittura).</summary>
    public bool DiscardStrokes { get; set; }

    /// <summary>Un tratto è stato scartato subito dopo la raccolta.</summary>
    public event Action<Stroke>? StrokeDiscarded;

    protected override void OnStrokeCollected(InkCanvasStrokeCollectedEventArgs e)
    {
        var stroke = e.Stroke;
        if (DiscardStrokes)
        {
            using (SuspendRecording?.Invoke())
                Strokes.Remove(stroke);
            StrokeDiscarded?.Invoke(stroke);
            return;
        }
        if (RulerEdge?.Invoke(this) is { } ruler && SnapToRuler(stroke, ruler.A, ruler.B, ruler.Tolerance))
        {
            // tratto lungo il righello: già dritto
        }
        else if (RecognizeShapes && ShapeRecognizer.Recognize(stroke.StylusPoints) is { } shape)
        {
            stroke.StylusPoints = shape;
        }
        else
        {
            Smooth(stroke, Smoothing);
        }
        if (stroke is not PencilStroke && InkTools.KindOf(stroke) == PenKind.Pencil)
        {
            var pencil = new PencilStroke(stroke.StylusPoints, stroke.DrawingAttributes);
            foreach (var id in stroke.GetPropertyDataIds())
                pencil.AddPropertyData(id, stroke.GetPropertyData(id));
            using (SuspendRecording?.Invoke())
            {
                Strokes.Remove(stroke);
                Strokes.Add(pencil);
            }
            StrokeReplaced?.Invoke(stroke, pencil);
            base.OnStrokeCollected(new InkCanvasStrokeCollectedEventArgs(pencil));
            return;
        }
        base.OnStrokeCollected(e);
    }
}
