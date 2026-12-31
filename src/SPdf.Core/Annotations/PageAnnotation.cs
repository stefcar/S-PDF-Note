using System.Text.Json;
using System.Text.Json.Serialization;
using SPdf.Core.Ink;

namespace SPdf.Core.Annotations;

public enum MarkupType { Highlight = 0, Underline = 1, StrikeOut = 2 }

public enum ShapeType
{
    Rectangle = 0, Ellipse = 1, Line = 2, Arrow = 3,

    /// <summary>Nuvola di revisione (rettangolo a festoni).</summary>
    Cloud = 4,

    /// <summary>Quota: linea con frecce e misura in scala.</summary>
    Dimension = 5,

    /// <summary>Richiamo: freccia verso un punto con un testo all'altro capo.</summary>
    Callout = 6,

    /// <summary>Marcatore numerato (cerchio con numero progressivo).</summary>
    Marker = 7,
}

public enum StampKind { Text = 0, Image = 1, Signature = 2 }

/// <summary>
/// Annotazione di S-PDF diversa dai tratti a mano libera. Coordinate di visualizzazione della pagina
/// (punti, origine in alto a sinistra, rotazione applicata); nel PDF vengono salvate nello spazio utente.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "t")]
[JsonDerivedType(typeof(MarkupAnnotation), "markup")]
[JsonDerivedType(typeof(NoteAnnotation), "note")]
[JsonDerivedType(typeof(TextBoxAnnotation), "text")]
[JsonDerivedType(typeof(ShapeAnnotation), "shape")]
[JsonDerivedType(typeof(StampAnnotation), "stamp")]
[JsonDerivedType(typeof(MeasureAnnotation), "measure")]
public abstract class PageAnnotation
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>Colore principale ARGB.</summary>
    public uint Color { get; set; } = 0xFFE5484D;

    public string? Author { get; set; }
    public DateTime Modified { get; set; } = DateTime.Now;

    /// <summary>Bloccato: non si sposta né si ridimensiona (si può scrivere sopra senza toccarlo).</summary>
    public bool Locked { get; set; }

    /// <summary>
    /// Rotazione della pagina di un quarto di giro (+90 orario, -90 antiorario): la geometria segue la pagina.
    /// </summary>
    public virtual void RotateWithPage(Func<double, double, (double X, double Y)> f, int delta) => Map(f);

    /// <summary>Riquadro occupato, per selezione e disegno.</summary>
    [JsonIgnore]
    public abstract PageRect Bounds { get; }

    /// <summary>Applica una trasformazione di coordinate a tutta la geometria.</summary>
    public abstract void Map(Func<double, double, (double X, double Y)> f);

    public abstract void Offset(double dx, double dy);

    /// <summary>Ridimensiona nel nuovo riquadro (non tutte le annotazioni lo consentono).</summary>
    [JsonIgnore] public virtual bool CanResize => true;

    public virtual void Resize(PageRect target)
    {
        var b = Bounds;
        if (b.Width < 0.01 || b.Height < 0.01) return;
        var sx = target.Width / b.Width;
        var sy = target.Height / b.Height;
        Map((x, y) => (target.X + (x - b.X) * sx, target.Y + (y - b.Y) * sy));
    }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static PageAnnotation? FromJson(string json)
    {
        try { return JsonSerializer.Deserialize<PageAnnotation>(json, Json); }
        catch { return null; }
    }

    public PageAnnotation Clone() => FromJson(ToJson())!;

    protected static PageRect MapRect(PageRect r, Func<double, double, (double X, double Y)> f)
    {
        var (x1, y1) = f(r.X, r.Y);
        var (x2, y2) = f(r.X + r.Width, r.Y + r.Height);
        return new PageRect(Math.Min(x1, x2), Math.Min(y1, y2), Math.Abs(x2 - x1), Math.Abs(y2 - y1));
    }

    protected static PageRect Union(IEnumerable<PageRect> rects)
    {
        double l = double.MaxValue, t = double.MaxValue, r = double.MinValue, b = double.MinValue;
        foreach (var x in rects)
        {
            l = Math.Min(l, x.X); t = Math.Min(t, x.Y);
            r = Math.Max(r, x.X + x.Width); b = Math.Max(b, x.Y + x.Height);
        }
        return l == double.MaxValue ? new PageRect(0, 0, 0, 0) : new PageRect(l, t, r - l, b - t);
    }
}

