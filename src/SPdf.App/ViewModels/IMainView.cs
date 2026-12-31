using System.Windows;
using SPdf.Core;
using SPdf.Core.Annotations;
using SPdf.Core.Documents;
using SPdf.Core.Settings;

namespace SPdf.App.ViewModels;

/// <summary>Operazioni che il ViewModel chiede alla finestra (dialoghi e scorrimento).</summary>
public interface IMainView
{
    string? AskOpenFile();

    /// <summary>Uno o più PDF da aprire (ognuno nella sua scheda).</summary>
    string[]? AskOpenFiles();

    /// <summary>Apri un blocco appunti, partendo dalla cartella indicata.</summary>
    string? AskOpenNotebook(string folder);
    string? AskSaveFile(string suggestedName);
    NewDocumentOptions? AskNewDocument(NewDocumentOptions defaults);
    string? AskPassword(string fileName, bool wrongPassword);
    MessageBoxResult Ask(string message, MessageBoxButton buttons, MessageBoxImage icon = MessageBoxImage.Question);
    void ShowError(string message);
    void ShowInfo(string message);

    /// <summary>Larghezza utile dell'area pagine, in DIP.</summary>
    double ViewportWidth { get; }

    /// <summary>Altezza utile dell'area pagine, in DIP.</summary>
    double ViewportHeight { get; }

    /// <summary>Scala DPI del monitor (1,0 = 96 dpi).</summary>
    double DpiScale { get; }

    void ScrollToPage(int pageIndex);
    void BringIntoView(int pageIndex, PageRect rect);

    /// <summary>Applica colore/spessore ai tratti selezionati col lazo. Restituisce true se c'era una selezione.</summary>
    bool ApplyToSelection(uint? color, double? width);

    /// <summary>Seleziona col lazo i tratti della pagina che soddisfano il filtro; restituisce quanti.</summary>
    int SelectInk(int pageIndex, Func<System.Windows.Ink.Stroke, bool> filter);

    /// <summary>Selettore di colore libero; null se annullato.</summary>
    uint? PickColor(uint initial, IReadOnlyList<uint> recent, string title);

    /// <summary>Contagocce: al prossimo tocco sullo schermo chiama onPicked con il colore.</summary>
    void StartEyedropper(Action<uint> onPicked);

    /// <summary>Elimina i tratti selezionati col lazo.</summary>
    bool DeleteSelection();

    /// <summary>Annulla una selezione del lazo in corso.</summary>
    void ClearSelection();

    /// <summary>Testo di una nota; null se annullato.</summary>
    string? AskNoteText(string initial);

    /// <summary>Modifica testo, dimensione e grassetto di una casella. false se annullato.</summary>
    bool EditTextBox(TextBoxAnnotation box);

    StampTemplate? AskTextStamp();
    string? AskImageFile();

    /// <summary>Password per una nuova libreria firme (con conferma).</summary>
    string? AskNewSignaturePassword();

    string? AskSignaturePassword(bool wrongPassword);
    SavedSignature? AskNewSignature();

    void SetClipboardText(string text);

    /// <summary>Mette negli appunti un testo e, se presente, un'immagine (per gli altri programmi).</summary>
    void SetClipboard(string text, System.Windows.Media.Imaging.BitmapSource? image);

    /// <summary>Centro della parte visibile della pagina, in punti; null se la pagina non è a schermo.</summary>
    Point? VisibleCenter(int pageIndex);

    /// <summary>Copia o taglia i tratti selezionati col lazo. false se non c'è selezione.</summary>
    bool CopyInkSelection(bool cut);

    /// <summary>Incolla i tratti degli appunti nella pagina, centrati nel punto.</summary>
    bool PasteInk(int pageIndex, Point center);

    /// <summary>Rimozione dello sfondo: nuova immagine PNG in Base64, null se annullato.</summary>
    string? AskBackgroundRemoval(string imageBase64);

    /// <summary>Come dividere il documento: gruppi di pagine (indici da 0), uno per file. null se annullato.</summary>
    List<List<int>>? AskSplit(int pageCount);

    string? AskFolder(string title);

    /// <summary>Immagini per un nuovo PDF (nell'ordine scelto). null se annullato.</summary>
    string[]? AskImageFiles();

    /// <summary>Dettagli di un file firmato .p7m: firmatari, apertura e salvataggio del contenuto.</summary>
    void ShowP7m(SPdf.Core.Documents.P7mContent content, bool alreadyOpen);

    string? AskText(string title, string subtitle, string initial);

    /// <summary>Qualsiasi file da aprire (allegati).</summary>
    string? AskAnyFile(string title);

    /// <summary>Percorso per salvare un file di qualsiasi tipo.</summary>
    string? AskSaveAny(string title, string suggestedName);

    SPdf.Core.Documents.HeaderFooterOptions? AskHeaderFooter(int pageCount, string fileName);

    /// <summary>Qualità della compressione: 0 alta, 1 media, 2 bassa (file più piccolo). null se annullato.</summary>
    int? AskCompressQuality();

    SPdf.Core.Documents.ProtectionOptions? AskProtection();

    ExportImagesOptions? AskExportImages(int pageCount, int currentPage);

    /// <summary>Tratti selezionati col lazo e la loro pagina (null se non c'è selezione).</summary>
    (PageViewModel Page, List<System.Windows.Ink.Stroke> Strokes)? SelectedInk();
}
