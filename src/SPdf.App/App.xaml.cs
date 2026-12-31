using System.Windows;
using System.Windows.Threading;
using SPdf.App.Services;
using SPdf.App.Views;
using SPdf.Core;
using SPdf.Core.Settings;

namespace SPdf.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        AppPaths.Initialize(StoreInfo.PackageDataFolder());
        AppPaths.CleanupTemp();
        AppPaths.Log("Avvio S-PDF Note " + StoreInfo.Version + (StoreInfo.IsPackaged ? " (Microsoft Store)" : ""));

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            AppPaths.Log("Errore non gestito: " + args.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            AppPaths.Log("Errore in attività: " + args.Exception);
            args.SetObserved();
        };

        // la lingua va scelta prima di qualsiasi finestra o messaggio
        var settings = AppSettings.Load();
        if (string.IsNullOrEmpty(settings.Language))
        {
            settings.Language = InstallerLanguage() ?? "auto";
            settings.Save();
        }
        L.Set(settings.Language);
        UiTranslator.Register();

        if (StoreInfo.IsPackaged) OfferImportFromInstalled();
        else OfferImportFromPortable();
        settings = AppSettings.Load();
        if (string.IsNullOrEmpty(settings.Language)) { settings.Language = L.Current; settings.Save(); }
        ThemeManager.Apply(this, settings.Theme);
        var startFile = e.Args.FirstOrDefault(a => (a.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) || a.EndsWith(".p7m", StringComparison.OrdinalIgnoreCase)) && System.IO.File.Exists(a));

        var window = new MainWindow(settings, startFile);
        MainWindow = window;
        TabManager.Register(window);
        TabManager.Find(window)!.IsActive = true;
        window.Show();
        UpdateChecker.CheckAtStartup(window, settings);
    }

    /// <summary>Lingua scelta durante l'installazione (la scrive l'installer); null se non c'è.</summary>
    private static string? InstallerLanguage()
    {
        try
        {
            foreach (var root in new[] { "HKEY_CURRENT_USER", "HKEY_LOCAL_MACHINE" })
                if (Microsoft.Win32.Registry.GetValue(root + @"\Software\S-PDF Note", "Lingua", null) is string l && L.Exists(l))
                    return l;
        }
        catch (Exception) { /* nessuna scelta */ }
        return null;
    }

    /// <summary>
    /// Versione del Microsoft Store al primo avvio: propone di riprendere impostazioni e firme
    /// della versione installata con l'installer.
    /// </summary>
    private static void OfferImportFromInstalled()
    {
        if (System.IO.File.Exists(AppPaths.SettingsFile) && System.IO.File.Exists(System.IO.Path.Combine(AppPaths.DataRoot, ".import-asked"))) return;
        var from = System.IO.File.Exists(System.IO.Path.Combine(AppPaths.InstalledDataRoot, "settings.json")) ? AppPaths.InstalledDataRoot
                 : System.IO.File.Exists(System.IO.Path.Combine(AppPaths.OldDataRoot, "settings.json")) ? AppPaths.OldDataRoot : null;
        var marker = System.IO.Path.Combine(AppPaths.DataRoot, ".import-asked");
        if (from == null || System.IO.File.Exists(marker)) return;
        try { System.IO.File.WriteAllText(marker, DateTime.Now.ToString("s")); } catch { /* si chiederà di nuovo */ }

        if (MessageBox.Show(L.T("Su questo PC ci sono già le impostazioni, le penne preferite e le firme di S-PDF Note installato senza lo Store.\nVuoi riprenderle?"),
                L.T("S-PDF Note"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try
        {
            var n = AppPaths.ImportFrom(from);
            MessageBox.Show(n > 0 ? L.T("Fatto. Ora puoi disinstallare la versione precedente da Impostazioni › App.")
                                  : L.T("Non ci sono impostazioni da importare."),
                L.T("S-PDF Note"), MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            AppPaths.Log("Importazione dalla versione con installer non riuscita: " + ex);
            MessageBox.Show(L.T("Importazione non riuscita: {0}", ex.Message), L.T("S-PDF Note"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    /// <summary>
    /// Primo avvio della versione installata: propone di importare impostazioni e firme dalla versione portable.
    /// </summary>
    private static void OfferImportFromPortable()
    {
        if (AppPaths.IsPortable || System.IO.File.Exists(AppPaths.SettingsFile)) return;
        var marker = System.IO.Path.Combine(AppPaths.DataRoot, ".import-asked");
        if (System.IO.File.Exists(marker)) return;
        try { System.IO.File.WriteAllText(marker, DateTime.Now.ToString("s")); } catch { /* si chiederà di nuovo */ }

        var answer = MessageBox.Show(
            L.T("Benvenuto in S-PDF Note.\n\nHai usato finora la versione portable? Puoi importarne impostazioni, penne preferite e firme grafiche.\n\n") +
            L.T("Scegli Sì e indica la cartella della versione portable (quella che contiene la cartella Data)."),
            L.T("S-PDF Note"), MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;

        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = L.T("Cartella della versione portable") };
        if (dlg.ShowDialog() != true) return;
        try
        {
            var n = AppPaths.ImportFrom(dlg.FolderName);
            MessageBox.Show(n > 0 ? L.T("Importati {0} file. Le impostazioni sono attive da subito.", n)
                                  : L.T("Nella cartella scelta non ci sono impostazioni da importare."),
                L.T("S-PDF Note"), MessageBoxButton.OK, n > 0 ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            AppPaths.Log("Importazione dalla versione portable non riuscita: " + ex);
            MessageBox.Show(L.T("Importazione non riuscita: ") + ex.Message, L.T("S-PDF Note"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        AppPaths.Log("Chiusura S-PDF Note");
        // Rete di sicurezza: se un componente di sistema (es. driver della penna) trattiene il processo,
        // dopo 3 secondi lo si termina comunque. Le modifiche sono già state salvate o scartate.
        var watchdog = new Thread(() =>
        {
            Thread.Sleep(3000);
            AppPaths.Log("Chiusura forzata: il processo non era terminato");
            System.Diagnostics.Process.GetCurrentProcess().Kill();
        })
        { IsBackground = true, Name = "S-PDF exit watchdog" };
        watchdog.Start();
        base.OnExit(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        AppPaths.Log("Errore: " + e.Exception);
        MessageBox.Show(
            L.T("Si è verificato un errore imprevisto. Le modifiche non salvate verranno proposte al prossimo avvio.\n\n") +
            e.Exception.Message + L.T("\n\nDettagli nel file di log in ") + AppPaths.LogDir,
            L.T("S-PDF Note"), MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
