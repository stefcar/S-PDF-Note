using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SPdf.App.Services;

namespace SPdf.App.Views;

/// <summary>Rimozione dello sfondo di un'immagine scegliendo un colore e una tolleranza, con anteprima.</summary>
public partial class BackgroundRemovalWindow : Window
{
    private readonly byte[] _source;
    private readonly int _width;
    private readonly int _height;
    private readonly DispatcherTimer _debounce;
    private Color _key;
    private int _seedX, _seedY;
    private byte[]? _result;

    /// <summary>Immagine risultante (PNG in Base64).</summary>
    public string? ResultBase64 { get; private set; }

    public BackgroundRemovalWindow(BitmapSource image)
    {
        InitializeComponent();
        (_source, _width, _height) = ImageTools.ToBgra(image);
        _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        _debounce.Tick += (_, _) => { _debounce.Stop(); UpdatePreview(); };

        // colore iniziale: l'angolo in alto a sinistra, di solito lo sfondo
        _seedX = 0;
        _seedY = 0;
        _key = ImageTools.PixelColor(_source, _width, 0, 0);
        KeySwatch.Background = new SolidColorBrush(_key);
        UpdatePreview();
    }

    private void Preview_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (Preview.ActualWidth <= 0 || Preview.ActualHeight <= 0) return;
        var p = e.GetPosition(Preview);
        _seedX = Math.Clamp((int)(p.X / Preview.ActualWidth * _width), 0, _width - 1);
        _seedY = Math.Clamp((int)(p.Y / Preview.ActualHeight * _height), 0, _height - 1);
        _key = ImageTools.PixelColor(_source, _width, _seedX, _seedY);
        KeySwatch.Background = new SolidColorBrush(_key);
        UpdatePreview();
    }

    private void Options_Changed(object sender, RoutedEventArgs e)
    {
        if (_debounce == null) return; // durante InitializeComponent
        _debounce.Stop();
        _debounce.Start();
    }

    private void UpdatePreview()
    {
        _result = ImageTools.RemoveBackground(_source, _width, _height, _key, ToleranceSlider.Value,
            ContiguousBox.IsChecked == true, _seedX, _seedY, SoftBox.IsChecked == true);
        Preview.Source = ImageTools.FromBgra(_result, _width, _height);
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        _debounce.Stop();
        UpdatePreview();
        ResultBase64 = ImageTools.EncodePngBase64(ImageTools.FromBgra(_result!, _width, _height));
        DialogResult = true;
    }
}