/// <summary>Evidenziazione, sottolineatura o barratura di testo.</summary>
public sealed class MarkupAnnotation : PageAnnotation
{
    public MarkupType Type { get; set; }

    /// <summary>Un riquadro per riga di testo.</summary>
    public List<PageRect> Rects { get; set; } = new();

    /// <summary>Testo coperto (per i commenti e la ricerca).</summary>
    public string? Text { get; set; }

    [JsonIgnore] public override PageRect Bounds => Union(Rects);
    [JsonIgnore] public override bool CanResize => false;

    public override void Map(Func<double, double, (double X, double Y)> f)
        => Rects = Rects.Select(r => MapRect(r, f)).ToList();

    public override void Offset(double dx, double dy)
        => Rects = Rects.Select(r => r with { X = r.X + dx, Y = r.Y + dy }).ToList();
}

/// <summary>Nota (post-it) con testo.</summary>
public sealed class NoteAnnotation : PageAnnotation
{
    public const double IconSize = 24;

    public double X { get; set; }
    public double Y { get; set; }
    public string Text { get; set; } = "";

    [JsonIgnore] public override PageRect Bounds => new(X, Y, IconSize, IconSize);
    [JsonIgnore] public override bool CanResize => false;

    public override void Map(Func<double, double, (double X, double Y)> f)
    {
        // si trasforma il centro dell'icona, che resta diritta
        var (cx, cy) = f(X + IconSize / 2, Y + IconSize / 2);
        X = cx - IconSize / 2;
        Y = cy - IconSize / 2;
    }

    public override void Offset(double dx, double dy) { X += dx; Y += dy; }
}

/// <summary>Casella di testo.</summary>
public sealed class TextBoxAnnotation : RotatableAnnotation
{
    public string Text { get; set; } = "";
    public double FontSize { get; set; } = 12;
    public bool Bold { get; set; }

    /// <summary>Sfondo ARGB; 0 = trasparente.</summary>
    public uint Fill { get; set; }

    public bool Border { get; set; }
}

/// <summary>Rettangolo, ellisse, linea o freccia.</summary>
public sealed class ShapeAnnotation : PageAnnotation
{
    public ShapeType Type { get; set; }
    public double X1 { get; set; }
    public double Y1 { get; set; }
    public double X2 { get; set; }
    public double Y2 { get; set; }
    public double StrokeWidth { get; set; } = 2;

    /// <summary>Riempimento ARGB; 0 = nessuno.</summary>
    public uint Fill { get; set; }

    /// <summary>Testo del richiamo o numero del marcatore.</summary>
    public string? Text { get; set; }

    /// <summary>Quote: scala 1:Scale e unità della misura.</summary>
    public double Scale { get; set; } = 100;
    public string Unit { get; set; } = "m";

    [JsonIgnore] public bool IsLinear => Type is ShapeType.Line or ShapeType.Arrow or ShapeType.Dimension or ShapeType.Callout;

    /// <summary>Etichetta della quota (lunghezza alla scala del disegno).</summary>
    [JsonIgnore]
    public string DimensionLabel
    {
        get
        {
            var len = Math.Sqrt((X2 - X1) * (X2 - X1) + (Y2 - Y1) * (Y2 - Y1)) * 25.4 / 72.0 * Scale;
            var f = Unit switch { "mm" => 1.0, "cm" => 10.0, _ => 1000.0 };
            var it = System.Globalization.CultureInfo.GetCultureInfo("it-IT");
            return (len / f).ToString(Unit == "mm" ? "N0" : "N2", it) + " " + Unit;
        }
    }

