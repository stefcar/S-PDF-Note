using System.Diagnostics;
using System.IO;
using CommunityToolkit.Mvvm.Input;
using SPdf.Core.Documents;
using SPdf.Core.Settings;
using SPdf.Writer;
using SPdf.Core;

namespace SPdf.App.ViewModels;

/// <summary>Apertura dei file firmati .p7m: il PDF contenuto si apre come nuovo documento, gli altri file con Windows.</summary>
public sealed partial class MainViewModel
{
    public bool IsFromP7m => Session?.P7m != null;

    public string P7mBadge => Session?.P7m is { } p
        ? L.T("Da file firmato · {0} {1} (non verificate)", p.Signers.Count, (p.Signers.Count == 1 ? "firma" : "firme"))
        : "";

    private IRelayCommand? _showP7mCommand;
    public IRelayCommand ShowP7mCommand => _showP7mCommand ??= new RelayCommand(() =>
    {
        if (Session?.P7m is { } p) _view?.ShowP7m(p, alreadyOpen: true);
    });

    private async Task OpenP7mAsync(string path)
    {
        if (_view == null) return;
        P7mContent content;
        SetBusy(L.T("Lettura del file firmato…"));
        try
        {
            content = await Task.Run(() => P7mReader.Read(path));
        }
        catch (Exception ex)
        {
            AppPaths.Log("Lettura .p7m fallita: " + ex);
            _view.ShowError(L.T("Impossibile aprire il file firmato:\n{0}", ex.Message));
            return;
        }
        finally
        {
            ClearBusy();
        }

        AddRecent(path);
        if (!content.IsPdf)
        {
            // Word, XML, immagini...: dettagli e apertura con il programma predefinito
            _view.ShowP7m(content, alreadyOpen: false);
            return;
        }

        var temp = ExtractToTemp(content);
        await OpenPathAsync(temp);
        if (Session == null || !string.Equals(Session.OriginalPath, temp, StringComparison.OrdinalIgnoreCase)) return;

        // il PDF estratto è un documento nuovo: salvando si sceglie dove, il .p7m originale non si tocca
        Session.OriginalPath = null;
        Session.SuggestedName = content.FileName;
        Session.P7m = content;
        RemoveRecent(temp);
        RaiseDocumentProperties();
        OnPropertyChanged(nameof(IsFromP7m));
        OnPropertyChanged(nameof(P7mBadge));
        ShowStatus(content.Signers.Count > 0
            ? L.T("Firmato da {0} — firme non verificate", content.SignerNames)
            : L.T("Documento estratto dal file firmato"));
    }

    /// <summary>Scrive il documento contenuto in una cartella temporanea, con il suo nome.</summary>
    public static string ExtractToTemp(P7mContent content)
    {
        var dir = Path.Combine(AppPaths.TempDir, "p7m-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, SafeName(content.FileName));
        File.WriteAllBytes(file, content.Content);
        return file;
    }

    /// <summary>Apre il documento contenuto con il programma predefinito di Windows.</summary>
    public void OpenWithDefaultProgram(P7mContent content)
    {
        try
        {
            var file = ExtractToTemp(content);
            Process.Start(new ProcessStartInfo(file) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _view?.ShowError(L.T("Nessun programma ha aperto il file:\n{0}", ex.Message));
        }
    }

    private static string SafeName(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return string.IsNullOrWhiteSpace(name) ? "documento" : name;
    }
}
