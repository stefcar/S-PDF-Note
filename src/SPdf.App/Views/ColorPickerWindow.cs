using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using SPdf.Core;

namespace SPdf.App.Views;

/// <summary>
/// Selettore di colore: quadrato saturazione/luminosità, barra delle tinte, codice esadecimale,
/// valori R G B, anteprima nuovo/attuale e ultimi colori personalizzati.
/// </summary>
public sealed class ColorPickerWindow : Window
{
    private const double SvSize = 220;
    private const double HueWidth = 22;

    private double _h, _s = 1, _v = 1;
    private bool _updating;

    private readonly Border _svArea = new() { Width = SvSize, Height = SvSize, CornerRadius = new CornerRadius(6), ClipToBounds = true };
    private readonly Ellipse _svThumb = new() { Width = 14, Height = 14, Stroke = Brushes.White, StrokeThickness = 2, IsHitTestVisible = false };
    private readonly Canvas _svCanvas = new() { Width = SvSize, Height = SvSize };
    private readonly Canvas _hueCanvas = new() { Width = HueWidth, Height = SvSize };
    private readonly Border _hueThumb = new() { Width = HueWidth + 6, Height = 6, BorderBrush = Brushes.White, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(3), IsHitTestVisible = false };
    private readonly TextBox _hex = new() { Width = 96 };
    private readonly TextBox _r = new() { Width = 48 }, _g = new() { Width = 48 }, _b = new() { Width = 48 };
    private readonly Border _newPreview = new() { Width = 56, Height = 28, CornerRadius = new CornerRadius(6, 0, 0, 6) };
    private readonly Border _oldPreview = new() { Width = 56, Height = 28, CornerRadius = new CornerRadius(0, 6, 6, 0) };

    public uint Color { get; private set; }

    public ColorPickerWindow(Window owner, uint initial, IReadOnlyList<uint> recent, string title)
    {
        Owner = owner;
        Title = title;
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = (Brush)FindResource("SurfaceBrush");
        FontFamily = (FontFamily)FindResource("UiFont");
        Color = initial | 0xFF000000;
        var start = ToColor(Color);
        (_h, _s, _v) = ToHsv(start);
        _oldPreview.Background = new SolidColorBrush(start);
        _oldPreview.ToolTip = L.T("Colore attuale: tocca per tornarci");
        _oldPreview.Cursor = Cursors.Hand;
        _oldPreview.MouseLeftButtonUp += (_, _) => SetColor(start);

        // quadrato: tinta pura, sfumato in orizzontale verso il bianco e in verticale verso il nero
        var hueLayer = new Rectangle { Width = SvSize, Height = SvSize };
        var whiteLayer = new Rectangle
        {
            Width = SvSize, Height = SvSize,
            Fill = new LinearGradientBrush(Colors.White, System.Windows.Media.Color.FromArgb(0, 255, 255, 255), 0),
        };
        var blackLayer = new Rectangle
        {
            Width = SvSize, Height = SvSize,
            Fill = new LinearGradientBrush(System.Windows.Media.Color.FromArgb(0, 0, 0, 0), Colors.Black, 90),
        };
        var svGrid = new Grid();
        svGrid.Children.Add(hueLayer);
        svGrid.Children.Add(whiteLayer);
        svGrid.Children.Add(blackLayer);
        svGrid.Children.Add(_svCanvas);
        _svCanvas.Children.Add(_svThumb);
        _svArea.Child = svGrid;
        _svArea.Cursor = Cursors.Cross;
        _svArea.Tag = hueLayer;
        _svArea.MouseLeftButtonDown += (_, e) => { _svArea.CaptureMouse(); PickSv(e.GetPosition(_svArea)); };
        _svArea.MouseMove += (_, e) => { if (_svArea.IsMouseCaptured) PickSv(e.GetPosition(_svArea)); };
        _svArea.MouseLeftButtonUp += (_, _) => _svArea.ReleaseMouseCapture();
        _svArea.StylusDown += (_, e) => PickSv(e.GetPosition(_svArea));
        _svArea.StylusMove += (_, e) => PickSv(e.GetPosition(_svArea));

        // barra delle tinte
        var rainbow = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        for (var i = 0; i <= 6; i++) rainbow.GradientStops.Add(new GradientStop(FromHsv(i * 60 % 360, 1, 1), i / 6.0));
        var hueBar = new Border { Width = HueWidth, Height = SvSize, CornerRadius = new CornerRadius(6), Background = rainbow };
        var hueGrid = new Grid { Margin = new Thickness(12, 0, 0, 0), Cursor = Cursors.Hand, Background = Brushes.Transparent };
        hueGrid.Children.Add(hueBar);
        hueGrid.Children.Add(_hueCanvas);
        _hueCanvas.Children.Add(_hueThumb);
        hueGrid.MouseLeftButtonDown += (_, e) => { hueGrid.CaptureMouse(); PickHue(e.GetPosition(hueBar).Y); };
        hueGrid.MouseMove += (_, e) => { if (hueGrid.IsMouseCaptured) PickHue(e.GetPosition(hueBar).Y); };
        hueGrid.MouseLeftButtonUp += (_, _) => hueGrid.ReleaseMouseCapture();

        var pickers = new StackPanel { Orientation = Orientation.Horizontal };
        pickers.Children.Add(_svArea);
        pickers.Children.Add(hueGrid);

        // campi
        var muted = (Brush)FindResource("MutedBrush");
        TextBlock Label(string t) => new() { Text = t, Foreground = muted, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        foreach (var tb in new[] { _hex, _r, _g, _b })
        {
            tb.Height = 30;
            tb.VerticalContentAlignment = VerticalAlignment.Center;
            tb.FontSize = 13;
            tb.Margin = new Thickness(0, 0, 10, 0);
            tb.TextChanged += (_, _) => FromFields(tb);
        }
        var fields = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
        fields.Children.Add(Label(L.T("Codice")));
        fields.Children.Add(_hex);
        fields.Children.Add(Label("R"));
        fields.Children.Add(_r);
        fields.Children.Add(Label("G"));
        fields.Children.Add(_g);
        fields.Children.Add(Label("B"));
        fields.Children.Add(_b);

        var preview = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) };
        preview.Children.Add(Label(L.T("Nuovo / attuale")));
        preview.Children.Add(_newPreview);
        preview.Children.Add(_oldPreview);