    /// <summary>Riquadro del testo del richiamo, accanto al punto finale (X2, Y2).</summary>
    [JsonIgnore]
    public PageRect CalloutBox
    {
        get
        {
            var lines = (Text ?? "").Split('\n');
            var fs = Math.Max(8, StrokeWidth * 4 + 6);
            var w = Math.Max(30, lines.Max(l => l.Length) * fs * 0.55 + 10);
            var h = lines.Length * fs * 1.3 + 8;
            var x = X2 >= X1 ? X2 : X2 - w;
            return new PageRect(x, Y2 - h / 2, w, h);
        }
    }

    /// <summary>Raggio del marcatore numerato.</summary>
    [JsonIgnore] public double MarkerRadius => Math.Max(8, Math.Sqrt((X2 - X1) * (X2 - X1) + (Y2 - Y1) * (Y2 - Y1)));

    [JsonIgnore] public override PageRect Bounds
    {
        get
        {
            if (Type == ShapeType.Marker)
            {
                var r = MarkerRadius + StrokeWidth;
                return new PageRect(X1 - r, Y1 - r, 2 * r, 2 * r);
            }
            if (Type == ShapeType.Callout)
            {
                var box = CalloutBox;
                var l0 = Math.Min(X1, box.X) - 6; var t0 = Math.Min(Y1, box.Y) - 6;
                var r0 = Math.Max(X1, box.X + box.Width) + 6; var b0 = Math.Max(Y1, box.Y + box.Height) + 6;
                return new PageRect(l0, t0, r0 - l0, b0 - t0);
            }
            var pad = Type == ShapeType.Dimension ? Math.Max(StrokeWidth * 3, 16)
                : Type == ShapeType.Cloud ? Math.Max(StrokeWidth * 2 + 6, 8)
                : IsLinear ? Math.Max(StrokeWidth * 3, 4) : StrokeWidth / 2;
            var l = Math.Min(X1, X2) - pad;
            var t = Math.Min(Y1, Y2) - pad;
            return new PageRect(l, t, Math.Abs(X2 - X1) + 2 * pad, Math.Abs(Y2 - Y1) + 2 * pad);
        }
    }

    public override void Map(Func<double, double, (double X, double Y)> f)
    {
        (X1, Y1) = f(X1, Y1);
        (X2, Y2) = f(X2, Y2);
    }

    public override void Offset(double dx, double dy) { X1 += dx; X2 += dx; Y1 += dy; Y2 += dy; }

    public override void Resize(PageRect target)
    {
        if (Type == ShapeType.Marker)
        {
            var r = Math.Max(8, Math.Min(target.Width, target.Height) / 2 - StrokeWidth);
            X1 = target.X + target.Width / 2; Y1 = target.Y + target.Height / 2;
            X2 = X1 + r; Y2 = Y1;
            return;
        }
        // le forme si ridimensionano sui punti, senza il margine del tratto
        var l = Math.Min(X1, X2); var t = Math.Min(Y1, Y2);
        var w = Math.Abs(X2 - X1); var h = Math.Abs(Y2 - Y1);
        var b = Bounds;
        var padX = (b.Width - w) / 2; var padY = (b.Height - h) / 2;
        var nl = target.X + padX; var nt = target.Y + padY;
        var nw = Math.Max(1, target.Width - 2 * padX); var nh = Math.Max(1, target.Height - 2 * padY);
        double Sx(double x) => w < 0.01 ? nl : nl + (x - l) * nw / w;
        double Sy(double y) => h < 0.01 ? nt : nt + (y - t) * nh / h;
        (X1, Y1, X2, Y2) = (Sx(X1), Sy(Y1), Sx(X2), Sy(Y2));
    }
}

/// <summary>Timbro di testo, immagine (anche incollata) o firma grafica. Può essere ruotato.</summary>
public sealed class StampAnnotation : RotatableAnnotation
{
    public StampKind Kind { get; set; }

