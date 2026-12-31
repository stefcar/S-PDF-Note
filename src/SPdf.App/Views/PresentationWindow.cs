using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SPdf.Core;

namespace SPdf.App.Views;

/// <summary>
/// Presentazione a schermo intero: una pagina alla volta, frecce/spazio/clic o scorrimento con il dito per cambiare,
/// Esc per uscire. Con la penna (o tenendo premuto il mouse) compare un puntatore laser che svanisce.
/// </summary>
public sealed class PresentationWindow : Window
{
    private readonly IPdfRenderDocument _doc;
    private readonly Image _image = new() { Stretch = Stretch.Uniform };
    private readonly SPdf.App.Ink.LaserPointer _laser = new();
    private readonly TextBlock _counter = new()
    {
        Foreground = new SolidColorBrush(Color.FromArgb(0x99, 255, 255, 255)), FontSize = 14,
        HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 24, 16),
    };
    private int _page;
    private double _swipe;

    public int CurrentPage => _page;

    public PresentationWindow(IPdfRenderDocument doc, int startPage)
    {
        _doc = doc;
        _page = Math.Clamp(startPage, 0, doc.PageCount - 1);
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        WindowState = WindowState.Maximized;
        Topmost = true;
        Background = Brushes.Black;
        Cursor = Cursors.None;
        Title = L.T("Presentazione");
        IsManipulationEnabled = true;

        var grid = new Grid();
        grid.Children.Add(_image);
        grid.Children.Add(_laser);
        grid.Children.Add(_counter);
        Content = grid;

        Loaded += (_, _) => ShowPage();
        SizeChanged += (_, _) => ShowPage();
        KeyDown += OnKey;
        MouseLeftButtonUp += (_, e) =>
        {
            if (e.StylusDevice == null && !_laser.WasDrawing) Go(+1);
            _laser.WasDrawing = false;
        };
        MouseRightButtonUp += (_, _) => Go(-1);
        MouseWheel += (_, e) => Go(e.Delta < 0 ? +1 : -1);
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape: Close(); break;
            case Key.Right or Key.Down or Key.Space or Key.PageDown or Key.Enter: Go(+1); break;
            case Key.Left or Key.Up or Key.Back or Key.PageUp: Go(-1); break;
            case Key.Home: _page = 0; ShowPage(); break;
            case Key.End: _page = _doc.PageCount - 1; ShowPage(); break;
        }
        e.Handled = true;
    }

    private void Go(int delta)
    {
        var next = Math.Clamp(_page + delta, 0, _doc.PageCount - 1);
        if (next == _page) return;
        _page = next;
        ShowPage();
    }

    private void ShowPage()
    {
        if (ActualWidth < 10) return;
        var (w, h) = _doc.GetPageSize(_page);
        var dpi = VisualTreeHelper.GetDpi(this);
        var fit = Math.Min(ActualWidth / w, ActualHeight / h);
        var px = (int)(w * fit * dpi.DpiScaleX);
        var py = (int)(h * fit * dpi.DpiScaleY);
        var r = _doc.RenderPage(_page, Math.Max(1, px), Math.Max(1, py));
        var bmp = BitmapSource.Create(r.PixelWidth, r.PixelHeight, 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Bgra32, null, r.Pixels, r.Stride);
        bmp.Freeze();
        _image.Source = bmp;
        _counter.Text = $"{_page + 1} / {_doc.PageCount}";
        _laser.Clear();
    }

    protected override void OnManipulationStarting(ManipulationStartingEventArgs e)
    {
        _swipe = 0;
        e.ManipulationContainer = this;
        e.Mode = ManipulationModes.TranslateX;
        e.Handled = true;
    }

    protected override void OnManipulationDelta(ManipulationDeltaEventArgs e)
    {
        _swipe += e.DeltaManipulation.Translation.X;
        e.Handled = true;
    }

    protected override void OnManipulationCompleted(ManipulationCompletedEventArgs e)
    {
        if (Math.Abs(_swipe) > 80) Go(_swipe < 0 ? +1 : -1);
        e.Handled = true;
    }

}
