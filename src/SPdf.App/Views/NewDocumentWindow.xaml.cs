using System.Windows;
using SPdf.Core.Documents;

namespace SPdf.App.Views;

public partial class NewDocumentWindow : Window
{
    public NewDocumentOptions? Result { get; private set; }

    public NewDocumentWindow(NewDocumentOptions defaults)
    {
        InitializeComponent();
        switch (defaults.Template)
        {
            case PaperTemplate.Blank: TplBlank.IsChecked = true; break;
            case PaperTemplate.Grid: TplGrid.IsChecked = true; break;
            case PaperTemplate.Dots: TplDots.IsChecked = true; break;
            default: TplLines.IsChecked = true; break;
        }
        (defaults.Format == PaperFormat.A3 ? SizeA3 : SizeA4).IsChecked = true;
        (defaults.Orientation == PaperOrientation.Landscape ? OrientLandscape : OrientPortrait).IsChecked = true;
        PagesBox.Text = Math.Clamp(defaults.PageCount, 1, 200).ToString();
    }

    private int Pages
    {
        get => int.TryParse(PagesBox.Text, out var n) ? Math.Clamp(n, 1, 200) : 1;
        set => PagesBox.Text = Math.Clamp(value, 1, 200).ToString();
    }

    private void Minus_Click(object sender, RoutedEventArgs e) => Pages--;

    private void Plus_Click(object sender, RoutedEventArgs e) => Pages++;

    private void Create_Click(object sender, RoutedEventArgs e)
    {
        var template = TplBlank.IsChecked == true ? PaperTemplate.Blank
            : TplGrid.IsChecked == true ? PaperTemplate.Grid
            : TplDots.IsChecked == true ? PaperTemplate.Dots
            : PaperTemplate.Lines;
        Result = new NewDocumentOptions(
            template,
            SizeA3.IsChecked == true ? PaperFormat.A3 : PaperFormat.A4,
            OrientLandscape.IsChecked == true ? PaperOrientation.Landscape : PaperOrientation.Portrait,
            Pages);
        DialogResult = true;
    }
}
