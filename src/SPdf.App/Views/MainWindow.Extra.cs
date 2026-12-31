using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using SPdf.App.Services;
using SPdf.Core;

namespace SPdf.App.Views;

/// <summary>Presentazione, confronto tra PDF, pagina da fotocamera.</summary>
public partial class MainWindow
{
    public async void StartPresentation()
    {
        if (!_vm.HasDocument) return;
        _vm.SetBusyPublic(L.T("Preparazione della presentazione…"));
        (SPdf.Core.IPdfRenderDocument Doc, string? Temp)? opened;
        try
        {
            opened = await _vm.OpenForPrintAsync(withAnnotations: true);
        }
        finally
        {
            _vm.ClearBusyPublic();
        }
        if (opened == null) return;
        var w = new PresentationWindow(opened.Value.Doc, _vm.CurrentPageIndex) { Owner = this };
        w.Closed += (_, _) =>
        {
            var page = w.CurrentPage;
            opened.Value.Doc.Dispose();
            ViewModels.MainViewModel.DeleteTemp(opened.Value.Temp);
            _vm.GoToPageCommand.Execute(page);
        };
        w.Show();
    }

    public async Task CompareAsync()
    {
        if (!_vm.HasDocument) return;
        var dlg = new OpenFileDialog { Title = L.T("PDF da confrontare con questo"), Filter = L.T("Documenti PDF") + " (*.pdf)|*.pdf" };
        if (dlg.ShowDialog(this) != true) return;
        var summary = await _vm.CompareWithAsync(dlg.FileName);
        if (summary == null) return;
        if (MessageBox.Show(this, summary + L.T("\n\nAprire l'altro documento affiancato?"), L.T("Confronto"), MessageBoxButton.YesNo,
                MessageBoxImage.Information) == MessageBoxResult.Yes)
        {
            var other = TabManager.WithFile(dlg.FileName);
            if (other == null)
            {
                other = new MainWindow(_vm.Settings, dlg.FileName);
                TabManager.Register(other);
            }
            TabManager.ShowSideBySide(this, other);
        }
    }

    /// <summary>Foto con l'app Fotocamera di Windows (o una foto esistente) → pagina raddrizzata dopo quella corrente.</summary>
    public async Task AddCameraPageAsync()
    {
        if (!_vm.HasDocument || _vm.IsReadOnly) return;
        var started = DateTime.Now.AddSeconds(-5);
        var cameraOpened = true;
        try { Process.Start(new ProcessStartInfo("microsoft.windows.camera:") { UseShellExecute = true }); }
        catch { cameraOpened = false; }

        var f = new FormWindow(this, L.T("Pagina da fotocamera"),
            cameraOpened
                ? L.T("Inquadra il foglio con l'app Fotocamera, scatta, poi torna qui e premi Continua.")
                : L.T("L'app Fotocamera non si è aperta: scegli una foto già salvata."),
            L.T("Continua"));
        f.Hint(L.T("Consiglio: foglio su un piano scuro, buona luce, senza ombre."));
        if (!f.Ask()) return;

        var photo = cameraOpened ? NewestPhoto(started) : null;
        if (photo == null)
        {
            var pick = new OpenFileDialog
            {
                Title = L.T("Scegli la foto del documento"),
                Filter = L.T("Immagini") + " (*.jpg;*.jpeg;*.png;*.bmp;*.tif)|*.jpg;*.jpeg;*.png;*.bmp;*.tif",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            };
            if (pick.ShowDialog(this) != true) return;
            photo = pick.FileName;
        }

        BitmapSource? image;
        try { image = LoadOriented(photo); }
        catch (Exception ex)
        {
            ShowError(L.T("Impossibile leggere la foto:\n") + ex.Message);
            return;
        }
        var scan = new ScanWindow(this, image);
        if (scan.ShowDialog() != true || scan.ResultPath == null) return;
        await _vm.InsertImagePageAsync(scan.ResultPath);
    }

    /// <summary>Foto più recente scattata dopo l'apertura della fotocamera (rullino locale o OneDrive).</summary>
    private static string? NewestPhoto(DateTime after)
    {
        var pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var dirs = new[]
        {
            Path.Combine(pictures, "Camera Roll"), Path.Combine(pictures, "Rullino"),
            Path.Combine(home, "OneDrive", "Pictures", "Camera Roll"), Path.Combine(home, "OneDrive", "Immagini", "Rullino"),
            Path.Combine(home, "OneDrive", "Pictures", "Rullino"), Path.Combine(home, "OneDrive", "Immagini", "Camera Roll"),
        };
        return dirs.Where(Directory.Exists)
            .SelectMany(d => Directory.EnumerateFiles(d, "*.*", SearchOption.TopDirectoryOnly))
            .Where(p => p.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase)
                        || p.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            .Select(p => new FileInfo(p))
            .Where(fi => fi.CreationTime >= after || fi.LastWriteTime >= after)
            .OrderByDescending(fi => fi.LastWriteTime)
            .Select(fi => fi.FullName)
            .FirstOrDefault();
    }

    /// <summary>Carica la foto applicando l'orientamento EXIF (foto scattate col tablet ruotato).</summary>
    private static BitmapSource LoadOriented(string path)
    {
        using var fs = File.OpenRead(path);
        var decoder = BitmapDecoder.Create(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        BitmapSource frame = decoder.Frames[0];
        var angle = 0;
        try
        {
            if (frame.Metadata is BitmapMetadata meta && meta.GetQuery("System.Photo.Orientation") is ushort o)
                angle = o switch { 3 => 180, 6 => 90, 8 => 270, _ => 0 };
        }
        catch { /* senza metadati */ }
        if (angle != 0) frame = new TransformedBitmap(frame, new System.Windows.Media.RotateTransform(angle));
        // dimensioni ragionevoli per l'elaborazione
        var longest = Math.Max(frame.PixelWidth, frame.PixelHeight);
        if (longest > 3200)
        {
            var k = 3200.0 / longest;
            frame = new TransformedBitmap(frame, new System.Windows.Media.ScaleTransform(k, k));
        }
        frame.Freeze();
        return frame;
    }
}
