using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using SPdf.Core.Ink;

namespace SPdf.Writer;

/// <summary>
/// Dati originali del tratto salvati in una chiave privata dell'annotazione (/SPDF),
/// così il tratto resta modificabile quando il file viene riaperto in S-PDF.
/// Le coordinate sono nello spazio utente PDF.
/// </summary>
internal sealed class InkPayload
{
    [JsonPropertyName("v")] public int Version { get; set; } = 1;
    [JsonPropertyName("k")] public int Kind { get; set; }
    [JsonPropertyName("c")] public string Color { get; set; } = "#FF000000";
    [JsonPropertyName("w")] public float Width { get; set; }
    [JsonPropertyName("h")] public float Height { get; set; }
    [JsonPropertyName("np")] public bool IgnorePressure { get; set; }
    [JsonPropertyName("ln")] public bool Straight { get; set; }
    /// <summary>Terne x, y, pressione.</summary>
    [JsonPropertyName("p")] public float[] Points { get; set; } = Array.Empty<float>();
}

internal static class InkCodec
{
    public const string Key = "SPDF";

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = false };

    public static string Encode(InkStrokeData s, PageMapper mapper)
    {
        var pts = new float[s.Points.Count * 3];
        for (var i = 0; i < s.Points.Count; i++)
        {
            var (x, y) = mapper.ToPdf(s.Points[i].X, s.Points[i].Y);
            pts[i * 3] = MathF.Round(x, 2);
            pts[i * 3 + 1] = MathF.Round(y, 2);
            pts[i * 3 + 2] = MathF.Round(s.Points[i].Pressure, 3);
        }
        var payload = new InkPayload
        {
            Kind = (int)s.Kind,
            Color = "#" + s.Color.ToString("X8", CultureInfo.InvariantCulture),
            Width = s.Width,
            Height = s.Height,
            IgnorePressure = s.IgnorePressure,
            Straight = s.IsStraight,
            Points = pts,
        };
        return JsonSerializer.Serialize(payload, Options);
    }

    public static InkStrokeData? Decode(string json, PageMapper mapper)
    {
        try
        {
            var p = JsonSerializer.Deserialize<InkPayload>(json, Options);
            if (p == null || p.Points.Length < 3) return null;
            var color = uint.Parse(p.Color.TrimStart('#'), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            var s = new InkStrokeData
            {
                Kind = Enum.IsDefined(typeof(PenKind), p.Kind) ? (PenKind)p.Kind : PenKind.Ballpoint,
                Color = color,
                Width = p.Width > 0 ? p.Width : 1.5f,
                Height = p.Height > 0 ? p.Height : (p.Width > 0 ? p.Width : 1.5f),
                IgnorePressure = p.IgnorePressure,
                IsStraight = p.Straight,
            };
            for (var i = 0; i + 2 < p.Points.Length; i += 3)
            {
                var (x, y) = mapper.ToDisplay(p.Points[i], p.Points[i + 1]);
                s.Points.Add(new InkPoint(x, y, p.Points[i + 2]));
            }
            return s;
        }
        catch
        {
            return null;
        }
    }
}
