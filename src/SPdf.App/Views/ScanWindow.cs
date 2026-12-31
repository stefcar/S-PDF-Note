using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using SPdf.App.Services;
using SPdf.Core;

namespace SPdf.App.Views;

/// <summary>
/// Foto di un documento → pagina: si trascinano i 4 angoli sui bordi del foglio e S-PDF raddrizza la prospettiva;
/// "Migliora per documento" schiarisce lo sfondo e aumenta il contrasto. Il risultato è un'immagine PNG.
/// </summary>
public sealed class ScanWindow : Window
{
    private BitmapSource _photo;
    private readonly Image _image = new() { Stretch = Stretch.Uniform };
    private readonly Canvas _overlay = new() { Background = Brushes.Transparent };
    private readonly Polygon _quad = new() { Stroke = new SolidColorBrush(Color.FromRgb(0xE5, 0x48, 0x4D)), StrokeThickness = 2, Fill = new SolidColorBrush(Color.FromArgb(0x22, 0xE5, 0x48, 0x4D)) };
    private readonly Ellipse[] _handles = new Ellipse[4];
    private readonly Point[] _corners = new Point[4]; // in pixel della foto
    private readonly CheckBox _enhance;
    private int _dragging = -1;

    public string? ResultPath { get; private set; }

    public ScanWindow(Window owner, BitmapSource photo)
    {
        Owner = owner;
        _photo = photo;
        Title = L.T("Pagina da foto");
        Width = 900;
        Height = 760;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Brushes.White;
        FontFamily = (FontFamily)FindResource("UiFont");

        var root = new DockPanel { Margin = new Thickness(20) };
        var head = new StackPanel();
        head.Children.Add(new TextBlock { Text = L.T("Pagina da foto"), FontSize = 20, FontWeight = FontWeights.SemiBold, FontFamily = (FontFamily)FindResource("DisplayFont") });
        head.Children.Add(new TextBlock
        {
            Text = L.T("Trascina i quattro pallini sugli angoli del foglio: la pagina verrà raddrizzata."),
            Foreground = (Brush)FindResource("MutedBrush"), FontSize = 12, Margin = new Thickness(0, 4, 0, 10),
        });
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);

        var bar = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(bar, Dock.Bottom);
        var left = new StackPanel { Orientation = Orientation.Horizontal };
        var rotL = new Button { Content = L.T("Ruota ⟲"), Style = (Style)FindResource("SecondaryButton"), Margin = new Thickness(0, 0, 8, 0) };
        var rotR = new Button { Content = L.T("Ruota ⟳"), Style = (Style)FindResource("SecondaryButton"), Margin = new Thickness(0, 0, 12, 0) };
        rotL.Click += (_, _) => Rotate(-90);
        rotR.Click += (_, _) => Rotate(90);
        _enhance = new CheckBox { Content = L.T("Migliora per documento (sfondo bianco, testo nitido)"), IsChecked = true, VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(rotL);
        left.Children.Add(rotR);
        left.Children.Add(_enhance);
        var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = L.T("Annulla"), Style = (Style)FindResource("SecondaryButton"), IsCancel = true, Margin = new Thickness(0, 0, 8, 0) };
        var ok = new Button { Content = L.T("Aggiungi pagina"), Style = (Style)FindResource("PrimaryButton"), IsDefault = true, MinWidth = 130 };
        ok.Click += (_, _) => Apply();
        right.Children.Add(cancel);
        right.Children.Add(ok);
        DockPanel.SetDock(left, Dock.Left);
        bar.Children.Add(left);
        bar.Children.Add(right);
        root.Children.Add(bar);

        var stage = new Grid { Background = new SolidColorBrush(Color.FromRgb(0x2A, 0x2E, 0x38)) };
        stage.Children.Add(_image);
        stage.Children.Add(_overlay);
        root.Children.Add(stage);
        Content = root;

