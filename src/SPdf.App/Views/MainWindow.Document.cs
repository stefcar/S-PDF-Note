using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using SPdf.App.ViewModels;
using SPdf.Core;
using SPdf.Core.Documents;

namespace SPdf.App.Views;

/// <summary>Finestre degli strumenti sul documento: testo, intestazioni, esportazioni, protezione, stampa.</summary>
public partial class MainWindow
{
    public string? AskText(string title, string subtitle, string initial)
    {
        var f = new FormWindow(this, title, subtitle);
        var box = f.Text(L.T("Testo"), initial);
        f.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        return f.Ask() ? box.Text : null;
    }

    public string? AskAnyFile(string title)
    {
        var dlg = new OpenFileDialog { Title = title, Filter = L.T("Tutti i file") + " (*.*)|*.*", CheckFileExists = true };
        return dlg.ShowDialog(this) == true ? dlg.FileName : null;
    }

    public string? AskSaveAny(string title, string suggestedName)
    {
        var ext = Path.GetExtension(suggestedName);
        var dlg = new SaveFileDialog
        {
            Title = title, FileName = suggestedName, OverwritePrompt = true,
            Filter = string.IsNullOrEmpty(ext) ? L.T("Tutti i file") + " (*.*)|*.*" : $"File {ext}|*{ext}|" + L.T("Tutti i file") + " (*.*)|*.*",
        };
        return dlg.ShowDialog(this) == true ? dlg.FileName : null;
    }

    public HeaderFooterOptions? AskHeaderFooter(int pageCount, string fileName)
    {
        var f = new FormWindow(this, L.T("Intestazioni, numeri di pagina e filigrana"),
            L.T("Segnaposto: {pagina}, {totale}, {data}, {file}. Il testo viene scritto nelle pagine (si può annullare con Ctrl+Z)."),
            L.T("Applica"), 600);
        var (hl, hc, hr) = f.Row3(L.T("Intestazione (sinistra · centro · destra)"));
        var (fl, fc, fr) = f.Row3(L.T("Piè di pagina (sinistra · centro · destra)"), "", "", L.T("Pagina {pagina} di {totale}"));
        var size = f.Choice(L.T("Dimensione del testo"), 1, "8 pt", "9 pt", "10 pt", "12 pt");
        var wm = f.Text(L.T("Filigrana in diagonale (vuoto = nessuna)"));
        var wmStrength = f.Choice(L.T("Intensità della filigrana"), 1, L.T("Leggera"), L.T("Media"), L.T("Marcata"));
        var from = f.Text(L.T("Dalla pagina"), "1", width: 90);
        var to = f.Text(L.T("Alla pagina (di {0})", pageCount), pageCount.ToString(), width: 90);
        f.Validate(() => int.TryParse(from.Text, out var a) && int.TryParse(to.Text, out var b) && a >= 1 && b >= a && b <= pageCount
            ? null : L.T("Indica un intervallo di pagine tra 1 e {0}.", pageCount));
        if (!f.Ask()) return null;
        return new HeaderFooterOptions
        {
            HeaderLeft = hl.Text, HeaderCenter = hc.Text, HeaderRight = hr.Text,
            FooterLeft = fl.Text, FooterCenter = fc.Text, FooterRight = fr.Text,
            FontSize = new[] { 8.0, 9, 10, 12 }[size.SelectedIndex],
            Watermark = wm.Text.Trim(),
            WatermarkOpacity = new[] { 0.08, 0.15, 0.28 }[wmStrength.SelectedIndex],
            FromPage = int.Parse(from.Text), ToPage = int.Parse(to.Text),
            FileName = fileName,
        };
    }

    public int? AskCompressQuality()
    {
        var f = new FormWindow(this, L.T("Comprimi il PDF"),
            L.T("Crea una copia più leggera: le immagini grandi (catture, foto, scansioni a colori) vengono ridotte e ricompresse. L'originale non cambia."),
            L.T("Continua"));
        var q = f.Choice(L.T("Qualità"), 1, L.T("Alta (riduzione moderata)"), L.T("Media (consigliata)"), L.T("Bassa (file più piccolo)"));
        return f.Ask() ? q.SelectedIndex : null;
    }

