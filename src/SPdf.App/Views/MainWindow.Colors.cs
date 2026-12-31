using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using SPdf.App.ViewModels;
using SPdf.Core;

namespace SPdf.App.Views;

/// <summary>Selettore di colore, personalizzazione della tavolozza e contagocce.</summary>
public partial class MainWindow
{
    public uint? PickColor(uint initial, IReadOnlyList<uint> recent, string title)
    {
        var dlg = new ColorPickerWindow(this, initial, recent, title);
        return dlg.ShowDialog() == true ? dlg.Color : null;
    }

    /// <summary>Tasto destro su un colore della tavolozza: personalizza o ripristina.</summary>
    private void Swatch_RightClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ColorSwatch swatch } fe || swatch.Slot < 0) return;
        var menu = new ContextMenu { PlacementTarget = fe, Placement = PlacementMode.Bottom };
        var custom = new MenuItem { Header = L.T("Personalizza questo colore…") };
        custom.Click += (_, _) => _vm.CustomizeSwatch(swatch);
        var reset = new MenuItem { Header = L.T("Ripristina colore originale"), IsEnabled = swatch.IsCustomized };
        reset.Click += (_, _) => _vm.ResetSwatch(swatch);
        menu.Items.Add(custom);
        menu.Items.Add(reset);
        menu.IsOpen = true;
        e.Handled = true;
    }

    // ================================================================== contagocce

    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern uint GetPixel(IntPtr hdc, int x, int y);

    private Action<uint>? _eyedropper;
    private Popup? _lens;
    private Ellipse? _lensDot;
    private TextBlock? _lensText;

    /// <summary>Colore del pixel dello schermo sotto il punto (coordinate della finestra).</summary>
    private uint ScreenColorAt(Point p)
    {
        var s = PointToScreen(p);
        var hdc = GetDC(IntPtr.Zero);
        try
        {
            var c = GetPixel(hdc, (int)Math.Round(s.X), (int)Math.Round(s.Y));
            if (c == 0xFFFFFFFF) return 0xFF000000; // fuori dallo schermo
            // COLORREF = 0x00BBGGRR
            return 0xFF000000u | ((c & 0xFF) << 16) | (c & 0xFF00) | ((c >> 16) & 0xFF);
        }
        finally { ReleaseDC(IntPtr.Zero, hdc); }
    }

    public void StartEyedropper(Action<uint> onPicked)
    {
        _eyedropper = onPicked;
        Mouse.OverrideCursor = Cursors.Cross;
        if (_lens == null)
        {
            _lensDot = new Ellipse { Width = 34, Height = 34, Stroke = Brushes.White, StrokeThickness = 3 };
            _lensText = new TextBlock { FontSize = 11, Foreground = Brushes.White, Margin = new Thickness(8, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            panel.Children.Add(_lensDot);
            panel.Children.Add(_lensText);
            _lens = new Popup
            {
                AllowsTransparency = true, Placement = PlacementMode.Relative, PlacementTarget = this, IsHitTestVisible = false,
                Child = new Border
                {
                    Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x1B, 0x1F, 0x2A)), CornerRadius = new CornerRadius(22),
                    Padding = new Thickness(4), Child = panel, IsHitTestVisible = false,
                },
            };
        }
        UpdateLens(Mouse.GetPosition(this));
        _lens.IsOpen = true;
        PreviewMouseMove += Eyedropper_Move;
        PreviewMouseLeftButtonDown += Eyedropper_MouseDown;
        PreviewStylusDown += Eyedropper_StylusDown;
        Deactivated += Eyedropper_Deactivated;
    }

    private void UpdateLens(Point p)
    {
        if (_lens == null || _lensDot == null || _lensText == null) return;
        var c = ScreenColorAt(p);
        _lensDot.Fill = new SolidColorBrush(Color.FromRgb((byte)(c >> 16), (byte)(c >> 8), (byte)c));
        _lensText.Text = MainViewModel.Hex(c);
        // la lente sta in alto a destra del puntatore, per non coprire il punto
        _lens.HorizontalOffset = p.X + 18;
        _lens.VerticalOffset = p.Y - 52;
    }

    private void Eyedropper_Move(object sender, MouseEventArgs e) => UpdateLens(e.GetPosition(this));

    private void Eyedropper_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_eyedropper == null) return;
        FinishEyedropper(ScreenColorAt(e.GetPosition(this)));
        e.Handled = true;
    }

    private void Eyedropper_StylusDown(object sender, StylusDownEventArgs e)
    {
        if (_eyedropper == null) return;
        FinishEyedropper(ScreenColorAt(e.GetPosition(this)));
        e.Handled = true;
    }

    private void Eyedropper_Deactivated(object? sender, EventArgs e) => CancelEyedropper();

    /// <summary>Esc: annulla il contagocce. Restituisce true se era attivo.</summary>
    public bool CancelEyedropper()
    {
        if (_eyedropper == null) return false;
        EndEyedropper();
        _vm.ShowStatus(L.T("Contagocce annullato"));
        return true;
    }

    private void FinishEyedropper(uint color)
    {
        var callback = _eyedropper;
        EndEyedropper();
        callback?.Invoke(color);
    }

    private void EndEyedropper()
    {
        _eyedropper = null;
        Mouse.OverrideCursor = null;
        if (_lens != null) _lens.IsOpen = false;
        PreviewMouseMove -= Eyedropper_Move;
        PreviewMouseLeftButtonDown -= Eyedropper_MouseDown;
        PreviewStylusDown -= Eyedropper_StylusDown;
        Deactivated -= Eyedropper_Deactivated;
    }
}