        _overlay.Children.Add(_quad);
        for (var i = 0; i < 4; i++)
        {
            var h = new Ellipse { Width = 26, Height = 26, Fill = Brushes.White, Stroke = _quad.Stroke, StrokeThickness = 3, Cursor = Cursors.Hand };
            var index = i;
            h.MouseLeftButtonDown += (_, e) => { _dragging = index; h.CaptureMouse(); e.Handled = true; };
            h.MouseMove += (_, e) =>
            {
                if (_dragging != index) return;
                _corners[index] = ToPhoto(e.GetPosition(_overlay));
                Layout();
            };
            h.MouseLeftButtonUp += (_, _) => { _dragging = -1; h.ReleaseMouseCapture(); };
            _handles[i] = h;
            _overlay.Children.Add(h);
        }

        SetPhoto(photo);
        _overlay.SizeChanged += (_, _) => Layout();
    }

    private void SetPhoto(BitmapSource photo)
    {
        _photo = photo;
        _image.Source = photo;
        double w = photo.PixelWidth, h = photo.PixelHeight, m = 0.04;
        _corners[0] = new Point(w * m, h * m);
        _corners[1] = new Point(w * (1 - m), h * m);
        _corners[2] = new Point(w * (1 - m), h * (1 - m));
        _corners[3] = new Point(w * m, h * (1 - m));
        Layout();
    }

    private void Rotate(int degrees)
    {
        var rotated = new TransformedBitmap(_photo, new RotateTransform(degrees));
        rotated.Freeze();
        SetPhoto(rotated);
    }

    /// <summary>Area in cui l'immagine è disegnata (Stretch=Uniform).</summary>
    private (double Scale, double X, double Y) Fit()
    {
        double cw = _overlay.ActualWidth, ch = _overlay.ActualHeight;
        if (cw < 1 || ch < 1) return (1, 0, 0);
        var s = Math.Min(cw / _photo.PixelWidth, ch / _photo.PixelHeight);
        return (s, (cw - _photo.PixelWidth * s) / 2, (ch - _photo.PixelHeight * s) / 2);
    }

    private Point ToScreen(Point p) { var (s, x, y) = Fit(); return new Point(x + p.X * s, y + p.Y * s); }

    private Point ToPhoto(Point p)
    {
        var (s, x, y) = Fit();
        return new Point(Math.Clamp((p.X - x) / s, 0, _photo.PixelWidth - 1), Math.Clamp((p.Y - y) / s, 0, _photo.PixelHeight - 1));
    }

    private void Layout()
    {
        _quad.Points = new PointCollection(_corners.Select(ToScreen));
        for (var i = 0; i < 4; i++)
        {
            var p = ToScreen(_corners[i]);
            Canvas.SetLeft(_handles[i], p.X - 13);
            Canvas.SetTop(_handles[i], p.Y - 13);
        }
    }

    private void Apply()
    {
        try
        {
            var (src, sw, sh) = ImageTools.ToBgra(_photo);
            double Len(Point a, Point b) => (a - b).Length;
            var outW = Math.Max(Len(_corners[0], _corners[1]), Len(_corners[3], _corners[2]));
            var outH = Math.Max(Len(_corners[0], _corners[3]), Len(_corners[1], _corners[2]));
            var k = Math.Min(1, 2400 / Math.Max(outW, outH));
            var w = Math.Max(10, (int)(outW * k));
            var h = Math.Max(10, (int)(outH * k));
            var H = Homography(new[] { new Point(0, 0), new Point(w, 0), new Point(w, h), new Point(0, h) }, _corners);
            var dst = new byte[w * h * 4];
            for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var d = H[6] * x + H[7] * y + 1;
                var sx = (H[0] * x + H[1] * y + H[2]) / d;
                var sy = (H[3] * x + H[4] * y + H[5]) / d;
                Sample(src, sw, sh, sx, sy, dst, (y * w + x) * 4);
            }
            if (_enhance.IsChecked == true) Enhance(dst);
            var bmp = ImageTools.FromBgra(dst, w, h);
            var file = System.IO.Path.Combine(SPdf.Core.Settings.AppPaths.TempDir, $"foto-{Guid.NewGuid():N}.png");
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using (var fs = File.Create(file)) enc.Save(fs);
            ResultPath = file;
            DialogResult = true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, L.T("Elaborazione non riuscita: ") + ex.Message, L.T("S-PDF Note"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static void Sample(byte[] src, int w, int h, double x, double y, byte[] dst, int o)
    {
        x = Math.Clamp(x, 0, w - 1.001);
        y = Math.Clamp(y, 0, h - 1.001);
        int x0 = (int)x, y0 = (int)y;
        double fx = x - x0, fy = y - y0;
        for (var c = 0; c < 4; c++)
        {
            double v00 = src[(y0 * w + x0) * 4 + c], v10 = src[(y0 * w + x0 + 1) * 4 + c];
            double v01 = src[((y0 + 1) * w + x0) * 4 + c], v11 = src[((y0 + 1) * w + x0 + 1) * 4 + c];
            dst[o + c] = (byte)(v00 * (1 - fx) * (1 - fy) + v10 * fx * (1 - fy) + v01 * (1 - fx) * fy + v11 * fx * fy);
        }
    }

    /// <summary>Documento: grigi, fondo portato al bianco (livelli dal 5° al 92° percentile), testo più scuro.</summary>
    private static void Enhance(byte[] px)
    {
        var n = px.Length / 4;
        var hist = new int[256];
        var gray = new byte[n];
        for (var i = 0; i < n; i++)
        {
            var g = (byte)(0.114 * px[i * 4] + 0.587 * px[i * 4 + 1] + 0.299 * px[i * 4 + 2]);
            gray[i] = g;
            hist[g]++;
        }
        int Percentile(double p)
        {
            var target = n * p;
            var acc = 0;
            for (var v = 0; v < 256; v++) { acc += hist[v]; if (acc >= target) return v; }
            return 255;
        }
        var lo = Percentile(0.05);
        var hi = Math.Max(lo + 10, Percentile(0.92));
        for (var i = 0; i < n; i++)
        {
            var v = Math.Clamp((gray[i] - lo) * 255.0 / (hi - lo), 0, 255);
            v = 255 * Math.Pow(v / 255, 1.25); // testo più scuro
            var b = (byte)v;
            px[i * 4] = px[i * 4 + 1] = px[i * 4 + 2] = b;
            px[i * 4 + 3] = 255;
        }
    }

    /// <summary>Omografia che porta i punti "from" (pagina diritta) sui punti "to" (foto).</summary>
    private static double[] Homography(Point[] from, Point[] to)
    {
        var a = new double[8, 9];
        for (var i = 0; i < 4; i++)
        {
            double x = from[i].X, y = from[i].Y, u = to[i].X, v = to[i].Y;
            double[] r1 = { x, y, 1, 0, 0, 0, -u * x, -u * y, u };
            double[] r2 = { 0, 0, 0, x, y, 1, -v * x, -v * y, v };
            for (var j = 0; j < 9; j++) { a[2 * i, j] = r1[j]; a[2 * i + 1, j] = r2[j]; }
        }
        // eliminazione di Gauss con pivot
        for (var c = 0; c < 8; c++)
        {
            var piv = c;
            for (var r = c + 1; r < 8; r++) if (Math.Abs(a[r, c]) > Math.Abs(a[piv, c])) piv = r;
            for (var j = 0; j < 9; j++) (a[c, j], a[piv, j]) = (a[piv, j], a[c, j]);
            var d = a[c, c];
            if (Math.Abs(d) < 1e-12) throw new InvalidOperationException(L.T("Angoli non validi: allargali sul foglio."));
            for (var j = c; j < 9; j++) a[c, j] /= d;
            for (var r = 0; r < 8; r++)
            {
                if (r == c) continue;
                var f = a[r, c];
                for (var j = c; j < 9; j++) a[r, j] -= f * a[c, j];
            }
        }
        var h = new double[8];
        for (var i = 0; i < 8; i++) h[i] = a[i, 8];
        return h;
    }
}