    public ProtectionOptions? AskProtection()
    {
        var f = new FormWindow(this, L.T("Proteggi con password"),
            L.T("Crea una copia protetta (cifratura AES a 256 bit). L'originale non cambia."), L.T("Continua"));
        var open = f.Password(L.T("Password per aprire (facoltativa)"));
        var owner = f.Password(L.T("Password per i permessi (obbligatoria)"));
        f.Hint(L.T("Chi conosce la password per i permessi può modificarli o toglierli."));
        var print = f.Check(L.T("Consenti la stampa"), true);
        var copy = f.Check(L.T("Consenti di copiare testo e immagini"), true);
        var annotate = f.Check(L.T("Consenti commenti e compilazione"), true);
        var modify = f.Check(L.T("Consenti modifiche alle pagine"), false);
        f.Validate(() => owner.Password.Length < 4 ? L.T("La password per i permessi deve avere almeno 4 caratteri.")
            : owner.Password == open.Password ? L.T("Le due password devono essere diverse.") : null);
        if (!f.Ask()) return null;
        return new ProtectionOptions
        {
            OpenPassword = open.Password, OwnerPassword = owner.Password,
            AllowPrint = print.IsChecked == true, AllowCopy = copy.IsChecked == true,
            AllowAnnotate = annotate.IsChecked == true, AllowModify = modify.IsChecked == true,
        };
    }

    public ExportImagesOptions? AskExportImages(int pageCount, int currentPage)
    {
        var f = new FormWindow(this, L.T("Esporta come immagini"), L.T("Una immagine per pagina, con appunti e annotazioni."), L.T("Esporta"));
        var which = f.Choice(L.T("Pagine"), 0, L.T("Pagina corrente ({0})", currentPage + 1), L.T("Tutte ({0})", pageCount), L.T("Intervalli…"));
        var ranges = f.Text(L.T("Intervalli (es. 1-3, 5)"), $"1-{pageCount}");
        var format = f.Choice(L.T("Formato"), 0, L.T("PNG (nitido, testo e disegni)"), L.T("JPG (foto, file più piccoli)"));
        var dpi = f.Choice(L.T("Risoluzione"), 1, L.T("96 dpi (schermo)"), L.T("150 dpi (mail, presentazioni)"), L.T("300 dpi (stampa)"));
        f.Validate(() => which.SelectedIndex == 2 && MainViewModel.ParseRanges(ranges.Text, pageCount) == null
            ? L.T("Intervalli non validi: usa numeri da 1 a {0}.", pageCount) : null);
        if (!f.Ask()) return null;
        IReadOnlyList<int> pages = which.SelectedIndex switch
        {
            0 => new[] { currentPage },
            1 => Enumerable.Range(0, pageCount).ToList(),
            _ => MainViewModel.ParseRanges(ranges.Text, pageCount)!.SelectMany(g => g).Distinct().ToList(),
        };
        return new ExportImagesOptions(pages, new[] { 96, 150, 300 }[dpi.SelectedIndex], format.SelectedIndex == 1);
    }

    // ================================================================== stampa

