using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SPdf.Core;

namespace SPdf.App.Views;

/// <summary>
/// Piccola finestra di opzioni costruita da codice (titolo, campi, pulsanti), con lo stile di S-PDF.
/// Usata per le finestre semplici: esporta immagini, compressione, protezione, stampa, intestazioni.
/// </summary>
public sealed class FormWindow : Window
{
    private readonly StackPanel _body = new();
    private readonly Button _ok;
    private Func<string?>? _validate;

    public FormWindow(Window owner, string title, string subtitle, string okText = "OK", double width = 520)
    {
        Owner = owner;
        Title = title;
        Width = width;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Background = Brushes.White;
        FontFamily = (FontFamily)FindResource("UiFont");

        var root = new StackPanel { Margin = new Thickness(24) };
        root.Children.Add(new TextBlock
        {
            Text = title, FontSize = 20, FontWeight = FontWeights.SemiBold,
            FontFamily = (FontFamily)FindResource("DisplayFont"), Foreground = (Brush)FindResource("InkTextBrush"),
        });
        if (!string.IsNullOrEmpty(subtitle))
            root.Children.Add(new TextBlock
            {
                Text = subtitle, FontSize = 12, Foreground = (Brush)FindResource("MutedBrush"),
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 6),
            });
        root.Children.Add(_body);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 22, 0, 0) };
        var cancel = new Button { Content = L.T("Annulla"), Style = (Style)FindResource("SecondaryButton"), IsCancel = true, Margin = new Thickness(0, 0, 8, 0) };
        _ok = new Button { Content = okText, Style = (Style)FindResource("PrimaryButton"), IsDefault = true, MinWidth = 110 };
        _ok.Click += (_, _) =>
        {
            var error = _validate?.Invoke();
            if (error != null)
            {
                MessageBox.Show(this, error, L.T("S-PDF Note"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            DialogResult = true;
        };
        buttons.Children.Add(cancel);
        buttons.Children.Add(_ok);
        root.Children.Add(buttons);
        Content = root;
    }

    /// <summary>Controllo prima di chiudere con OK: restituisce un messaggio d'errore o null.</summary>
    public void Validate(Func<string?> check) => _validate = check;

    public TextBlock Label(string text)
    {
        var t = new TextBlock
        {
            Text = text.ToUpperInvariant(), FontSize = 11, FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("MutedBrush"), Margin = new Thickness(2, 14, 0, 6),
        };
        _body.Children.Add(t);
        return t;
    }

    public void Hint(string text) => _body.Children.Add(new TextBlock
    {
        Text = text, FontSize = 12, Foreground = (Brush)FindResource("MutedBrush"),
        TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 4, 0, 0),
    });

    public TextBox Text(string label, string value = "", bool password = false, double width = double.NaN)
    {
        Label(label);
        var box = new TextBox { Text = value, Style = (Style)FindResource("RoundTextBox"), Height = 36, FontSize = 14, Width = width };
        if (!double.IsNaN(width)) box.HorizontalAlignment = HorizontalAlignment.Left;
        _body.Children.Add(box);
        return box;
    }

    public PasswordBox Password(string label)
    {
        Label(label);
        var box = new PasswordBox { Height = 36, FontSize = 14, Padding = new Thickness(8, 6, 8, 6) };
        _body.Children.Add(box);
        return box;
    }

    /// <summary>Tre caselle affiancate (sinistra, centro, destra).</summary>
    public (TextBox Left, TextBox Center, TextBox Right) Row3(string label, string l = "", string c = "", string r = "")
    {
        Label(label);
        var grid = new Grid();
        for (var i = 0; i < 3; i++) grid.ColumnDefinitions.Add(new ColumnDefinition());
        TextBox Make(int col, string v, string tip)
        {
            var b = new TextBox
            {
                Text = v, Style = (Style)FindResource("RoundTextBox"), Height = 34, FontSize = 13, ToolTip = tip,
                Margin = new Thickness(col == 0 ? 0 : 4, 0, col == 2 ? 0 : 4, 0),
            };
            Grid.SetColumn(b, col);
            grid.Children.Add(b);
            return b;
        }
        var a = Make(0, l, L.T("A sinistra"));
        var b2 = Make(1, c, L.T("Al centro"));
        var c3 = Make(2, r, L.T("A destra"));
        _body.Children.Add(grid);
        return (a, b2, c3);
    }

    public CheckBox Check(string text, bool value)
    {
        var c = new CheckBox { Content = text, IsChecked = value, Margin = new Thickness(0, 12, 0, 0), FontSize = 13 };
        _body.Children.Add(c);
        return c;
    }

    public ComboBox Choice(string label, int selected, params string[] items)
    {
        Label(label);
        var box = new ComboBox { Height = 34, MinWidth = 240, HorizontalAlignment = HorizontalAlignment.Left, FontSize = 13, VerticalContentAlignment = VerticalAlignment.Center };
        foreach (var i in items) box.Items.Add(i);
        box.SelectedIndex = Math.Clamp(selected, 0, items.Length - 1);
        _body.Children.Add(box);
        return box;
    }

    public void Add(UIElement element) => _body.Children.Add(element);

    public bool Ask() => ShowDialog() == true;
}
