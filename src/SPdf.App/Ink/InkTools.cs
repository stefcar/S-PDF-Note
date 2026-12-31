using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using SPdf.Core.Ink;
using SPdf.Core.Settings;

namespace SPdf.App.Ink;

/// <summary>Crea gli attributi di disegno WPF per ogni penna e converte i tratti da/verso il modello di S-PDF.</summary>
public static class InkTools
{
    /// <summary>Tipo di penna memorizzato negli attributi del tratto.</summary>
    public static readonly Guid KindProperty = new("6E8F7B1C-3D2A-4C55-9A61-5F0B2D7E9A11");

    /// <summary>Segna i tratti raddrizzati (linea).</summary>
    public static readonly Guid StraightProperty = new("A1C4E3B2-7F60-4D19-8E2B-0C9D5A6F3B22");

    public static bool IsInkTool(ToolKind t) => t is ToolKind.Ballpoint or ToolKind.Fountain or ToolKind.Pencil
        or ToolKind.Marker or ToolKind.Highlighter or ToolKind.Line;

    public static PenKind PenKindFor(ToolKind t) => t switch
    {
        ToolKind.Fountain => PenKind.Fountain,
        ToolKind.Pencil => PenKind.Pencil,
        ToolKind.Marker => PenKind.Marker,
        ToolKind.Highlighter => PenKind.Highlighter,
        ToolKind.Line => PenKind.Marker,
        _ => PenKind.Ballpoint,
    };

    /// <summary>Attributi per il disegno con lo strumento scelto.</summary>
    public static DrawingAttributes ForTool(ToolKind tool, uint color, double width)
    {
        var kind = PenKindFor(tool);
        var da = ForKind(kind, color, width, DefaultHeight(kind, width));
        if (tool == ToolKind.Line)
        {
            da.FitToCurve = false;
            da.IgnorePressure = true;
        }
        return da;
    }

    public static double DefaultHeight(PenKind kind, double width) => kind switch
    {
        PenKind.Fountain => Math.Max(0.2, width * 0.35),
        _ => width,
    };

    /// <summary>Attributi per un tipo di penna con larghezza e altezza esplicite.</summary>
    public static DrawingAttributes ForKind(PenKind kind, uint color, double width, double height)
    {
        width = Math.Clamp(width, 0.2, 60);
        height = Math.Clamp(height, 0.2, 60);
        var c = ToColor(color);
        var da = new DrawingAttributes
        {
            Color = c,
            Width = width,
            Height = height,
            FitToCurve = true,
            IgnorePressure = false,
            StylusTip = StylusTip.Ellipse,
            IsHighlighter = false,
        };

        switch (kind)
        {
            case PenKind.Fountain:
            {
                var m = Matrix.Identity;
                m.Rotate(-40);
                da.StylusTipTransform = m;
                break;
            }
            case PenKind.Pencil:
                if (c.A == 255) da.Color = Color.FromArgb(0xC8, c.R, c.G, c.B);
                break;
            case PenKind.Marker:
                da.IgnorePressure = true;
                break;
            case PenKind.Highlighter:
                da.IsHighlighter = true;
                da.IgnorePressure = true;
                da.FitToCurve = false;
                da.StylusTip = StylusTip.Rectangle;
                da.Color = Color.FromRgb(c.R, c.G, c.B);
                // Punta a scalpello: stretta in orizzontale, alta in verticale
                da.Height = width;
                da.Width = Math.Max(1.5, width * 0.3);
                break;
        }

        da.AddPropertyData(KindProperty, (int)kind);
        return da;
    }

    public static PenKind KindOf(Stroke s) => KindOf(s.DrawingAttributes);

    public static PenKind KindOf(DrawingAttributes da)
    {
        if (da.ContainsPropertyData(KindProperty) && da.GetPropertyData(KindProperty) is int k
            && Enum.IsDefined(typeof(PenKind), k))
            return (PenKind)k;
        return da.IsHighlighter ? PenKind.Highlighter : PenKind.Ballpoint;
    }

    public static Color ToColor(uint argb) =>
        Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

    public static uint ToArgb(Color c) => ((uint)c.A << 24) | ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;

    // ------------------------------------------------------------------ conversione