    public async Task PrintAsync()
    {
        if (!_vm.HasDocument) return;
        var count = _vm.PageCount;
        var f = new FormWindow(this, L.T("Stampa"), L.T("Poi scegli la stampante."), L.T("Avanti"));
        var which = f.Choice(L.T("Pagine"), 0, L.T("Tutte ({0})", count), L.T("Pagina corrente ({0})", _vm.CurrentPageIndex + 1), L.T("Intervalli…"));
        var ranges = f.Text(L.T("Intervalli (es. 1-3, 5)"), $"1-{count}");
        var perSheet = f.Choice(L.T("Pagine per foglio"), 0, "1", "2", "4");
        var withAnnots = f.Check(L.T("Stampa appunti e annotazioni"), true);
        f.Validate(() => which.SelectedIndex == 2 && MainViewModel.ParseRanges(ranges.Text, count) == null
            ? L.T("Intervalli non validi: usa numeri da 1 a {0}.", count) : null);
        if (!f.Ask()) return;

        var pages = which.SelectedIndex switch
        {
            0 => Enumerable.Range(0, count).ToList(),
            1 => new List<int> { _vm.CurrentPageIndex },
            _ => MainViewModel.ParseRanges(ranges.Text, count)!.SelectMany(g => g).ToList(),
        };
        var dlg = new PrintDialog { UserPageRangeEnabled = false };
        if (dlg.ShowDialog() != true) return;

        _vm.SetBusyPublic(L.T("Preparazione della stampa…"));
        (IPdfRenderDocument Doc, string? Temp)? opened = null;
        try
        {
            opened = await _vm.OpenForPrintAsync(withAnnots.IsChecked == true);
            if (opened == null) return;
            var area = new Size(dlg.PrintableAreaWidth, dlg.PrintableAreaHeight);
            var paginator = new PdfPaginator(opened.Value.Doc, pages, new[] { 1, 2, 4 }[perSheet.SelectedIndex], area);
            dlg.PrintDocument(paginator, _vm.DocumentName);
            _vm.ShowStatus(L.T("Documento inviato alla stampante"));
        }
        catch (Exception ex)
        {
            ShowError(L.T("Stampa non riuscita:\n") + ex.Message);
        }
        finally
        {
            opened?.Doc.Dispose();
            MainViewModel.DeleteTemp(opened?.Temp);
            _vm.ClearBusyPublic();
        }
    }

    /// <summary>Impaginazione per la stampa: le pagine PDF disegnate alla risoluzione della stampante.</summary>
    private sealed class PdfPaginator : DocumentPaginator
    {
        private readonly IPdfRenderDocument _doc;
        private readonly List<int> _pages;
        private readonly int _perSheet;
        private Size _size;

        public PdfPaginator(IPdfRenderDocument doc, List<int> pages, int perSheet, Size size)
        {
            _doc = doc;
            _pages = pages;
            _perSheet = perSheet;
            _size = size;
        }

        public override bool IsPageCountValid => true;
        public override int PageCount => (_pages.Count + _perSheet - 1) / _perSheet;
        public override Size PageSize { get => _size; set => _size = value; }
        public override IDocumentPaginatorSource? Source => null;

        public override DocumentPage GetPage(int pageNumber)
        {
            var visual = new DrawingVisual();
            var (cols, rows) = _perSheet switch { 2 => (1, 2), 4 => (2, 2), _ => (1, 1) };
            var cellW = _size.Width / cols;
            var cellH = _size.Height / rows;
            using (var dc = visual.RenderOpen())
            {
                for (var k = 0; k < _perSheet; k++)
                {
                    var idx = pageNumber * _perSheet + k;
                    if (idx >= _pages.Count) break;
                    var page = _pages[idx];
                    var (w, h) = _doc.GetPageSize(page);
                    var gap = _perSheet > 1 ? 8.0 : 0;
                    var fit = Math.Min((cellW - 2 * gap) / (w * 96 / 72), (cellH - 2 * gap) / (h * 96 / 72));
                    var dw = w * 96 / 72 * fit;
                    var dh = h * 96 / 72 * fit;
                    // 200 dpi circa sul foglio: buona qualità senza file di stampa enormi
                    var px = Math.Max(1, (int)(dw / 96 * 200));
                    var py = Math.Max(1, (int)(dh / 96 * 200));
                    var r = _doc.RenderPage(page, px, py);
                    var bmp = BitmapSource.Create(r.PixelWidth, r.PixelHeight, 96, 96, PixelFormats.Bgra32, null, r.Pixels, r.Stride);
                    bmp.Freeze();
                    var col = k % cols;
                    var row = k / cols;
                    var x = col * cellW + (cellW - dw) / 2;
                    var y = row * cellH + (cellH - dh) / 2;
                    dc.DrawImage(bmp, new Rect(x, y, dw, dh));
                }
            }
            return new DocumentPage(visual, _size, new Rect(_size), new Rect(_size));
        }
    }

