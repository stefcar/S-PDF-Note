using System.Windows;
using SPdf.Core;

namespace SPdf.App.Views;

/// <summary>Testo di una nota o di una casella di testo (con dimensione e grassetto).</summary>
public partial class TextEditWindow : Window
{
    public string Text => Editor.Text;
    public double FontSizeValue => SizeSlider.Value;
    public bool IsBold => BoldBox.IsChecked == true;

    public TextEditWindow(string heading, string subHeading, string text, bool showFormat, double fontSize = 12, bool bold = false)
    {
        InitializeComponent();
        // correttore ortografico nella lingua dell'interfaccia
        Editor.Language = System.Windows.Markup.XmlLanguage.GetLanguage(L.WindowsTag);
        Title = heading;
        Heading.Text = heading;
        SubHeading.Text = subHeading;
        Editor.Text = text;
        FormatPanel.Visibility = showFormat ? Visibility.Visible : Visibility.Collapsed;
        SizeSlider.Value = Math.Clamp(fontSize, 6, 48);
        BoldBox.IsChecked = bold;
        Loaded += (_, _) =>
        {
            Editor.Focus();
            Editor.CaretIndex = Editor.Text.Length;
        };
    }

    private void Ok_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
