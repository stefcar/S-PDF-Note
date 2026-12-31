using System.Windows;
using SPdf.App.ViewModels;
using SPdf.Core;

namespace SPdf.App.Views;

/// <summary>Scelta di come dividere il documento: ogni N pagine o per intervalli.</summary>
public partial class SplitWindow : Window
{
    private readonly int _pageCount;
    private bool _ready;

    /// <summary>Gruppi di pagine (indici da 0), uno per file.</summary>
    public List<List<int>>? Result { get; private set; }

    public SplitWindow(int pageCount)
    {
        InitializeComponent();
        _pageCount = pageCount;
        InfoText.Text = L.T("Il documento ha {0} pagine. Ogni parte viene salvata come file separato, con annotazioni e appunti.", pageCount);
        RangesBox.Text = pageCount > 1 ? $"1-{Math.Max(1, pageCount / 2)}, {Math.Max(1, pageCount / 2) + 1}-{pageCount}" : "1";
        _ready = true;
        Update();
    }

    private List<List<int>>? Compute()
    {
        if (EveryRadio.IsChecked == true)
            return int.TryParse(EveryBox.Text.Trim(), out var n) && n >= 1 ? MainViewModel.EveryN(n, _pageCount) : null;
        return MainViewModel.ParseRanges(RangesBox.Text, _pageCount);
    }

    private void Update()
    {
        if (!_ready) return;
        var groups = Compute();
        OkButton.IsEnabled = groups != null;
        if (groups == null)
        {
            PreviewText.Text = EveryRadio.IsChecked == true
                ? L.T("Indica un numero di pagine valido.")
                : L.T("Intervalli non validi: usa numeri da 1 a {0}, separati da virgole.", _pageCount);
            return;
        }
        var shown = groups.Take(6).Select(g => L.T("• pagine ") + MainViewModel.FormatRanges(g));
        PreviewText.Text = L.T("Verranno creati {0} file:\n", groups.Count) + string.Join("\n", shown)
                           + (groups.Count > 6 ? L.T("\n… e altri {0}", groups.Count - 6) : "");
    }

    private void OnChanged(object sender, RoutedEventArgs e) => Update();

    private void EveryBox_GotFocus(object sender, RoutedEventArgs e) => EveryRadio.IsChecked = true;

    private void RangesBox_GotFocus(object sender, RoutedEventArgs e) => RangesRadio.IsChecked = true;

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        Result = Compute();
        if (Result == null) return;
        DialogResult = true;
    }
}
