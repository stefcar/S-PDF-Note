using System.Windows;
using System.Windows.Input;

namespace SPdf.App.Ink;

/// <summary>
/// Riconoscimento delle forme disegnate a mano: linea, triangolo, rettangolo/quadrilatero, cerchio/ellisse.
/// Restituisce i punti della forma pulita (stessa penna, pressione media) o null se non riconosciuta.
/// </summary>
public static class ShapeRecognizer
{
    public static StylusPointCollection? Recognize(StylusPointCollection input)
    {
        if (input.Count < 6) return null;
        var pts = input.Select(p => new Point(p.X, p.Y)).ToList();
        var pressure = (float)input.Average(p => p.PressureFactor);
        var bounds = Bounds(pts);
        var diag = Math.Sqrt(bounds.Width * bounds.Width + bounds.Height * bounds.Height);
        if (diag < 12) return null;

        var length = PathLength(pts);
        var gap = (pts[0] - pts[^1]).Length;
        var closed = gap < Math.Max(0.18 * length / Math.PI, 0.12 * diag);

        if (!closed)
        {
            // linea: tutti i punti vicini alla corda
            var chord = (pts[^1] - pts[0]).Length;
            if (chord < 0.85 * length) return null;
            var maxDev = pts.Max(p => DistanceToLine(p, pts[0], pts[^1]));
            return maxDev < Math.Max(2.5, 0.05 * chord) ? Polyline(new[] { pts[0], pts[^1] }, false, input, pressure) : null;
        }

        // poligono semplificato (Douglas-Peucker sul percorso chiuso)
        var simplified = Simplify(pts, 0.06 * diag);
        if (simplified.Count > 2 && (simplified[0] - simplified[^1]).Length < 0.15 * diag) simplified.RemoveAt(simplified.Count - 1);
        var corners = MergeClose(simplified, 0.12 * diag);

        if (corners.Count == 3 && Fits(pts, corners, 0.06 * diag))
            return Polyline(corners, true, input, pressure);

        if (corners.Count == 4 && Fits(pts, corners, 0.06 * diag))
        {
            // quasi rettangolo allineato agli assi: si usa il riquadro
            var axisAligned = Enumerable.Range(0, 4).All(i =>
            {
                var d = corners[(i + 1) % 4] - corners[i];
                var ang = Math.Abs(Math.Atan2(d.Y, d.X) * 180 / Math.PI) % 90;
                return ang < 12 || ang > 78;
            });
            var quad = axisAligned
                ? new List<Point> { bounds.TopLeft, bounds.TopRight, bounds.BottomRight, bounds.BottomLeft }
                : corners;
            return Polyline(quad, true, input, pressure);
        }

        // ellisse (cerchio se gli assi sono quasi uguali)
        var c = new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
        double rx = bounds.Width / 2, ry = bounds.Height / 2;
        if (rx < 3 || ry < 3) return null;
        var err = pts.Average(p =>
        {
            var v = (p.X - c.X) * (p.X - c.X) / (rx * rx) + (p.Y - c.Y) * (p.Y - c.Y) / (ry * ry);
            return Math.Abs(Math.Sqrt(v) - 1);
        });
        if (err > 0.13) return null;
        if (Math.Abs(rx - ry) / Math.Max(rx, ry) < 0.15) rx = ry = (rx + ry) / 2;
        var result = new StylusPointCollection(input.Description);
        const int n = 72;
        for (var i = 0; i <= n; i++)
        {
            var t = 2 * Math.PI * i / n;
            result.Add(MakePoint(input, c.X + rx * Math.Cos(t), c.Y + ry * Math.Sin(t), pressure));
        }
        return result;
    }

    private static StylusPoint MakePoint(StylusPointCollection template, double x, double y, float pressure)
    {
        var p = template[0];
        p.X = x;
        p.Y = y;
        p.PressureFactor = pressure;
        return p;
    }