    public string Title { get; set; } = "";
    public string? Subtitle { get; set; }

    /// <summary>Immagine PNG/JPG in Base64 (timbri immagine e immagini incollate).</summary>
    public string? ImageBase64 { get; set; }

    /// <summary>Firma grafica: tratti con coordinate relative al riquadro (0..1).</summary>
    public List<InkStrokeData>? Strokes { get; set; }
}

/// <summary>Oggetto con un riquadro che può ruotare attorno al centro (timbri, immagini, caselle di testo).</summary>
public abstract class RotatableAnnotation : PageAnnotation
{
    /// <summary>Riquadro non ruotato (la rotazione avviene attorno al suo centro).</summary>
    public PageRect Rect { get; set; }

    /// <summary>Rotazione in gradi, senso orario come appare sulla pagina.</summary>
    public double Rotation { get; set; }

    [JsonIgnore] public double CenterX => Rect.X + Rect.Width / 2;
    [JsonIgnore] public double CenterY => Rect.Y + Rect.Height / 2;
    [JsonIgnore] public bool IsRotated => Math.Abs(Rotation % 360) > 0.01;

    /// <summary>I quattro angoli del riquadro ruotato: alto-sx, alto-dx, basso-dx, basso-sx.</summary>
    public (double X, double Y)[] Corners()
    {
        var rad = Rotation * Math.PI / 180;
        var cos = Math.Cos(rad);
        var sin = Math.Sin(rad);
        var hw = Rect.Width / 2;
        var hh = Rect.Height / 2;
        (double, double) P(double dx, double dy) => (CenterX + dx * cos - dy * sin, CenterY + dx * sin + dy * cos);
        return new[] { P(-hw, -hh), P(hw, -hh), P(hw, hh), P(-hw, hh) };
    }

    [JsonIgnore]
    public override PageRect Bounds
    {
        get
        {
            if (!IsRotated) return Rect;
            var c = Corners();
            var l = c.Min(p => p.X); var t = c.Min(p => p.Y);
            return new PageRect(l, t, c.Max(p => p.X) - l, c.Max(p => p.Y) - t);
        }
    }

    public override void Map(Func<double, double, (double X, double Y)> f) => Rect = MapRect(Rect, f);
    public override void Offset(double dx, double dy) => Rect = Rect with { X = Rect.X + dx, Y = Rect.Y + dy };

    public override void Resize(PageRect target)
    {
        if (!IsRotated) Rect = target;
        else base.Resize(target);
    }

    public override void RotateWithPage(Func<double, double, (double X, double Y)> f, int delta)
    {
        var (cx, cy) = f(CenterX, CenterY);
        Rect = new PageRect(cx - Rect.Width / 2, cy - Rect.Height / 2, Rect.Width, Rect.Height);
        Rotation = ((Rotation + delta) % 360 + 360) % 360;
    }
}

/// <summary>Punto della pagina (coordinate di visualizzazione).</summary>
public readonly record struct PagePoint(double X, double Y);

/// <summary>
/// Misura su un disegno in scala: distanza (2 punti), perimetro (spezzata) o area (poligono).
/// Il valore si calcola dalla geometria e dalla scala 1:Scale.
/// </summary>
public sealed class MeasureAnnotation : PageAnnotation
{
    public SPdf.Core.Settings.MeasureMode Mode { get; set; }
    public List<PagePoint> Points { get; set; } = new();

    /// <summary>Scala del disegno 1:Scale.</summary>
    public double Scale { get; set; } = 100;

    /// <summary>"m", "cm" o "mm".</summary>
    public string Unit { get; set; } = "m";

    public double StrokeWidth { get; set; } = 1.2;

    [JsonIgnore] public override bool CanResize => false;

    /// <summary>Millimetri reali per punto tipografico, alla scala del disegno.</summary>
    [JsonIgnore] public double RealMmPerPoint => 25.4 / 72.0 * Scale;