        var root = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };
        root.Children.Add(pickers);
        root.Children.Add(fields);
        root.Children.Add(preview);

        if (recent.Count > 0)
        {
            root.Children.Add(new TextBlock { Text = L.T("ULTIMI COLORI PERSONALIZZATI"), Foreground = muted, FontSize = 11, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 16, 0, 6) });
            var row = new WrapPanel();
            foreach (var argb in recent.Take(8))
            {
                var c = ToColor(argb);
                var dot = new Ellipse
                {
                    Width = 24, Height = 24, Margin = new Thickness(0, 0, 8, 0), Fill = new SolidColorBrush(c),
                    Stroke = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x40, 0, 0, 0)), StrokeThickness = 1,
                    Cursor = Cursors.Hand, ToolTip = MainViewModelHex(argb),
                };
                dot.MouseLeftButtonUp += (_, _) => SetColor(c);
                row.Children.Add(dot);
            }
            root.Children.Add(row);
        }

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        var cancel = new Button { Content = L.T("Annulla"), Style = (Style)FindResource("SecondaryButton"), IsCancel = true, Margin = new Thickness(0, 0, 8, 0) };
        var ok = new Button { Content = L.T("Usa questo colore"), Style = (Style)FindResource("PrimaryButton"), IsDefault = true };
        ok.Click += (_, _) => DialogResult = true;
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);
        root.Children.Add(buttons);
        Content = root;

        Loaded += (_, _) => Refresh(updateFields: true);
    }

    private static string MainViewModelHex(uint argb) => ViewModels.MainViewModel.Hex(argb);

    private void PickSv(Point p)
    {
        _s = Math.Clamp(p.X / SvSize, 0, 1);
        _v = Math.Clamp(1 - p.Y / SvSize, 0, 1);
        Refresh(updateFields: true);
    }

    private void PickHue(double y)
    {
        _h = Math.Clamp(y / SvSize, 0, 0.9999) * 360;
        Refresh(updateFields: true);
    }

    private void SetColor(System.Windows.Media.Color c)
    {
        (_h, _s, _v) = ToHsv(c);
        Refresh(updateFields: true);
    }

    private void FromFields(TextBox source)
    {
        if (_updating) return;
        System.Windows.Media.Color? c = null;
        if (source == _hex)
        {
            var t = _hex.Text.Trim().TrimStart('#');
            if (t.Length == 6 && uint.TryParse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v))
                c = ToColor(0xFF000000 | v);
        }
        else if (byte.TryParse(_r.Text, out var r) && byte.TryParse(_g.Text, out var g) && byte.TryParse(_b.Text, out var b))
        {
            c = System.Windows.Media.Color.FromRgb(r, g, b);
        }
        if (c == null) return;
        (_h, _s, _v) = ToHsv(c.Value);
        Refresh(updateFields: true, except: source);
    }

    private void Refresh(bool updateFields, TextBox? except = null)
    {
        var c = FromHsv(_h, _s, _v);
        Color = 0xFF000000u | ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;
        ((Rectangle)_svArea.Tag).Fill = new SolidColorBrush(FromHsv(_h, 1, 1));
        _newPreview.Background = new SolidColorBrush(c);
        Canvas.SetLeft(_svThumb, _s * SvSize - 7);
        Canvas.SetTop(_svThumb, (1 - _v) * SvSize - 7);
        _svThumb.Stroke = _v > 0.6 && _s < 0.4 ? Brushes.Black : Brushes.White;
        Canvas.SetLeft(_hueThumb, -3);
        Canvas.SetTop(_hueThumb, _h / 360 * SvSize - 3);
        if (!updateFields) return;
        _updating = true;
        if (except != _hex) _hex.Text = MainViewModelHex(Color);
        if (except != _r && except != _g && except != _b)
        {
            _r.Text = c.R.ToString();
            _g.Text = c.G.ToString();
            _b.Text = c.B.ToString();
        }
        _updating = false;
    }

    private static System.Windows.Media.Color ToColor(uint argb) =>
        System.Windows.Media.Color.FromRgb((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

    private static (double H, double S, double V) ToHsv(System.Windows.Media.Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var d = max - min;
        double h = 0;
        if (d > 0)
        {
            if (max == r) h = 60 * (((g - b) / d) % 6);
            else if (max == g) h = 60 * ((b - r) / d + 2);
            else h = 60 * ((r - g) / d + 4);
        }
        if (h < 0) h += 360;
        return (h, max == 0 ? 0 : d / max, max);
    }

    private static System.Windows.Media.Color FromHsv(double h, double s, double v)
    {
        var c = v * s;
        var x = c * (1 - Math.Abs(h / 60 % 2 - 1));
        var m = v - c;
        var (r, g, b) = h switch
        {
            < 60 => (c, x, 0.0),
            < 120 => (x, c, 0.0),
            < 180 => (0.0, c, x),
            < 240 => (0.0, x, c),
            < 300 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };
        return System.Windows.Media.Color.FromRgb((byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
    }
}