    /// <summary>Lati suddivisi in punti fitti: il tratto resta una linea con la stessa penna.</summary>
    private static StylusPointCollection Polyline(IReadOnlyList<Point> vertices, bool close, StylusPointCollection template, float pressure)
    {
        var result = new StylusPointCollection(template.Description);
        var list = close ? vertices.Append(vertices[0]).ToList() : vertices.ToList();
        for (var i = 0; i < list.Count - 1; i++)
        {
            var a = list[i];
            var b = list[i + 1];
            var steps = Math.Max(1, (int)((b - a).Length / 3));
            for (var k = 0; k < steps; k++)
            {
                var t = (double)k / steps;
                result.Add(MakePoint(template, a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, pressure));
            }
        }
        result.Add(MakePoint(template, list[^1].X, list[^1].Y, pressure));
        return result;
    }

    private static Rect Bounds(List<Point> pts)
    {
        var l = pts.Min(p => p.X); var t = pts.Min(p => p.Y);
        return new Rect(l, t, pts.Max(p => p.X) - l, pts.Max(p => p.Y) - t);
    }

    private static double PathLength(List<Point> pts)
    {
        double s = 0;
        for (var i = 1; i < pts.Count; i++) s += (pts[i] - pts[i - 1]).Length;
        return s;
    }

    private static double DistanceToLine(Point p, Point a, Point b)
    {
        var d = b - a;
        var len = d.Length;
        if (len < 1e-6) return (p - a).Length;
        return Math.Abs(d.X * (a.Y - p.Y) - (a.X - p.X) * d.Y) / len;
    }

    private static double DistanceToSegment(Point p, Point a, Point b)
    {
        var d = b - a;
        var len2 = d.LengthSquared;
        if (len2 < 1e-9) return (p - a).Length;
        var t = Math.Clamp(((p - a) * d) / len2, 0, 1);
        return (p - (a + t * d)).Length;
    }

    private static List<Point> Simplify(List<Point> pts, double eps)
    {
        if (pts.Count < 3) return pts.ToList();
        double max = 0;
        var index = 0;
        for (var i = 1; i < pts.Count - 1; i++)
        {
            var d = DistanceToLine(pts[i], pts[0], pts[^1]);
            if (d > max) { max = d; index = i; }
        }
        // percorso chiuso: la corda è quasi nulla, si usa il punto più lontano dall'inizio
        if ((pts[0] - pts[^1]).Length < eps)
        {
            index = 0;
            max = 0;
            for (var i = 1; i < pts.Count - 1; i++)
            {
                var d = (pts[i] - pts[0]).Length;
                if (d > max) { max = d; index = i; }
            }
            if (index == 0) return new List<Point> { pts[0], pts[^1] };
            var a1 = Simplify(pts.Take(index + 1).ToList(), eps);
            var b1 = Simplify(pts.Skip(index).ToList(), eps);
            return a1.Take(a1.Count - 1).Concat(b1).ToList();
        }
        if (max <= eps) return new List<Point> { pts[0], pts[^1] };
        var left = Simplify(pts.Take(index + 1).ToList(), eps);
        var right = Simplify(pts.Skip(index).ToList(), eps);
        return left.Take(left.Count - 1).Concat(right).ToList();
    }

    private static List<Point> MergeClose(List<Point> pts, double minDist)
    {
        var result = new List<Point>();
        foreach (var p in pts)
            if (result.Count == 0 || (p - result[^1]).Length >= minDist) result.Add(p);
        if (result.Count > 2 && (result[0] - result[^1]).Length < minDist) result.RemoveAt(result.Count - 1);
        return result;
    }

    /// <summary>Il tratto segue davvero il poligono (nessun punto lontano dai lati).</summary>
    private static bool Fits(List<Point> pts, List<Point> polygon, double tolerance)
    {
        var mean = pts.Average(p => Enumerable.Range(0, polygon.Count)
            .Min(i => DistanceToSegment(p, polygon[i], polygon[(i + 1) % polygon.Count])));
        return mean < tolerance;
    }
}
