using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Microsoft.Win32;
using SPdf.App.Services;
using SPdf.App.ViewModels;
using SPdf.Core.Annotations;
using SPdf.Core.Documents;
using SPdf.Core;
using SPdf.Core.Settings;

namespace SPdf.App.Views;

/// <summary>Impostazioni di S-PDF, divise per categoria. Le modifiche valgono solo con "Salva".</summary>
public partial class SettingsWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly AppSettings _s;
    private string _folder;
    private bool _initialsEdited;

    private static readonly string[] DateFormats =
    {
        "dd/MM/yyyy HH:mm", "dd/MM/yyyy", "d MMMM yyyy, HH:mm", "d MMMM yyyy", "yyyy-MM-dd HH:mm", "dd.MM.yy HH:mm",
    };

    public SettingsWindow(MainViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        _s = vm.Settings;
        _folder = _s.NotebookFolder;

        // profilo
        AuthorBox.Text = _s.AuthorName;
        InitialsBox.Text = _s.AuthorInitials;
        _initialsEdited = !string.IsNullOrEmpty(_s.AuthorInitials) && _s.AuthorInitials != UserIdentity.InitialsOf(_s.AuthorName);
        InitialsBox.TextChanged += (_, _) => _initialsEdited = InitialsBox.IsKeyboardFocused || _initialsEdited;
        foreach (var f in DateFormats.Union(new[] { _s.DateFormat }))
            DateFormatBox.Items.Add(new ComboBoxItem { Content = StampTemplate.Format(DateTime.Now, f), Tag = f });
        Select(DateFormatBox, _s.DateFormat);

        // penna
        PenOnlyBox.IsChecked = _s.PenOnly;
        // curva: esponente 0.4…2.5 ↔ cursore −1…+1 (scala logaritmica)
        PressureSlider.Value = Math.Clamp(Math.Log(Math.Clamp(_s.PressureCurve, 0.3, 3.0), 2.5), -1, 1);
        Fill(BarrelBox, (BarrelAction.StraightLine, L.T("Linea dritta (tieni premuto mentre tracci)")),
            (BarrelAction.Eraser, L.T("Gomma")), (BarrelAction.None, L.T("Nessuna funzione")));
        Select(BarrelBox, _s.BarrelAction);
        EraserEndBox.IsChecked = _s.EraserEnd;
        Fill(SmoothingBox, (0, L.T("Nessuna")), (1, L.T("Leggera")), (2, L.T("Forte")));
        Select(SmoothingBox, Math.Clamp(_s.Smoothing, 0, 2));
        Fill(PointerBox, (0, L.T("Standard di Windows (puntino)")), (1, L.T("Piccolo")), (2, L.T("Medio")), (3, L.T("Grande")), (4, L.T("Molto grande")));
        Select(PointerBox, Math.Clamp(_s.PointerSize, 0, 4));

        // quaderni
        var nd = _s.LastNewDocument;
        Fill(TemplateBox, (PaperTemplate.Blank, L.T("Bianco")), (PaperTemplate.Lines, L.T("A righe")),
            (PaperTemplate.Grid, L.T("A quadretti")), (PaperTemplate.Dots, L.T("A puntini")));
        Select(TemplateBox, nd.Template);
        Fill(FormatBox, (PaperFormat.A4, "A4"), (PaperFormat.A3, "A3"));
        Select(FormatBox, nd.Format);
        Fill(OrientationBox, (PaperOrientation.Portrait, L.T("Verticale")), (PaperOrientation.Landscape, L.T("Orizzontale")));
        Select(OrientationBox, nd.Orientation);
        AutoPageBox.IsChecked = _s.AutoAddPage;

        // visualizzazione
        Fill(ZoomBox, (InitialZoom.FitWidth, L.T("Larghezza pagina")), (InitialZoom.FitPage, L.T("Pagina intera")), (InitialZoom.Actual, "100%"));
        Select(ZoomBox, _s.InitialZoom);
        LanguageBox.Items.Add(new ComboBoxItem { Content = L.T("Come Windows"), Tag = "auto" });
        foreach (var (code, name) in L.Available) LanguageBox.Items.Add(new ComboBoxItem { Content = name, Tag = code });
        Select(LanguageBox, L.Exists(_s.Language) ? _s.Language : "auto");
        LanguageBox.SelectionChanged += (_, _) => ShowLanguagePackHint();
        ShowLanguagePackHint();
        Fill(ThemeBox, (AppTheme.Light, L.T("Chiaro")), (AppTheme.Dark, L.T("Scuro")), (AppTheme.System, L.T("Come Windows")));
        Select(ThemeBox, _s.Theme);
        ThumbsBox.IsChecked = _s.ShowThumbnails;
        ReopenBox.IsChecked = _s.ReopenLastDocument;
        Fill(RecentBox, (5, "5"), (8, "8"), (12, "12"), (20, "20"), (30, "30"));
        Select(RecentBox, new[] { 5, 8, 12, 20, 30 }.OrderBy(v => Math.Abs(v - _s.RecentCount)).First());

        // salvataggio
        Fill(RecoveryBox, (30, L.T("Ogni 30 secondi")), (60, L.T("Ogni minuto")), (120, L.T("Ogni 2 minuti")), (300, L.T("Ogni 5 minuti")));
        Select(RecoveryBox, new[] { 30, 60, 120, 300 }.OrderBy(v => Math.Abs(v - _s.RecoveryIntervalSeconds)).First());
        BackupBox.IsChecked = _s.BackupOnSave;
        ShowFolder();

        // incolla
        Fill(PasteSizeBox, (1600, L.T("1600 pixel (file leggeri)")), (3000, L.T("3000 pixel (consigliato)")), (5000, L.T("5000 pixel (massima qualità)")));
        Select(PasteSizeBox, new[] { 1600, 3000, 5000 }.OrderBy(v => Math.Abs(v - _s.MaxPastePixels)).First());
        AutoLockBox.IsChecked = _s.AutoLockPasted;

        RefreshSignatures();
        // la versione dello Store: i tipi di file li dichiara il pacchetto, Windows non permette di registrarli dal programma
        if (StoreInfo.IsPackaged)
        {
            AssociateButton.Visibility = Visibility.Collapsed;
            UnassociateButton.Visibility = Visibility.Collapsed;
            AssociationHint.Text = L.T("S-PDF Note compare già nel menu \"Apri con\" per i file .pdf e .p7m. Per renderlo il programma predefinito, sceglilo nelle app predefinite di Windows.");
        }
        UpdatesBox.IsChecked = _s.CheckUpdates;
        UpdatesHint.Text = StoreInfo.IsPackaged ? L.T("Versione del Microsoft Store: gli aggiornamenti si installano dallo Store.")
                         : Updates.Available ? L.T("Versione con installer: se c'è una versione nuova si apre la pagina da cui scaricarla.")
                         : L.T("Versione con installer: si aggiorna scaricando e avviando l'installer della versione nuova.");
        if (!StoreInfo.IsPackaged && !Updates.Available) { UpdatesBox.Visibility = Visibility.Collapsed; CheckUpdatesButton.Visibility = Visibility.Collapsed; }
        VersionText.Text = L.T("S-PDF Note {0} · dati in {1}", StoreInfo.Version, AppPaths.DataRoot);
        Loaded += (_, _) => DrawPressurePreview();
    }

    // ================================================================== supporto combo

    private static void Fill<T>(ComboBox box, params (T Value, string Text)[] items)
    {
        foreach (var (v, t) in items) box.Items.Add(new ComboBoxItem { Content = t, Tag = v });
    }

    private static void Select<T>(ComboBox box, T value)
    {
        foreach (ComboBoxItem i in box.Items)
            if (Equals(i.Tag, value)) { box.SelectedItem = i; return; }
        if (box.Items.Count > 0) box.SelectedIndex = 0;
    }

    private static T Value<T>(ComboBox box, T fallback) =>
        box.SelectedItem is ComboBoxItem { Tag: T v } ? v : fallback;

    // ================================================================== navigazione

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (PageProfile == null) return; // durante InitializeComponent
        var pages = new (RadioButton Nav, FrameworkElement Page)[]
        {
            (NavProfile, PageProfile), (NavPen, PagePen), (NavNotebook, PageNotebook), (NavView, PageDisplay),
            (NavSave, PageSave), (NavPaste, PagePaste), (NavSignatures, PageSignatures), (NavSystem, PageSystem),
        };
        foreach (var (nav, page) in pages)
            page.Visibility = nav.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (NavPen.IsChecked == true) DrawPressurePreview();
    }

    // ================================================================== profilo

    private void AuthorBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (InitialsBox == null || _initialsEdited) return;
        InitialsBox.Text = UserIdentity.InitialsOf(AuthorBox.Text);
    }

    private void DetectAuthor_Click(object sender, RoutedEventArgs e)
    {
        AuthorBox.Text = UserIdentity.DetectFullName();
        _initialsEdited = false;
        InitialsBox.Text = UserIdentity.InitialsOf(AuthorBox.Text);
    }

    private void DateFormat_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (DatePreview == null) return;
        var f = Value(DateFormatBox, "dd/MM/yyyy HH:mm");
        DatePreview.Text = L.T("Esempio di timbro: {0} · {1}", AuthorBox.Text, StampTemplate.Format(DateTime.Now, f));
    }

    // ================================================================== pressione

    private double Gamma => Math.Pow(2.5, PressureSlider.Value);

    private void Pressure_Changed(object sender, RoutedPropertyChangedEventArgs<double> e) => DrawPressurePreview();

    /// <summary>Tratto di prova con pressione crescente da sinistra a destra.</summary>
    private void DrawPressurePreview()
    {
        if (PressureCanvas == null) return;
        PressureCanvas.Children.Clear();
        var gamma = Gamma;
        const int n = 60;
        var w = PressureCanvas.Width;
        var h = PressureCanvas.Height;
        for (var i = 0; i < n; i++)
        {
            var p = (i + 0.5) / n;
            var f = 1.5 * Math.Pow(p, gamma) + 0.25; // stessa formula del tratto salvato
            var x1 = 10 + (w - 20) * i / n;
            var x2 = 10 + (w - 20) * (i + 1) / n;
            var y = h / 2 + Math.Sin(i / 6.0) * 10;
            var y2 = h / 2 + Math.Sin((i + 1) / 6.0) * 10;
            PressureCanvas.Children.Add(new Line
            {
                X1 = x1, Y1 = y, X2 = x2, Y2 = y2,
                Stroke = (Brush)FindResource("NavyBrush"),
                StrokeThickness = 3.2 * f,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
            });
        }
    }

    // ================================================================== salvataggio

    private void ShowFolder() =>
        FolderBox.Text = string.IsNullOrEmpty(_folder) ? MainViewModel.DefaultNotebookFolder + " (predefinita)" : _folder;

    private void ChooseFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = L.T("Cartella dei blocchi appunti") };
        if (Directory.Exists(_folder)) dlg.InitialDirectory = _folder;
        if (dlg.ShowDialog(this) == true)
        {
            _folder = dlg.FolderName;
            ShowFolder();
        }
    }

    private void ResetFolder_Click(object sender, RoutedEventArgs e)
    {
        _folder = "";
        ShowFolder();
    }

    // ================================================================== firme

    private void RefreshSignatures()
    {
        var lib = _vm.SignatureLibrary;
        if (!lib.Exists)
        {
            SignaturesState.Text = L.T("Non hai ancora salvato firme. Si creano dallo strumento Timbri → Nuova firma.");
            SignaturesList.ItemsSource = null;
            UnlockSignaturesButton.Visibility = Visibility.Collapsed;
            ChangePasswordButton.Visibility = Visibility.Collapsed;
            return;
        }
        if (!lib.IsUnlocked)
        {
            SignaturesState.Text = L.T("La libreria delle firme è protetta da password: sbloccala per gestirla.");
            SignaturesList.ItemsSource = null;
            UnlockSignaturesButton.Visibility = Visibility.Visible;
            ChangePasswordButton.Visibility = Visibility.Collapsed;
            return;
        }
        SignaturesState.Text = lib.Signatures.Count == 0 ? L.T("La libreria è vuota.") : L.T("{0} firme salvate.", lib.Signatures.Count);
        SignaturesList.ItemsSource = lib.Signatures.ToList();
        UnlockSignaturesButton.Visibility = Visibility.Collapsed;
        ChangePasswordButton.Visibility = Visibility.Visible;
    }

    private void UnlockSignatures_Click(object sender, RoutedEventArgs e)
    {
        _vm.EnsureSignaturesUnlocked();
        RefreshSignatures();
    }

    private void DeleteSignature_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: SavedSignature sig }) return;
        if (MessageBox.Show(this, L.T("Eliminare la firma \"{0}\" dalla libreria?", sig.Name), L.T("S-PDF Note"),
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        _vm.SignatureLibrary.Signatures.RemoveAll(s => s.Id == sig.Id);
        _vm.SignatureLibrary.Save();
        _vm.RefreshSignatureItems();
        RefreshSignatures();
    }

    private void ChangePassword_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new PasswordWindow(L.T("Nuova password delle firme"), L.T("Scegli la nuova password della libreria firme."),
            wrongPassword: false, confirm: true, okText: L.T("Cambia")) { Owner = this };
        if (dlg.ShowDialog() != true || string.IsNullOrEmpty(dlg.Password)) return;
        _vm.SignatureLibrary.ChangePassword(dlg.Password);
        MessageBox.Show(this, L.T("Password cambiata."), L.T("S-PDF Note"), MessageBoxButton.OK, MessageBoxImage.Information);
    }

    // ================================================================== sistema

    private void Associate_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            FileAssociation.Register();
            SystemStatus.Text = L.T("Fatto: S-PDF Note compare in \"Apri con\" per i file .pdf e .p7m.");
        }
        catch (Exception ex)
        {
            SystemStatus.Text = L.T("Registrazione non riuscita: ") + ex.Message;
        }
    }

    private void Unassociate_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            FileAssociation.Unregister();
            SystemStatus.Text = L.T("S-PDF Note è stato tolto dal menu \"Apri con\".");
        }
        catch (Exception ex)
        {
            SystemStatus.Text = L.T("Operazione non riuscita: ") + ex.Message;
        }
    }

    private async void CheckUpdates_Click(object sender, RoutedEventArgs e)
    {
        CheckUpdatesButton.IsEnabled = false;
        try { await UpdateChecker.CheckAsync(this, quiet: false); }
        finally { CheckUpdatesButton.IsEnabled = true; }
    }

    /// <summary>Scrittura a mano e riconoscimento del testo usano i pacchetti di lingua di Windows: avvisa se manca.</summary>
    private void ShowLanguagePackHint()
    {
        var code = Value(LanguageBox, "auto");
        var tag = L.WindowsTagOf(code == "auto" ? L.FromWindows : code);
        var missing = new List<string>();
        if (!Handwriting.HasRecognizer(tag)) missing.Add(L.T("scrittura a mano in testo"));
        if (!Ocr.HasLanguage(tag)) missing.Add(L.T("riconoscimento del testo (OCR)"));
        LanguagePackHint.Visibility = missing.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        LanguagePackHint.Text = missing.Count == 0 ? "" :
            L.T("Per questa lingua manca in Windows il supporto per: {0}. Aggiungilo da Impostazioni › Ora e lingua › Lingua e area geografica (opzioni della lingua: scrittura a mano, riconoscimento ottico). Intanto si usa la lingua disponibile più vicina.", string.Join(", ", missing));
    }

    private void DefaultApps_Click(object sender, RoutedEventArgs e) => Shell("ms-settings:defaultapps");

    private void OpenLogs_Click(object sender, RoutedEventArgs e) => Shell(AppPaths.LogDir);

    private void OpenData_Click(object sender, RoutedEventArgs e) => Shell(AppPaths.DataRoot);

    private void CleanTemp_Click(object sender, RoutedEventArgs e)
    {
        var (count, bytes) = FileAssociation.CleanTemp(_vm.OpenWorkingPaths());
        SystemStatus.Text = count == 0
            ? L.T("Nessun file temporaneo da eliminare.")
            : L.T("Eliminati {0} file temporanei ({1:0.0} MB).", count, bytes / 1024.0 / 1024.0);
    }

    private static void Shell(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception ex) { AppPaths.Log("Apertura non riuscita: " + target + " " + ex.Message); }
    }

    // ================================================================== salva

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var author = AuthorBox.Text.Trim();
        if (author.Length == 0)
        {
            NavProfile.IsChecked = true;
            MessageBox.Show(this, L.T("Indica il nome dell'autore delle annotazioni."), L.T("S-PDF Note"), MessageBoxButton.OK, MessageBoxImage.Information);
            AuthorBox.Focus();
            return;
        }
        _s.AuthorName = author;
        _s.AuthorInitials = InitialsBox.Text.Trim();
        _s.DateFormat = Value(DateFormatBox, "dd/MM/yyyy HH:mm");

        _s.PenOnly = PenOnlyBox.IsChecked == true;
        _s.PressureCurve = Math.Round(Gamma, 3);
        _s.BarrelAction = Value(BarrelBox, BarrelAction.StraightLine);
        _s.EraserEnd = EraserEndBox.IsChecked == true;
        _s.Smoothing = Value(SmoothingBox, 1);
        _s.PointerSize = Value(PointerBox, 2);

        _s.LastNewDocument = _s.LastNewDocument with
        {
            Template = Value(TemplateBox, PaperTemplate.Lines),
            Format = Value(FormatBox, PaperFormat.A4),
            Orientation = Value(OrientationBox, PaperOrientation.Portrait),
        };

        _s.AutoAddPage = AutoPageBox.IsChecked == true;
        _s.InitialZoom = Value(ZoomBox, InitialZoom.FitWidth);
        _s.Theme = Value(ThemeBox, AppTheme.Light);
        var language = Value(LanguageBox, "auto");
        var languageChanged = language != (L.Exists(_s.Language) ? _s.Language : "auto");
        _s.Language = language;
        _s.CheckUpdates = UpdatesBox.IsChecked == true;
        _s.ShowThumbnails = ThumbsBox.IsChecked == true;
        _s.ReopenLastDocument = ReopenBox.IsChecked == true;
        _s.RecentCount = Value(RecentBox, 12);

        _s.RecoveryIntervalSeconds = Value(RecoveryBox, 60);
        _s.BackupOnSave = BackupBox.IsChecked == true;
        _s.NotebookFolder = _folder;

        _s.MaxPastePixels = Value(PasteSizeBox, 3000);
        _s.AutoLockPasted = AutoLockBox.IsChecked == true;

        _vm.SettingsChanged();
        DialogResult = true;
        if (languageChanged)
            MessageBox.Show(Owner, L.T("La nuova lingua si applica alla prossima apertura di S-PDF Note."), L.T("S-PDF Note"), MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void ResetPalettes_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, L.T("Riportare tutte le tavolozze ai colori originali?"), L.T("S-PDF Note"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        _vm.ResetAllPalettes();
    }
}
