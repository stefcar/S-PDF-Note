using System.IO;
using System.Windows;
using Microsoft.Win32;
using SPdf.App.ViewModels;
using SPdf.Core.Documents;
using SPdf.Core;

namespace SPdf.App.Views;

/// <summary>Firmatari di un file .p7m e azioni sul documento contenuto.</summary>
public partial class P7mWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly P7mContent _content;

    private sealed record SignerRow(string Name, string Line1, string Line2);

    public P7mWindow(MainViewModel vm, P7mContent content, bool alreadyOpen)
    {
        InitializeComponent();
        _vm = vm;
        _content = content;

        TitleText.Text = content.FileName;
        var kb = content.Content.Length / 1024.0;
        SubtitleText.Text = L.T("Contenuto di \"{0}\" · {1}", Path.GetFileName(content.SourcePath), (kb > 1024 ? L.T("{0:0.0} MB", kb / 1024) : L.T("{0:0} KB", kb)))
                            + (content.Levels > 1 ? L.T(" · {0} buste di firma annidate", content.Levels) : "");

        SignersList.ItemsSource = content.Signers.Count == 0
            ? new[] { new SignerRow(L.T("Nessun firmatario leggibile"), L.T("La busta non contiene certificati."), "") }
            : content.Signers.Select(Row).ToList();

        if (content.IsPdf)
        {
            OpenButton.Content = L.T("Apri in S-PDF Note");
            OpenButton.Visibility = alreadyOpen ? Visibility.Collapsed : Visibility.Visible;
        }
        else
        {
            OpenButton.Content = L.T("Apri con il programma predefinito");
        }
    }

    private static SignerRow Row(P7mSigner s)
    {
        var parts1 = new List<string>();
        if (!string.IsNullOrEmpty(s.TaxCode)) parts1.Add("CF " + s.TaxCode);
        if (!string.IsNullOrEmpty(s.Organization)) parts1.Add(s.Organization!);
        if (s.SigningTime is { } t) parts1.Add(L.T("firmato il {0:dd/MM/yyyy} alle {1:HH:mm}", t, t));
        if (s.Level > 1) parts1.Add(L.T("busta {0}", s.Level));

        var parts2 = new List<string>();
        if (!string.IsNullOrEmpty(s.Issuer)) parts2.Add(L.T("Certificato emesso da ") + s.Issuer);
        if (s.CertificateFrom is { } f && s.CertificateTo is { } to)
            parts2.Add(L.T("valido dal {0:dd/MM/yyyy} al {1:dd/MM/yyyy}", f, to) + (to < DateTime.Now ? L.T(" (oggi scaduto)") : ""));
        return new SignerRow(s.Name, string.Join(" · ", parts1), string.Join(" · ", parts2));
    }

    private async void Open_Click(object sender, RoutedEventArgs e)
    {
        Close();
        if (_content.IsPdf) await _vm.OpenPathAsync(_content.SourcePath);
        else _vm.OpenWithDefaultProgram(_content);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var ext = Path.GetExtension(_content.FileName);
        var dlg = new SaveFileDialog
        {
            Title = L.T("Salva il documento contenuto"),
            FileName = _content.FileName,
            Filter = L.T("Documento") + $" ({ext})|*{ext}|" + L.T("Tutti i file") + " (*.*)|*.*",
            InitialDirectory = Path.GetDirectoryName(_content.SourcePath) ?? "",
            OverwritePrompt = true,
        };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            File.WriteAllBytes(dlg.FileName, _content.Content);
            MessageBox.Show(this, L.T("Salvato \"{0}\".", Path.GetFileName(dlg.FileName)), L.T("S-PDF Note"), MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, L.T("Impossibile salvare: ") + ex.Message, L.T("S-PDF Note"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
