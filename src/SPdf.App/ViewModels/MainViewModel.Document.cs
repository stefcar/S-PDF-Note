using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SPdf.App.Services;
using SPdf.Core;
using SPdf.Core.Documents;
using SPdf.Core.Settings;
using SPdf.Writer;

namespace SPdf.App.ViewModels;

/// <summary>Riga dell'indice (segnalibri) nel pannello laterale.</summary>
public sealed class OutlineRow
{
    public required OutlineItem Item { get; init; }
    public string Title => string.IsNullOrWhiteSpace(Item.Title) ? L.T("(senza titolo)") : Item.Title;
    public string PageLabel => Item.PageIndex >= 0 ? (Item.PageIndex + 1).ToString() : "";
    public Thickness Indent => new(Item.Level * 14, 0, 0, 0);
}

/// <summary>Pannello laterale: cosa mostra.</summary>
public enum SideTab { Pages = 0, Outline = 1, Annotations = 2, Attachments = 3 }

/// <summary>Strumenti sul documento intero: indice, allegati, intestazioni, esportazioni, protezione.</summary>
public sealed partial class MainViewModel
{
    public ObservableCollection<OutlineRow> Outline { get; } = new();
    public ObservableCollection<AttachmentInfo> Attachments { get; } = new();

    private SideTab _sideTab;
    public SideTab SideTab
    {
        get => _sideTab;
        set
        {
            if (!SetProperty(ref _sideTab, value)) return;
            OnPropertyChanged(nameof(SidePanelWidth));
            OnPropertyChanged(nameof(IsSidePages));
            OnPropertyChanged(nameof(IsSideOutline));
            OnPropertyChanged(nameof(IsSideAnnotations));
            OnPropertyChanged(nameof(IsSideAttachments));
            if (value == SideTab.Outline) RefreshOutline();
            if (value == SideTab.Attachments) RefreshAttachments();
            if (value == SideTab.Annotations) RefreshAnnotationList();
        }
    }

    public bool IsSidePages { get => _sideTab == SideTab.Pages; set { if (value) SideTab = SideTab.Pages; } }
    public bool IsSideOutline { get => _sideTab == SideTab.Outline; set { if (value) SideTab = SideTab.Outline; } }
    public bool IsSideAnnotations { get => _sideTab == SideTab.Annotations; set { if (value) SideTab = SideTab.Annotations; } }
    public bool IsSideAttachments { get => _sideTab == SideTab.Attachments; set { if (value) SideTab = SideTab.Attachments; } }

    public double SidePanelWidth => _sideTab == SideTab.Pages ? 176 : 280;

    public bool HasOutline => Outline.Count > 0;
    public bool HasAttachments => Attachments.Count > 0;

    private bool _documentHooks;