    public static InkStrokeData ToData(Stroke s)
    {
        var da = s.DrawingAttributes;
        var kind = KindOf(s);
        var data = new InkStrokeData
        {
            Kind = kind,
            Color = ToArgb(da.Color),
            Width = (float)(kind == PenKind.Highlighter ? da.Height : da.Width),
            Height = (float)da.Height,
            IgnorePressure = da.IgnorePressure,
            IsStraight = s.ContainsPropertyData(StraightProperty),
        };
        if (kind == PenKind.Highlighter) data.Color |= 0xFF000000;
        foreach (var p in s.StylusPoints)
            data.Points.Add(new InkPoint((float)p.X, (float)p.Y, p.PressureFactor));
        return data;
    }

    public static Stroke? ToStroke(InkStrokeData d)
    {
        if (d.Points.Count == 0) return null;
        var points = new StylusPointCollection(d.Points.Count);
        foreach (var p in d.Points)
            points.Add(new StylusPoint(p.X, p.Y, Math.Clamp(p.Pressure, 0f, 1f)));

        var da = ForKind(d.Kind, d.Color, d.Width, d.Kind == PenKind.Highlighter ? d.Width : d.Height);
        da.IgnorePressure = d.IgnorePressure || d.Kind is PenKind.Marker or PenKind.Highlighter;
        if (d.IsStraight) da.FitToCurve = false;

        Stroke stroke = d.Kind == PenKind.Pencil ? new PencilStroke(points, da) : new Stroke(points, da);
        if (d.IsStraight) stroke.AddPropertyData(StraightProperty, true);
        return stroke;
    }

    /// <summary>Crea un tratto dritto tra due punti con gli attributi della penna attuale.</summary>
    public static Stroke CreateLine(DrawingAttributes current, System.Windows.Point a, System.Windows.Point b)
    {
        var points = new StylusPointCollection(2)
        {
            new StylusPoint(a.X, a.Y, 0.5f),
            new StylusPoint(b.X, b.Y, 0.5f),
        };
        var da = current.Clone();
        da.FitToCurve = false;
        var kind = da.ContainsPropertyData(KindProperty) && da.GetPropertyData(KindProperty) is int k ? (PenKind)k : PenKind.Ballpoint;
        Stroke stroke = kind == PenKind.Pencil ? new PencilStroke(points, da) : new Stroke(points, da);
        stroke.AddPropertyData(StraightProperty, true);
        return stroke;
    }

    /// <summary>Aggancia il punto finale a 0°, 45°, 90°… quando l'angolo è vicino (entro 6°).</summary>
    public static System.Windows.Point SnapAngle(System.Windows.Point start, System.Windows.Point end)
    {
        var dx = end.X - start.X;
        var dy = end.Y - start.Y;
        var len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 0.5) return end;
        var angle = Math.Atan2(dy, dx) * 180 / Math.PI;
        var snapped = Math.Round(angle / 45.0) * 45.0;
        if (Math.Abs(angle - snapped) > 6) return end;
        var rad = snapped * Math.PI / 180;
        return new System.Windows.Point(start.X + Math.Cos(rad) * len, start.Y + Math.Sin(rad) * len);
    }

    /// <summary>
    /// Raddrizza un tratto: tiene il primo e l'ultimo punto; con <paramref name="snap"/> aggancia
    /// l'angolo a multipli di 45° quando è vicino (entro 6°).
    /// </summary>
    public static void Straighten(Stroke stroke, bool snap)
    {
        var pts = stroke.StylusPoints;
        if (pts.Count < 2) return;
        var first = pts[0];
        var last = pts[pts.Count - 1];

        if (snap)
        {
            var dx = last.X - first.X;
            var dy = last.Y - first.Y;
            var len = Math.Sqrt(dx * dx + dy * dy);
            if (len > 0.5)
            {
                var angle = Math.Atan2(dy, dx) * 180 / Math.PI;
                var snapped = Math.Round(angle / 45.0) * 45.0;
                if (Math.Abs(angle - snapped) <= 6)
                {
                    var rad = snapped * Math.PI / 180;
                    last.X = first.X + Math.Cos(rad) * len;
                    last.Y = first.Y + Math.Sin(rad) * len;
                }
            }
        }

        // pressione media del tratto, per uno spessore uniforme
        var avg = pts.Average(p => p.PressureFactor);
        first.PressureFactor = avg;
        last.PressureFactor = avg;

        var straight = new StylusPointCollection(pts.Description, 2) { first, last };
        stroke.StylusPoints = straight;
        var da = stroke.DrawingAttributes.Clone();
        da.FitToCurve = false;
        stroke.DrawingAttributes = da;
        if (!stroke.ContainsPropertyData(StraightProperty))
            stroke.AddPropertyData(StraightProperty, true);
    }
}