    // ================================================================== pannello laterale

    private void AddBookmark_Click(object sender, RoutedEventArgs e) => _ = _vm.AddBookmarkAsync(null);

    private void OutlineRow_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: OutlineRow row }) _vm.GoToOutline(row);
    }

    private void OutlineRow_Menu(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: OutlineRow row } fe) return;
        var editable = !_vm.IsReadOnly;
        var menu = new ContextMenu { PlacementTarget = fe };
        void Add(string header, Action a, bool enabled = true)
        {
            var i = new MenuItem { Header = header, IsEnabled = enabled };
            i.Click += (_, _) => a();
            menu.Items.Add(i);
        }
        Add(L.T("Vai alla pagina"), () => _vm.GoToOutline(row), row.Item.PageIndex >= 0);
        Add(L.T("Rinomina…"), () => _ = _vm.RenameBookmarkAsync(row), editable);
        Add(L.T("Punta alla pagina corrente ({0})", _vm.CurrentPageIndex + 1), () => _ = _vm.RetargetBookmarkAsync(row), editable);
        Add(L.T("Aggiungi segnalibro dentro questo…"), () => _ = _vm.AddBookmarkAsync(row), editable);
        menu.Items.Add(new Separator());
        Add(L.T("Elimina"), () => _ = _vm.DeleteBookmarkAsync(row), editable);
        menu.IsOpen = true;
        e.Handled = true;
    }

    private void AnnotationRow_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: AnnotationRow row }) _vm.ShowAnnotation(row);
    }

    private void AddAttachment_Click(object sender, RoutedEventArgs e) => _ = _vm.AddAttachmentAsync();

    private void Attachment_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: AttachmentInfo a }) _vm.OpenAttachment(a);
    }

    private void Attachment_Menu(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: AttachmentInfo a } fe) return;
        var menu = new ContextMenu { PlacementTarget = fe };
        var open = new MenuItem { Header = L.T("Apri") };
        open.Click += (_, _) => _vm.OpenAttachment(a);
        var save = new MenuItem { Header = L.T("Salva con nome…") };
        save.Click += (_, _) => _vm.SaveAttachment(a);
        var remove = new MenuItem { Header = L.T("Togli dal PDF"), IsEnabled = !_vm.IsReadOnly };
        remove.Click += (_, _) => _ = _vm.RemoveAttachmentAsync(a);
        menu.Items.Add(open);
        menu.Items.Add(save);
        menu.Items.Add(new Separator());
        menu.Items.Add(remove);
        menu.IsOpen = true;
        e.Handled = true;
    }

    public int SelectInk(int pageIndex, Func<System.Windows.Ink.Stroke, bool> filter)
    {
        if (pageIndex < 0 || pageIndex >= _vm.Pages.Count) return 0;
        var page = _vm.Pages[pageIndex];
        foreach (var v in PageView.Live)
        {
            if (v.Page != page) { if (_vm.Pages.Contains(v.Page!)) v.Ink.Select(new System.Windows.Ink.StrokeCollection()); continue; }
            var strokes = new System.Windows.Ink.StrokeCollection(v.Ink.Strokes.Where(filter));
            v.Ink.Select(strokes);
            return strokes.Count;
        }
        ScrollToPage(pageIndex);
        return 0;
    }

    public (PageViewModel Page, List<System.Windows.Ink.Stroke> Strokes)? SelectedInk()
    {
        foreach (var v in PageView.Live)
        {
            if (v.Page == null || !_vm.Pages.Contains(v.Page)) continue;
            var sel = v.Ink.GetSelectedStrokes();
            if (sel.Count > 0 && v.Page != null) return (v.Page, sel.ToList());
        }
        return null;
    }
}