    private double UnitFactor => Unit switch { "mm" => 1, "cm" => 10, _ => 1000 };

    /// <summary>Lunghezza della spezzata (aperta) o del perimetro (area), in punti.</summary>
    [JsonIgnore]
    public double LengthPt
    {
        get
        {
            double sum = 0;
            for (var i = 1; i < Points.Count; i++) sum += Dist(Points[i - 1], Points[i]);
            if (Mode == SPdf.Core.Settings.MeasureMode.Area && Points.Count > 2) sum += Dist(Points[^1], Points[0]);
            return sum;
        }
    }

    [JsonIgnore]
    public double AreaPt2
    {
        get
        {
            if (Points.Count < 3) return 0;
            double a = 0;
            for (int i = 0, j = Points.Count - 1; i < Points.Count; j = i++)
                a += (Points[j].X + Points[i].X) * (Points[j].Y - Points[i].Y);
            return Math.Abs(a / 2);
        }
    }

    /// <summary>Valore nell'unità scelta (lunghezza o area).</summary>
    [JsonIgnore]
    public double Value => Mode == SPdf.Core.Settings.MeasureMode.Area
        ? AreaPt2 * RealMmPerPoint * RealMmPerPoint / (UnitFactor * UnitFactor)
        : LengthPt * RealMmPerPoint / UnitFactor;

    [JsonIgnore]
    public string Label
    {
        get
        {
            var it = System.Globalization.CultureInfo.GetCultureInfo("it-IT");
            var digits = Unit == "mm" ? "N0" : "N2";
            return Mode switch
            {
                SPdf.Core.Settings.MeasureMode.Area => $"{Value.ToString(digits, it)} {Unit}²",
                SPdf.Core.Settings.MeasureMode.Perimeter => $"P = {Value.ToString(digits, it)} {Unit}",
                _ => $"{Value.ToString(digits, it)} {Unit}",
            };
        }
    }

    /// <summary>Punto in cui scrivere il valore: metà della distanza, baricentro dell'area, metà della spezzata.</summary>
    [JsonIgnore]
    public PagePoint LabelAnchor
    {
        get
        {
            if (Points.Count == 0) return new PagePoint(0, 0);
            if (Mode == SPdf.Core.Settings.MeasureMode.Area && Points.Count > 2)
                return new PagePoint(Points.Average(p => p.X), Points.Average(p => p.Y));
            var half = LengthPt / 2;
            for (var i = 1; i < Points.Count; i++)
            {
                var d = Dist(Points[i - 1], Points[i]);
                if (half <= d && d > 0)
                {
                    var t = half / d;
                    return new PagePoint(Points[i - 1].X + (Points[i].X - Points[i - 1].X) * t, Points[i - 1].Y + (Points[i].Y - Points[i - 1].Y) * t);
                }
                half -= d;
            }
            return Points[0];
        }
    }

    [JsonIgnore]
    public override PageRect Bounds
    {
        get
        {
            if (Points.Count == 0) return new PageRect(0, 0, 0, 0);
            var l = Points.Min(p => p.X); var t = Points.Min(p => p.Y);
            var r = Points.Max(p => p.X); var b = Points.Max(p => p.Y);
            var a = LabelAnchor;
            // spazio per l'etichetta (circa 90×16 pt centrata sul punto)
            l = Math.Min(l, a.X - 48); r = Math.Max(r, a.X + 48);
            t = Math.Min(t, a.Y - 20); b = Math.Max(b, a.Y + 6);
            return new PageRect(l - 4, t - 4, r - l + 8, b - t + 8);
        }
    }

    public override void Map(Func<double, double, (double X, double Y)> f) =>
        Points = Points.Select(p => { var (x, y) = f(p.X, p.Y); return new PagePoint(x, y); }).ToList();

    public override void Offset(double dx, double dy) =>
        Points = Points.Select(p => new PagePoint(p.X + dx, p.Y + dy)).ToList();

    private static double Dist(PagePoint a, PagePoint b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
}

