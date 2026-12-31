using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using SPdf.App.Ink;
using SPdf.App.ViewModels;
using SPdf.Core.Annotations;
using SPdf.Core;

namespace SPdf.App.Views;

/// <summary>Creazione di un timbro di testo personalizzato.</summary>
public partial class StampWindow : Window
{
    private static readonly uint[] Colors = { 0xFFE5484D, 0xFFC4282E, 0xFF1E8E3E, 0xFF2563EB, 0xFF1F2B5B, 0xFF7C3AED, 0xFFF97316, 0xFF6B7280 };
    private uint _color = Colors[0];

    public StampTemplate? Result { get; private set; }

    public StampWindow()
    {
        InitializeComponent();
        foreach (var c in Colors)
        {
            var rb = new RadioButton
            {
                GroupName = "StampColor",
                IsChecked = c == _color,
                Margin = new Thickness(0, 0, 8, 0),
                Cursor = System.Windows.Input.Cursors.Hand,
                Tag = c,
                Template = SwatchTemplate(c),
            };
            rb.Checked += (_, _) => { _color = (uint)rb.Tag; Refresh(); };
            ColorPanel.Children.Add(rb);
        }
        TitleBox.Text = L.T("APPROVATO");
        Loaded += (_, _) => { TitleBox.Focus(); TitleBox.SelectAll(); };
        Refresh();
    }

    private static ControlTemplate SwatchTemplate(uint argb)
    {
        var grid = new FrameworkElementFactory(typeof(Grid));
        grid.SetValue(WidthProperty, 30.0);
        grid.SetValue(HeightProperty, 30.0);
        grid.SetValue(Panel.BackgroundProperty, Brushes.Transparent);

        var ring = new FrameworkElementFactory(typeof(Ellipse), "Ring");
        ring.SetValue(WidthProperty, 28.0);
        ring.SetValue(HeightProperty, 28.0);
        ring.SetValue(Shape.StrokeProperty, new SolidColorBrush(Color.FromRgb(0x1B, 0x1F, 0x2A)));
        ring.SetValue(Shape.StrokeThicknessProperty, 2.0);
        ring.SetValue(VisibilityProperty, Visibility.Collapsed);
        grid.AppendChild(ring);

        var dot = new FrameworkElementFactory(typeof(Ellipse));
        dot.SetValue(WidthProperty, 20.0);
        dot.SetValue(HeightProperty, 20.0);
        dot.SetValue(Shape.FillProperty, new SolidColorBrush(InkTools.ToColor(argb)));
        grid.AppendChild(dot);

        var template = new ControlTemplate(typeof(RadioButton)) { VisualTree = grid };
        var trigger = new Trigger { Property = System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, Value = true };
        trigger.Setters.Add(new Setter(VisibilityProperty, Visibility.Visible, "Ring"));
        template.Triggers.Add(trigger);
        return template;
    }

    private void OnChanged(object sender, RoutedEventArgs e) => Refresh();

    private void Refresh()
    {
        if (PreviewTitle == null) return;
        var brush = new SolidColorBrush(InkTools.ToColor(_color));
        Preview.BorderBrush = brush;
        PreviewTitle.Foreground = brush;
        PreviewSub.Foreground = brush;
        PreviewTitle.Text = string.IsNullOrWhiteSpace(TitleBox.Text) ? L.T("TIMBRO") : TitleBox.Text.Trim();
        PreviewSub.Text = DynamicBox.IsChecked == true ? $"{MainViewModel.UserDisplayName} · {MainViewModel.NowText}" : "";
        PreviewSub.Visibility = DynamicBox.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        var title = TitleBox.Text.Trim();
        if (title.Length == 0)
        {
            TitleBox.Focus();
            return;
        }
        Result = new StampTemplate
        {
            Kind = StampKind.Text,
            Title = title,
            Color = _color,
            Dynamic = DynamicBox.IsChecked == true,
            Width = Math.Clamp(40 + title.Length * 11, 110, 260),
            Height = 46,
        };
        DialogResult = true;
    }
}
