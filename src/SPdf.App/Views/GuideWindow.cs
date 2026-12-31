using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using SPdf.Core;

namespace SPdf.App.Views;

/// <summary>Guida di S-PDF Note (F1): argomenti a sinistra, spiegazione a destra. I testi seguono la lingua scelta.</summary>
public sealed class GuideWindow : Window
{
    private static GuideWindow? _open;

    /// <summary>Un argomento: titolo e paragrafi. Un paragrafo che inizia con "• " è una voce d'elenco.</summary>
    private sealed record Topic(string Title, string[] Paragraphs);

    private static Topic[] Topics() => new[]
    {
        new Topic(L.T("Per iniziare"), new[]
        {
            L.T("S-PDF Note apre, annota e modifica i PDF ed è pensato per la penna (Surface Pen e simili), ma funziona anche con mouse, tastiera e dita."),
            L.T("• Apri un PDF con Apri (Ctrl+O), trascinandolo nella finestra o con \"Apri con\" di Windows."),
            L.T("• Crea un quaderno con Nuovo (Ctrl+N): bianco, a righe, a quadretti o a puntini."),
            L.T("• Salva con Ctrl+S. Le annotazioni restano modificabili quando riapri il file con S-PDF Note e sono visibili in tutti i lettori PDF."),
            L.T("Se il programma si chiude in modo imprevisto, al riavvio ti propone le modifiche non salvate."),
        }),
        new Topic(L.T("Penne, evidenziatore e gomma"), new[]
        {
            L.T("Scegli lo strumento nella seconda barra: penna a sfera, stilografica, matita, pennarello, evidenziatore, linea, gomma e lazo."),
            L.T("• Il colore e lo spessore si scelgono accanto agli strumenti; con il clic destro su un colore apri la tavolozza completa e il contagocce."),
            L.T("• Con il tasto laterale della penna, tenuto premuto, tracci una linea dritta (si può cambiare nelle impostazioni)."),
            L.T("• Il retro della Surface Pen cancella."),
            L.T("• Le penne preferite salvano colore, spessore e tipo: un tocco e le ritrovi."),
            L.T("Con \"Solo penna\" attivo le dita scorrono e fanno zoom senza scrivere."),
        }),
        new Topic(L.T("Annotazioni"), new[]
        {
            L.T("Oltre alla scrittura a mano puoi aggiungere oggetti che restano modificabili:"),
            L.T("• Evidenzia, sottolinea o barra il testo del PDF (T)."),
            L.T("• Note adesive (N) e caselle di testo (C)."),
            L.T("• Forme: rettangoli, ellissi, frecce, nuvole (F)."),
            L.T("• Timbri e firma grafica (S); le firme sono protette da una password."),
            L.T("• Misure su disegni in scala: distanze, perimetri e aree (M)."),
            L.T("Con Seleziona (0) sposti, ridimensioni, ruoti e modifichi gli oggetti. Il pannello laterale elenca tutte le annotazioni, con filtri per autore e tipo."),
        }),
        new Topic(L.T("Pagine"), new[]
        {
            L.T("Le miniature a sinistra mostrano tutte le pagine. Con il clic destro (o il pulsante ⋯) trovi rotazione, spostamento, inserimento, estrazione, appiattimento ed eliminazione."),
            L.T("• Seleziona più pagine con Maiusc (intervallo) o Ctrl (una alla volta); Ctrl+A le seleziona tutte."),
            L.T("• Trascina le miniature per spostare le pagine: una linea mostra dove andranno."),
            L.T("• Duplica le pagine dal menu o con Ctrl+D: le copie hanno anche tratti e annotazioni."),
            L.T("• Copia le pagine con Ctrl+C e incollale con Ctrl+V dopo la pagina corrente, anche in un'altra scheda. Puoi anche trascinarle nelle miniature di un'altra scheda."),
            L.T("Ogni operazione sulle pagine si annulla con Ctrl+Z."),
        }),
        new Topic(L.T("Schede e documenti"), new[]
        {
            L.T("Ogni documento si apre in una scheda: Ctrl+T ne apre una nuova, Ctrl+Tab passa alla successiva, Ctrl+W chiude."),
            L.T("Dal menu del documento puoi unire e dividere PDF, crearne uno da immagini o dalla fotocamera, confrontare due documenti, affiancarli e cercare in una cartella."),
        }),
        new Topic(L.T("Cerca e scrittura a mano"), new[]
        {
            L.T("La casella di ricerca trova il testo del PDF e anche le parole scritte a mano (F3 passa al risultato successivo)."),
            L.T("Il lazo seleziona i tratti: dal suo menu puoi convertire la scrittura in testo."),
            L.T("Per le scansioni usa \"Rendi ricercabile il testo delle scansioni (OCR)\"."),
            L.T("Scrittura a mano e OCR usano i pacchetti di lingua di Windows: se mancano, aggiungili da Impostazioni › Ora e lingua › Lingua e area geografica."),
        }),
        new Topic(L.T("Condividere, stampare, proteggere"), new[]
        {
            L.T("• Condividi una pagina, alcune pagine o tutto il documento con Teams, WhatsApp o la posta: le annotazioni vengono appiattite."),
            L.T("• Stampa con Ctrl+P."),
            L.T("• Comprimi crea una copia più leggera; Proteggi aggiunge una password."),
            L.T("• Appiattisci rende le annotazioni parte della pagina, non più modificabili."),
        }),
        new Topic(L.T("File firmati .p7m"), new[]
        {
            L.T("S-PDF Note apre i file firmati digitalmente (.p7m): mostra chi ha firmato e quando, e il PDF contenuto. Puoi salvarne una copia per annotarla."),
            L.T("I PDF con firme digitali si possono annotare, ma modificandone le pagine le firme non risulteranno più valide: il programma lo segnala prima."),
        }),
        new Topic(L.T("Presentazione e laser"), new[]
        {
            L.T("F5 avvia la presentazione a schermo intero. Il puntatore laser (L) evidenzia senza lasciare segni o con una scia che svanisce."),
        }),
        new Topic(L.T("Impostazioni"), new[]
        {
            L.T("Nelle impostazioni (icona a ingranaggio) trovi: autore delle annotazioni, penna e pressione, quaderni, visualizzazione, lingua e tema, salvataggio e recupero, firme, aggiornamenti."),
            L.T("Il nome dell'autore è proposto da Windows al primo avvio; se Windows non lo fornisce si usa \"S-PDF Note\". Puoi cambiarlo quando vuoi."),
            L.T("Con il clic destro sulle barre puoi nascondere i pulsanti che non usi. Se la finestra è stretta, i pulsanti che non entrano sono nel menu »."),
        }),
        new Topic(L.T("Scorciatoie da tastiera"), new[]
        {
            L.T("• Ctrl+O apri, Ctrl+N nuovo, Ctrl+S salva, Ctrl+Maiusc+S salva con nome, Ctrl+P stampa"),
            L.T("• Ctrl+Z annulla, Ctrl+Y ripeti, Ctrl+V incolla, Canc elimina la selezione"),
            L.T("• Ctrl+più / Ctrl+meno zoom, Ctrl+0 100%, Ctrl+1 larghezza pagina, Ctrl+2 pagina intera"),
            L.T("• F3 cerca il successivo, Maiusc+F3 il precedente, F5 presentazione, F1 guida"),
            L.T("• Ctrl+T nuova scheda, Ctrl+Tab scheda successiva, Ctrl+W chiudi"),
            L.T("• Strumenti: 1 mano, 2 sfera, 3 stilografica, 4 matita, 5 pennarello, 6 evidenziatore, 7 linea, 8 gomma, 9 lazo, 0 seleziona"),
            L.T("• T testo, N nota, C casella di testo, F forme, S timbri, M misura, L laser"),
            L.T("• Nelle miniature: Ctrl+A seleziona tutte, Ctrl+C copia, Ctrl+V incolla, Ctrl+D duplica, Esc toglie la selezione"),
        }),
    };

