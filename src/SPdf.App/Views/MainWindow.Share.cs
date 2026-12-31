using System.Collections.ObjectModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;
using SPdf.App.ViewModels;
using SPdf.Core.Settings;
using WinDT = global::Windows.ApplicationModel.DataTransfer;
using WinStorage = global::Windows.Storage;
using SPdf.Core;

namespace SPdf.App.Views;

/// <summary>Condividi (Teams, WhatsApp, Outlook, appunti), unisci PDF, cerca in una cartella.</summary>
public partial class MainWindow
{
    [ComImport]
    [Guid("3A3DCD6C-3EAB-43DC-BCDE-45671CE800C8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDataTransferManagerInterop
    {
        IntPtr GetForWindow([In] IntPtr appWindow, [In] ref Guid riid);
        void ShowShareUIForWindow(IntPtr appWindow);
    }

    // ================================================================== condividi

    private void Share_Click(object sender, RoutedEventArgs e) => _ = ShareAsync();

    private void ExportMeasures_Click(object sender, RoutedEventArgs e) => _vm.ExportMeasures();

    public static string FormatRanges(IEnumerable<int> indexes) => MainViewModel.FormatRanges(indexes);

    /// <summary>Condivide subito le pagine indicate, appiattite (dal menu delle miniature).</summary>
    public async Task SharePagesAsync(IReadOnlyList<int> pages, int how)
    {
        if (!_vm.HasDocument || pages.Count == 0) return;
        var baseName = Path.GetFileNameWithoutExtension(_vm.DocumentName);
        var name = pages.Count == _vm.PageCount ? baseName
            : pages.Count == 1 ? L.T("{0} - pagina {1}", baseName, pages[0] + 1)
            : L.T("{0} - pagine {1}", baseName, FormatRanges(pages));
        var file = await _vm.PrepareShareFileAsync(pages.OrderBy(i => i).ToList(), 1, name);
        if (file == null) return;
        await SendSharedFileAsync(file, how);
    }

    public Task ShareAsync() => ShareAsync(null);

    public async Task ShareAsync(IReadOnlyList<int>? preset)
    {
        if (!_vm.HasDocument) return;
        var count = _vm.PageCount;
        var current = _vm.CurrentPageIndex;
        var baseName = Path.GetFileNameWithoutExtension(_vm.DocumentName);

        var f = new FormWindow(this, L.T("Condividi"), L.T("Invia il documento o solo alcune pagine con Teams, WhatsApp, posta o altre app."), L.T("Condividi"), 560);
        var which = f.Choice(L.T("Pagine"), preset is { Count: > 0 } ? 2 : 0, L.T("Tutto il documento ({0} pagine)", count), L.T("Solo la pagina corrente ({0})", current + 1), L.T("Pagine scelte…"));
        var ranges = f.Text(L.T("Pagine scelte (es. 1-3, 5)"), preset is { Count: > 0 } ? FormatRanges(preset) : $"{current + 1}");
        var mode = f.Choice(L.T("Come"), 1, L.T("PDF con appunti modificabili"), L.T("PDF appiattito (appunti fissi, consigliato per chi riceve)"), L.T("PDF compresso (più leggero)"));
        var how = f.Choice(L.T("Invia con"), 0,
            L.T("Condivisione di Windows (Teams, WhatsApp, posta, dispositivi vicini…)"),
            L.T("Outlook (nuovo messaggio con allegato)"),
            L.T("Copia il file: poi incollalo (Ctrl+V) in una chat di Teams o WhatsApp"),
            L.T("Salva in una cartella"));
        var name = f.Text(L.T("Nome del file"), preset is { Count: > 0 } ? L.T("{0} - pagine {1}", baseName, FormatRanges(preset)) : baseName);
        f.Validate(() => which.SelectedIndex == 2 && MainViewModel.ParseRanges(ranges.Text, count) == null
            ? L.T("Pagine non valide: usa numeri da 1 a {0}.", count) : string.IsNullOrWhiteSpace(name.Text) ? L.T("Indica il nome del file.") : null);
        // il nome suggerisce le pagine scelte
        which.SelectionChanged += (_, _) =>
        {
            name.Text = which.SelectedIndex switch
            {
                1 => L.T("{0} - pagina {1}", baseName, current + 1),
                2 => L.T("{0} - pagine {1}", baseName, ranges.Text.Trim()),
                _ => baseName,
            };
        };
        if (!f.Ask()) return;

        IReadOnlyList<int> pages = which.SelectedIndex switch
        {
            1 => new[] { current },
            2 => MainViewModel.ParseRanges(ranges.Text, count)!.SelectMany(g => g).Distinct().ToList(),
            _ => Enumerable.Range(0, count).ToList(),
        };
        var file = await _vm.PrepareShareFileAsync(pages, mode.SelectedIndex, name.Text.Trim());
        if (file == null) return;
        await SendSharedFileAsync(file, how.SelectedIndex);
    }

    /// <summary>0 condivisione di Windows, 1 Outlook, 2 copia il file, 3 salva in una cartella.</summary>
    private async Task SendSharedFileAsync(string file, int how)
    {
        switch (how)
        {
            case 0:
                await ShowShareSheetAsync(file);
                break;
            case 1:
                SendWithOutlook(file);
                break;
            case 2:
                var list = new System.Collections.Specialized.StringCollection { file };
                Clipboard.SetFileDropList(list);
                _vm.ShowStatus(L.T("File copiato: incollalo (Ctrl+V) nella chat di Teams o WhatsApp o in una mail"));
                break;
            default:
                var dlg = new SaveFileDialog { Title = L.T("Salva"), FileName = Path.GetFileName(file), Filter = L.T("Documento PDF") + " (*.pdf)|*.pdf" };
                if (dlg.ShowDialog(this) == true)
                {
                    File.Copy(file, dlg.FileName, true);
                    _vm.ShowStatus(L.T("Salvato \"{0}\"", Path.GetFileName(dlg.FileName)));
                }
                break;
        }
    }

    /// <summary>Pannello "Condividi" di Windows (Teams, WhatsApp, posta, Nearby Share… se installati).</summary>
    private async Task ShowShareSheetAsync(string file)
    {
        try
        {
            var storage = await WinStorage.StorageFile.GetFileFromPathAsync(file);
            var hwnd = new WindowInteropHelper(this).Handle;
            var interop = WinDT.DataTransferManager.As<IDataTransferManagerInterop>();
            var iid = new Guid("a5caee9b-8708-49d1-8d36-67d25a8da00c"); // IDataTransferManager
            var dtm = WinRT.MarshalInterface<WinDT.DataTransferManager>.FromAbi(interop.GetForWindow(hwnd, ref iid));
            void OnRequested(WinDT.DataTransferManager s, WinDT.DataRequestedEventArgs e)
            {
                e.Request.Data.Properties.Title = Path.GetFileName(file);
                e.Request.Data.Properties.Description = L.T("Inviato con S-PDF Note");
                e.Request.Data.SetStorageItems(new[] { (WinStorage.IStorageItem)storage });
                dtm.DataRequested -= OnRequested;
            }
            dtm.DataRequested += OnRequested;
            interop.ShowShareUIForWindow(hwnd);
        }
        catch (Exception ex)
        {
            AppPaths.Log("Condivisione di Windows non riuscita: " + ex);
            var list = new System.Collections.Specialized.StringCollection { file };
            Clipboard.SetFileDropList(list);
            ShowInfo(L.T("La condivisione di Windows non è disponibile. Ho copiato il file: incollalo (Ctrl+V) in Teams, WhatsApp o in una mail."));
        }
    }

    /// <summary>Nuovo messaggio di Outlook (classico) con l'allegato; se Outlook non c'è, copia il file.</summary>
    private void SendWithOutlook(string file)
    {
        try
        {
            var type = Type.GetTypeFromProgID("Outlook.Application") ?? throw new InvalidOperationException(L.T("Outlook non installato"));
            dynamic outlook = Activator.CreateInstance(type)!;
            dynamic mail = outlook.CreateItem(0);
            mail.Subject = Path.GetFileNameWithoutExtension(file);
            mail.Attachments.Add(file);
            mail.Display(false);
        }
        catch (Exception ex)
        {
            AppPaths.Log("Outlook non disponibile: " + ex.Message);
            var list = new System.Collections.Specialized.StringCollection { file };
            Clipboard.SetFileDropList(list);
            ShowInfo(L.T("Outlook (classico) non è disponibile su questo PC. Ho copiato il file: incollalo (Ctrl+V) come allegato nella mail."));
        }
    }

    // ================================================================== unisci PDF

    public async Task MergeDialogAsync()
    {
        var files = new ObservableCollection<string>();
        if (_vm.Session?.OriginalPath is { } open) files.Add(open);

        var f = new FormWindow(this, L.T("Unisci PDF"), L.T("Scegli i file e mettili nell'ordine giusto: il risultato si apre in una nuova scheda."), L.T("Unisci"), 600);
        var list = new ListBox { Height = 260, ItemsSource = files, Margin = new Thickness(0, 10, 0, 0), FontSize = 13 };
        list.ItemTemplate = new DataTemplate
        {
            VisualTree = MakeFileRow(),
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        Button B(string text, Action a)
        {
            var b = new Button { Content = text, Style = (Style)FindResource("SecondaryButton"), Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(12, 6, 12, 6) };
            b.Click += (_, _) => a();
            buttons.Children.Add(b);
            return b;
        }
        B(L.T("Aggiungi…"), () =>
        {
            var dlg = new OpenFileDialog { Title = L.T("PDF da unire"), Filter = L.T("Documenti PDF") + " (*.pdf)|*.pdf", Multiselect = true };
            if (dlg.ShowDialog(f) == true) foreach (var p in dlg.FileNames) files.Add(p);
        });
        B(L.T("Su"), () =>
        {
            var i = list.SelectedIndex;
            if (i > 0) { files.Move(i, i - 1); list.SelectedIndex = i - 1; }
        });
        B(L.T("Giù"), () =>
        {
            var i = list.SelectedIndex;
            if (i >= 0 && i < files.Count - 1) { files.Move(i, i + 1); list.SelectedIndex = i + 1; }
        });
        B(L.T("Togli"), () =>
        {
            if (list.SelectedIndex >= 0) files.RemoveAt(list.SelectedIndex);
        });
        f.Add(list);
        f.Add(buttons);
        f.Validate(() => files.Count < 2 ? L.T("Servono almeno due file.") : null);
        if (!f.Ask()) return;
        await _vm.MergeAsync(files.ToList());
    }

    private static FrameworkElementFactory MakeFileRow()
    {
        var panel = new FrameworkElementFactory(typeof(StackPanel));
        panel.SetValue(MarginProperty, new Thickness(4, 4, 4, 4));
        var name = new FrameworkElementFactory(typeof(TextBlock));
        name.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding { Converter = new FileNameOnly() });
        name.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        var dir = new FrameworkElementFactory(typeof(TextBlock));
        dir.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding());
        dir.SetValue(TextBlock.FontSizeProperty, 11.0);
        dir.SetValue(TextBlock.ForegroundProperty, Brushes.Gray);
        panel.AppendChild(name);
        panel.AppendChild(dir);
        return panel;
    }

    private sealed class FileNameOnly : System.Windows.Data.IValueConverter
    {
        public object Convert(object value, Type t, object p, System.Globalization.CultureInfo c) => Path.GetFileName(value as string ?? "");
        public object ConvertBack(object value, Type t, object p, System.Globalization.CultureInfo c) => throw new NotSupportedException();
    }

    // ================================================================== cerca in una cartella

    public async Task SearchFolderDialogAsync()
    {
        var f = new FormWindow(this, L.T("Cerca in una cartella"),
            L.T("Cerca nel testo di tutti i PDF della cartella (e sottocartelle), nei commenti e nella scrittura a mano dei blocchi appunti salvati."), L.T("Cerca"));
        var folder = f.Text(L.T("Cartella"), _vm.NotebookFolderPath);
        var choose = new Button { Content = L.T("Scegli cartella…"), Style = (Style)FindResource("SecondaryButton"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
        choose.Click += (_, _) =>
        {
            var dlg = new OpenFolderDialog { Title = L.T("Cartella in cui cercare") };
            if (Directory.Exists(folder.Text)) dlg.InitialDirectory = folder.Text;
            if (dlg.ShowDialog(f) == true) folder.Text = dlg.FolderName;
        };
        f.Add(choose);
        var query = f.Text(L.T("Testo da cercare"), _vm.SearchText ?? "");
        f.Validate(() => !Directory.Exists(folder.Text) ? L.T("La cartella non esiste.") : query.Text.Trim().Length < 2 ? L.T("Scrivi almeno due caratteri.") : null);
        f.Loaded += (_, _) => query.Focus();
        if (!f.Ask()) return;

        var results = new ObservableCollection<FolderHit>();
        var win = new Window
        {
            Owner = this, Title = L.T("Risultati per \"{0}\"", query.Text.Trim()), Width = 640, Height = 600,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Brushes.White,
            FontFamily = (FontFamily)FindResource("UiFont"),
        };
        var status = new TextBlock { Margin = new Thickness(16, 12, 16, 8), Foreground = (Brush)FindResource("MutedBrush"), TextTrimming = TextTrimming.CharacterEllipsis };
        var lb = new ListBox { ItemsSource = results, BorderThickness = new Thickness(0), Margin = new Thickness(8, 0, 8, 8) };
        var row = new FrameworkElementFactory(typeof(StackPanel));
        row.SetValue(MarginProperty, new Thickness(6, 6, 6, 6));
        var t1 = new FrameworkElementFactory(typeof(TextBlock));
        t1.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(FolderHit.FileName)));
        t1.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        var t2 = new FrameworkElementFactory(typeof(TextBlock));
        t2.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(FolderHit.Snippet)));
        t2.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
        var t3 = new FrameworkElementFactory(typeof(TextBlock));
        t3.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(FolderHit.Info)));
        t3.SetValue(TextBlock.FontSizeProperty, 11.0);
        t3.SetValue(TextBlock.ForegroundProperty, Brushes.Gray);
        row.AppendChild(t1);
        row.AppendChild(t2);
        row.AppendChild(t3);
        lb.ItemTemplate = new DataTemplate { VisualTree = row };
        var dock = new DockPanel();
        DockPanel.SetDock(status, Dock.Top);
        dock.Children.Add(status);
        dock.Children.Add(lb);
        win.Content = dock;
        var cts = new CancellationTokenSource();
        win.Closed += (_, _) => cts.Cancel();
        lb.MouseDoubleClick += async (_, _) =>
        {
            if (lb.SelectedItem is not FolderHit h) return;
            await _vm.OpenFromUserAsync(h.Path);
            // la scheda attiva (questa o una nuova) va alla pagina trovata
            var target = TabManager.WithFile(h.Path);
            target?.GoToPageAfterLoad(h.Page);
        };
        win.Show();
        try
        {
            var progress = new Progress<string>(s => status.Text = L.T("Ricerca in corso… ") + s);
            var hits = await _vm.SearchFolderAsync(folder.Text, query.Text.Trim(), progress, cts.Token);
            foreach (var h in hits) results.Add(h);
            status.Text = hits.Count == 0 ? L.T("Nessun risultato.") : L.T("{0} risultati. Doppio clic per aprire il documento alla pagina trovata.", hits.Count);
        }
        catch (OperationCanceledException)
        {
            // finestra chiusa
        }
    }

    /// <summary>Va alla pagina appena il documento è pronto.</summary>
    public void GoToPageAfterLoad(int page) =>
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, () => _vm.GoToPageCommand.Execute(page));
}
