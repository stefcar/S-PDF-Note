using System.Windows;
using System.Windows.Ink;
using System.Windows.Media;
using SPdf.App.Ink;
using SPdf.Core.Ink;
using SPdf.Core.Settings;
using SPdf.Core;

namespace SPdf.App.Views;

/// <summary>Disegno di una firma grafica, salvata come tratti vettoriali normalizzati.</summary>
public partial class SignatureWindow : Window
{
    public SavedSignature? Result { get; private set; }

    public SignatureWindow(string defaultName)
    {
        InitializeComponent();
        NameBox.Text = defaultName;
        ApplyColor(0xFF1F2B5B);
    }

    private void ApplyColor(uint argb)
    {
        var da = InkTools.ForKind(PenKind.Ballpoint, argb, 2.6, 2.6);
        Pad.DefaultDrawingAttributes = da;
        foreach (var s in Pad.Strokes)
        {
            var d = s.DrawingAttributes.Clone();
            d.Color = da.Color;
            s.DrawingAttributes = d;
        }
    }

    private void Color_Checked(object sender, RoutedEventArgs e)
    {
        if (Pad == null) return;
        if (ReferenceEquals(sender, InkBlack)) ApplyColor(0xFF111827);
        else if (ReferenceEquals(sender, InkBlue)) ApplyColor(0xFF2563EB);
        else ApplyColor(0xFF1F2B5B);
    }

    private void Clear_Click(object sender, RoutedEventArgs e) => Pad.Strokes.Clear();

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (Pad.Strokes.Count == 0)
        {
            MessageBox.Show(this, L.T("Disegna prima la firma."), L.T("S-PDF Note"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        // riquadro dei tratti con un piccolo margine
        var bounds = Pad.Strokes.GetBounds();
        var margin = 4.0;
        bounds.Inflate(margin, margin);
        var w = Math.Max(1, bounds.Width);
        var h = Math.Max(1, bounds.Height);

        var sig = new SavedSignature
        {
            Name = string.IsNullOrWhiteSpace(NameBox.Text) ? "Firma" : NameBox.Text.Trim(),
            AspectRatio = w / h,
        };
        foreach (Stroke s in Pad.Strokes)
        {
            var data = InkTools.ToData(s);
            data.Width = (float)(s.DrawingAttributes.Width / w);
            data.Height = data.Width;
            data.Points = data.Points
                .Select(p => new InkPoint((float)((p.X - bounds.X) / w), (float)((p.Y - bounds.Y) / h), p.Pressure))
                .ToList();
            sig.Strokes.Add(data);
        }
        Result = sig;
        DialogResult = true;
    }
}