    public static void ShowGuide(Window owner)
    {
        if (_open != null)
        {
            _open.Activate();
            return;
        }
        _open = new GuideWindow(owner);
        _open.Closed += (_, _) => _open = null;
        _open.Show();
    }

    private readonly StackPanel _content = new() { Margin = new Thickness(28, 22, 28, 28), MaxWidth = 720, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly ScrollViewer _scroll;

    private GuideWindow(Window owner)
    {
        Owner = owner;
        Title = L.T("Guida di S-PDF Note");
        Width = 920;
        Height = 640;
        MinWidth = 560;
        MinHeight = 380;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = (Brush)FindResource("SurfaceBrush");
        FontFamily = (FontFamily)FindResource("UiFont");
        ShowInTaskbar = false;

        var topics = Topics();
        var nav = new ListBox
        {
            BorderThickness = new Thickness(0), Background = (Brush)FindResource("HoverBrush"),
            Padding = new Thickness(8), Width = 250,
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(nav, ScrollBarVisibility.Disabled);
        foreach (var t in topics)
            nav.Items.Add(new ListBoxItem
            {
                Content = new TextBlock { Text = t.Title, TextWrapping = TextWrapping.Wrap, FontSize = 14 },
                Padding = new Thickness(10, 8, 10, 8), Tag = t,
            });
        nav.SelectionChanged += (_, _) => { if (nav.SelectedItem is ListBoxItem { Tag: Topic t }) Show(t); };

        _scroll = new ScrollViewer { Content = _content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var root = new DockPanel();
        DockPanel.SetDock(nav, Dock.Left);
        root.Children.Add(nav);
        root.Children.Add(_scroll);
        Content = root;
        nav.SelectedIndex = 0;
        KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) Close(); };
    }

    private void Show(Topic t)
    {
        _content.Children.Clear();
        var ink = (Brush)FindResource("InkTextBrush");
        _content.Children.Add(new TextBlock
        {
            Text = t.Title, FontSize = 24, FontWeight = FontWeights.SemiBold, Foreground = ink,
            FontFamily = (FontFamily)FindResource("DisplayFont"), Margin = new Thickness(0, 0, 0, 12), TextWrapping = TextWrapping.Wrap,
        });
        foreach (var p in t.Paragraphs)
        {
            var bullet = p.StartsWith("• ");
            var tb = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap, FontSize = 14.5, LineHeight = 22, Foreground = ink,
                Margin = bullet ? new Thickness(14, 2, 0, 4) : new Thickness(0, 4, 0, 8),
            };
            if (bullet)
            {
                tb.Inlines.Add(new Run("•  ") { Foreground = (Brush)FindResource("BrandBrush"), FontWeight = FontWeights.Bold });
                tb.Inlines.Add(new Run(p[2..]));
            }
            else tb.Text = p;
            _content.Children.Add(tb);
        }
        _scroll.ScrollToTop();
    }
}
