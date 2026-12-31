using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SPdf.App.Services;
using SPdf.Core;
using SPdf.Core.Settings;

namespace SPdf.App.Views;

/// <summary>Informazioni su S-PDF Note: versione, autore, licenza, sorgenti e librerie usate.</summary>
public sealed class AboutWindow : Window
{
    public AboutWindow(Window owner)
    {
        Owner = owner;
        Title = L.T("Informazioni su S-PDF Note");
        Width = 520;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Background = (Brush)FindResource("SurfaceBrush");
        FontFamily = (FontFamily)FindResource("UiFont");
        var ink = (Brush)FindResource("InkTextBrush");
        var muted = (Brush)FindResource("MutedBrush");

        var root = new StackPanel { Margin = new Thickness(28, 24, 28, 22) };
        var head = new StackPanel { Orientation = Orientation.Horizontal };
        head.Children.Add(new Image
        {
            Source = new BitmapImage(new Uri("pack://application:,,,/Assets/spdf-64.png")), Width = 56, Height = 56,
            Margin = new Thickness(0, 0, 16, 0),
        });
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        names.Children.Add(new TextBlock { Text = L.T("S-PDF Note"), FontSize = 26, FontWeight = FontWeights.SemiBold, Foreground = ink, FontFamily = (FontFamily)FindResource("DisplayFont") });
        names.Children.Add(new TextBlock
        {
            Text = L.T("Versione {0}", StoreInfo.Version) + " · " + (StoreInfo.IsPackaged ? L.T("Microsoft Store") : AppPaths.IsPortable ? L.T("portable") : L.T("installer")),
            Foreground = muted, FontSize = 13,
        });
        head.Children.Add(names);
        root.Children.Add(head);

        void Para(string text, double top = 14) => root.Children.Add(new TextBlock
        {
            Text = text, TextWrapping = TextWrapping.Wrap, Foreground = ink, FontSize = 13.5, Margin = new Thickness(0, top, 0, 0),
        });
        void Link(string text, string url)
        {
            var h = new Hyperlink(new Run(text)) { NavigateUri = new Uri(url) };
            h.RequestNavigate += (_, e) => { UpdateChecker.Open(e.Uri.ToString()); e.Handled = true; };
            root.Children.Add(new TextBlock(h) { Margin = new Thickness(0, 4, 0, 0), FontSize = 13.5 });
        }

        Para(L.T("Editor PDF per annotare con la penna, il mouse e le dita."), 18);
        Para(L.T("© Stefano C."), 12);
        Para(L.T("Software libero, gratuito, distribuito con licenza GNU Affero General Public License v3 (AGPL-3.0)."));
        if (Updates.SourcesUrl.Length > 0) Link(L.T("Codice sorgente"), Updates.SourcesUrl);
        Link(L.T("Testo della licenza"), "https://www.gnu.org/licenses/agpl-3.0.html");

        root.Children.Add(new TextBlock
        {
            Text = L.T("COMPONENTI DI TERZE PARTI"), FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = muted,
            Margin = new Thickness(0, 18, 0, 2),
        });
        foreach (var line in new[]
                 {
                     L.T("iText Core — AGPL-3.0 — itextpdf.com"),
                     L.T("PDFium — BSD-3-Clause / Apache-2.0 — pdfium.googlesource.com"),
                     L.T("Bouncy Castle — MIT — bouncycastle.org"),
                     L.T("CommunityToolkit.Mvvm — MIT — github.com/CommunityToolkit"),
                 })
            root.Children.Add(new TextBlock { Text = line, Foreground = ink, FontSize = 12.5, Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap });

        Para(L.T("Dati e impostazioni: {0}", AppPaths.DataRoot), 16);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        if (StoreInfo.IsPackaged || Updates.Available)
        {
            var check = new Button { Content = L.T("Controlla aggiornamenti"), Style = (Style)FindResource("SecondaryButton"), Margin = new Thickness(0, 0, 8, 0) };
            check.Click += async (_, _) => { check.IsEnabled = false; await UpdateChecker.CheckAsync(this, quiet: false); check.IsEnabled = true; };
            buttons.Children.Add(check);
        }
        var guide = new Button { Content = L.T("Guida"), Style = (Style)FindResource("SecondaryButton"), Margin = new Thickness(0, 0, 8, 0) };
        guide.Click += (_, _) => { var o = Owner; Close(); GuideWindow.ShowGuide(o); };
        buttons.Children.Add(guide);
        var ok = new Button { Content = "OK", Style = (Style)FindResource("PrimaryButton"), IsDefault = true, IsCancel = true, MinWidth = 100 };
        ok.Click += (_, _) => Close();
        buttons.Children.Add(ok);
        root.Children.Add(buttons);
        Content = root;
    }
}