    /// <summary>Aggiorna i pannelli quando il file cambia o si apre un altro documento.</summary>
    private void EnsureDocumentHooks()
    {
        if (_documentHooks) return;
        _documentHooks = true;
        DocumentStructureChanged += (_, _) => RefreshSidePanel();
        Undo.Changed += (_, _) =>
        {
            if (_sideTab == SideTab.Annotations) RefreshAnnotationList();
        };
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(HasDocument)) RefreshSidePanel();
        };
    }

    private void RefreshSidePanel()
    {
        RefreshOutline();
        if (_sideTab == SideTab.Attachments) RefreshAttachments();
        if (_sideTab == SideTab.Annotations) RefreshAnnotationList();
    }

    // ================================================================== indice

    public void RefreshOutline()
    {
        Outline.Clear();
        try
        {
            if (Session != null)
                foreach (var item in Session.Renderer.GetOutline())
                    Outline.Add(new OutlineRow { Item = item });
        }
        catch (Exception ex)
        {
            AppPaths.Log("Indice non leggibile: " + ex.Message);
        }
        OnPropertyChanged(nameof(HasOutline));
    }

    public void GoToOutline(OutlineRow? row)
    {
        if (row != null && row.Item.PageIndex >= 0) GoToPage(row.Item.PageIndex);
    }

    public async Task AddBookmarkAsync(OutlineRow? parent)
    {
        if (_view == null || !HasDocument || IsReadOnly) return;
        var page = CurrentPageIndex;
        var title = _view.AskText(L.T("Nuovo segnalibro"), L.T("Punta alla pagina {0}", page + 1) +
            (parent != null ? L.T(", dentro \"{0}\"", parent.Title) : ""), L.T("Pagina {0}", page + 1));
        if (string.IsNullOrWhiteSpace(title)) return;
        var path = parent?.Item.Path;
        if (await RunDocumentEditAsync(L.T("Aggiunta segnalibro…"),
                (file, pwd) => PdfTools.Edit(file, pwd, doc => PdfTools.AddBookmark(doc, title.Trim(), page, path))))
            ShowStatus(L.T("Segnalibro aggiunto"));
    }

    public async Task RenameBookmarkAsync(OutlineRow row)
    {
        if (_view == null || IsReadOnly) return;
        var title = _view.AskText(L.T("Rinomina segnalibro"), "", row.Item.Title);
        if (string.IsNullOrWhiteSpace(title) || title == row.Item.Title) return;
        await RunDocumentEditAsync(L.T("Rinomina…"), (file, pwd) => PdfTools.Edit(file, pwd, doc => PdfTools.RenameBookmark(doc, row.Item.Path, title.Trim())));
    }

    public async Task RetargetBookmarkAsync(OutlineRow row)
    {
        if (IsReadOnly) return;
        var page = CurrentPageIndex;
        if (await RunDocumentEditAsync(L.T("Aggiornamento segnalibro…"),
                (file, pwd) => PdfTools.Edit(file, pwd, doc => PdfTools.RetargetBookmark(doc, row.Item.Path, page))))
            ShowStatus(L.T("\"{0}\" ora punta alla pagina {1}", row.Title, page + 1));
    }

    public async Task DeleteBookmarkAsync(OutlineRow row)
    {
        if (_view == null || IsReadOnly) return;
        if (_view.Ask(L.T("Eliminare il segnalibro \"{0}\" (e quelli contenuti)?", row.Title), MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        await RunDocumentEditAsync(L.T("Eliminazione segnalibro…"), (file, pwd) => PdfTools.Edit(file, pwd, doc => PdfTools.DeleteBookmark(doc, row.Item.Path)));
    }

    // ================================================================== allegati

    public void RefreshAttachments()
    {
        Attachments.Clear();
        if (Session != null)
        {
            try
            {
                foreach (var a in PdfTools.ListAttachments(Session.WorkingPath, Session.Password)) Attachments.Add(a);
            }
            catch (Exception ex)
            {
                AppPaths.Log("Allegati non leggibili: " + ex.Message);
            }
        }
        OnPropertyChanged(nameof(HasAttachments));
    }

    public async Task AddAttachmentAsync()
    {
        if (_view == null || !HasDocument || IsReadOnly) return;
        var file = _view.AskAnyFile(L.T("Allega un file al PDF"));
        if (file == null) return;
        if (await RunDocumentEditAsync(L.T("Allegato in corso…"), (path, pwd) => PdfTools.Edit(path, pwd, doc => PdfTools.AddAttachment(doc, file, null))))
            ShowStatus(L.T("Allegato \"{0}\"", Path.GetFileName(file)));
    }

    public void OpenAttachment(AttachmentInfo a)
    {
        var file = ExtractAttachment(a, null);
        if (file == null) return;
        try { Process.Start(new ProcessStartInfo(file) { UseShellExecute = true }); }
        catch (Exception ex) { _view?.ShowError(L.T("Nessun programma ha aperto il file:\n{0}", ex.Message)); }
    }

    public void SaveAttachment(AttachmentInfo a)
    {
        var target = _view?.AskSaveAny(L.T("Salva allegato"), a.FileName);
        if (target == null) return;
        if (ExtractAttachment(a, target) != null) ShowStatus(L.T("Salvato \"{0}\"", Path.GetFileName(target)));
    }

    private string? ExtractAttachment(AttachmentInfo a, string? target)
    {
        if (Session == null) return null;
        try
        {
            var bytes = PdfTools.ReadAttachment(Session.WorkingPath, Session.Password, a.Key);
            if (bytes == null) return null;
            if (target == null)
            {
                var dir = Path.Combine(AppPaths.TempDir, "allegati-" + Guid.NewGuid().ToString("N")[..8]);
                Directory.CreateDirectory(dir);
                var name = a.FileName;
                foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
                target = Path.Combine(dir, name);
            }
            File.WriteAllBytes(target, bytes);
            return target;
        }
        catch (Exception ex)
        {
            _view?.ShowError(L.T("Impossibile estrarre l'allegato:\n{0}", ex.Message));
            return null;
        }
    }

    public async Task RemoveAttachmentAsync(AttachmentInfo a)
    {
        if (_view == null || IsReadOnly) return;
        if (_view.Ask(L.T("Togliere l'allegato \"{0}\" dal PDF?", a.FileName), MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        await RunDocumentEditAsync(L.T("Rimozione allegato…"), (path, pwd) => PdfTools.Edit(path, pwd, doc => PdfTools.RemoveAttachment(doc, a.Key)));
    }

    // ================================================================== intestazioni, numeri di pagina, filigrana

    public async Task HeaderFooterAsync()
    {
        if (_view == null || !HasDocument || IsReadOnly) return;
        var o = _view.AskHeaderFooter(PageCount, Path.GetFileNameWithoutExtension(Session!.DisplayName));
        if (o == null || o.IsEmpty) return;
        if (await RunDocumentEditAsync(L.T("Intestazioni e filigrana…"), (path, pwd) => PdfTools.Edit(path, pwd, doc => PdfTools.AddHeaderFooter(doc, o))))
            ShowStatus(L.T("Applicato. Puoi annullare con Ctrl+Z"));
    }

    // ================================================================== esportazioni

    /// <summary>Copia temporanea completa (pagine, tratti, annotazioni) per esportare, stampare, comprimere.</summary>
    public async Task<string?> SaveFullCopyAsync()
    {
        if (Session == null) return null;
        var temp = AppPaths.NewTempFile("export");
        var request = FullSaveRequest(temp);
        await Task.Run(() => _store.Save(request));
        return temp;
    }

    public async Task CompressAsync()
    {
        if (_view == null || Session == null) return;
        var quality = _view.AskCompressQuality();
        if (quality == null) return;
        var target = _view.AskSaveFile(Path.GetFileNameWithoutExtension(Session.DisplayName) + L.T(" - compresso.pdf"));
        if (target == null) return;
        var (maxSide, jpeg) = quality.Value switch { 0 => (2400, 85), 2 => (1200, 55), _ => (1700, 70) };
        SetBusy(L.T("Compressione…"));
        string? temp = null;
        try
        {
            temp = await SaveFullCopyAsync();
            var pwd = Session.Password;
            var (images, before, after) = await Task.Run(() =>
                PdfTools.Compress(temp!, pwd, target, bytes => ImageTools.RecompressJpeg(bytes, maxSide, jpeg)));
            var saved = before > 0 ? 100.0 * (before - after) / before : 0;
            _view.ShowInfo(after < before
                ? L.T("Fatto: da {0} a {1} (−{2:0}%), {3} immagini ricompresse.\n\n{4}", Size(before), Size(after), saved, images, target)
                : L.T("Il file era già compatto ({0}): non è stato possibile ridurlo ulteriormente.\n\n{1}", Size(after), target));
        }
        catch (Exception ex)
        {
            AppPaths.Log("Compressione fallita: " + ex);
            _view.ShowError(L.T("Compressione non riuscita:\n{0}", ex.Message));
        }
        finally
        {
            if (temp != null) TryDeleteTemp(temp);
            ClearBusy();
        }
    }

    private static string Size(long bytes) => bytes > 1024 * 1024 ? L.T("{0:0.0} MB", bytes / 1024.0 / 1024.0) : L.T("{0:0} KB", bytes / 1024.0);

    public async Task ProtectAsync()
    {
        if (_view == null || Session == null) return;
        var o = _view.AskProtection();
        if (o == null) return;
        var target = _view.AskSaveFile(Path.GetFileNameWithoutExtension(Session.DisplayName) + L.T(" - protetto.pdf"));
        if (target == null) return;
        await ExportCopyAsync(L.T("Protezione…"), (src, pwd) => PdfTools.Protect(src, pwd, target, o), target);
    }

    public async Task RemoveProtectionAsync()
    {
        if (_view == null || Session == null) return;
        if (string.IsNullOrEmpty(Session.Password))
        {
            _view.ShowInfo(L.T("Il documento non è protetto da una password di apertura."));
            return;
        }
        var target = _view.AskSaveFile(Path.GetFileNameWithoutExtension(Session.DisplayName) + L.T(" - senza password.pdf"));
        if (target == null) return;
        await ExportCopyAsync(L.T("Rimozione della password…"), (src, pwd) => PdfTools.RemoveProtection(src, pwd, target), target);
    }

    private async Task ExportCopyAsync(string busy, Action<string, string?> write, string target)
    {
        SetBusy(busy);
        string? temp = null;
        try
        {
            temp = await SaveFullCopyAsync();
            var pwd = Session!.Password;
            await Task.Run(() => write(temp!, pwd));
            ShowStatus(L.T("Salvato \"{0}\"", Path.GetFileName(target)));
        }
        catch (Exception ex)
        {
            AppPaths.Log("Esportazione fallita: " + ex);
            _view?.ShowError(L.T("Operazione non riuscita:\n{0}", ex.Message));
        }
        finally
        {
            if (temp != null) TryDeleteTemp(temp);
            ClearBusy();
        }
    }

    /// <summary>Pagine come immagini PNG o JPG (con annotazioni e appunti).</summary>
    public async Task ExportImagesAsync()
    {
        if (_view == null || Session == null) return;
        var o = _view.AskExportImages(PageCount, CurrentPageIndex);
        if (o == null) return;
        var folder = _view.AskFolder(L.T("Cartella in cui salvare le immagini"));
        if (folder == null) return;

        SetBusy(L.T("Esportazione delle immagini…"));
        string? temp = null;
        try
        {
            temp = await SaveFullCopyAsync();
            var baseName = Path.GetFileNameWithoutExtension(Session.DisplayName);
            var pwd = Session.Password;
            var count = await Task.Run(() =>
            {
                using var doc = _renderer.Open(File.ReadAllBytes(temp!), pwd);
                var n = 0;
                foreach (var i in o.Pages)
                {
                    var (w, h) = doc.GetPageSize(i);
                    var scale = o.Dpi / 72.0;
                    var page = doc.RenderPage(i, (int)Math.Round(w * scale), (int)Math.Round(h * scale));
                    var bmp = BitmapSource.Create(page.PixelWidth, page.PixelHeight, o.Dpi, o.Dpi, PixelFormats.Bgra32, null, page.Pixels, page.Stride);
                    BitmapEncoder enc = o.Jpeg ? new JpegBitmapEncoder { QualityLevel = 90 } : new PngBitmapEncoder();
                    enc.Frames.Add(BitmapFrame.Create(o.Jpeg ? new FormatConvertedBitmap(bmp, PixelFormats.Bgr24, null, 0) : bmp));
                    var file = Path.Combine(folder, L.T("{0} - pagina {1}", baseName, i + 1) + (o.Jpeg ? ".jpg" : ".png"));
                    using var fs = File.Create(file);
                    enc.Save(fs);
                    n++;
                }
                return n;
            });
            ShowStatus(L.T("Esportate {0} immagini in \"{1}\"", count, folder));
        }
        catch (Exception ex)
        {
            AppPaths.Log("Esportazione immagini fallita: " + ex);
            _view.ShowError(L.T("Esportazione non riuscita:\n{0}", ex.Message));
        }
        finally
        {
            if (temp != null) TryDeleteTemp(temp);
            ClearBusy();
        }
    }

    /// <summary>Documento per la stampa: con o senza annotazioni. Va chiuso dal chiamante.</summary>
    public async Task<(IPdfRenderDocument Doc, string? Temp)?> OpenForPrintAsync(bool withAnnotations)
    {
        if (Session == null) return null;
        var pwd = Session.Password;
        string? temp = null;
        var source = Session.WorkingPath;
        if (withAnnotations)
        {
            temp = await SaveFullCopyAsync();
            source = temp!;
        }
        var doc = await Task.Run(() => _renderer.Open(File.ReadAllBytes(source), pwd));
        return (doc, temp);
    }

    internal static void DeleteTemp(string? path)
    {
        if (path != null) TryDeleteTemp(path);
    }
}

/// <summary>Opzioni di esportazione delle pagine come immagini.</summary>
public sealed record ExportImagesOptions(IReadOnlyList<int> Pages, int Dpi, bool Jpeg);
