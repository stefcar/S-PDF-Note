using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using SPdf.Core;
using SPdf.Core.Settings;

namespace SPdf.App.Services;

/// <summary>Controllo degli aggiornamenti: dallo Store per la versione dello Store, da GitHub per quella con installer.</summary>
public static class UpdateChecker
{
    /// <summary>All'avvio, al massimo una volta al giorno e senza disturbare se non c'è niente di nuovo.</summary>
    public static void CheckAtStartup(Window owner, AppSettings settings)
    {
        if (!settings.CheckUpdates || (DateTime.Now - settings.LastUpdateCheck).TotalHours < 20) return;
        if (!StoreInfo.IsPackaged && !Updates.Available) return;
        owner.Dispatcher.BeginInvoke(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(8));
            var s = AppSettings.Load();
            s.LastUpdateCheck = DateTime.Now;
            s.Save();
            await CheckAsync(owner, quiet: true);
        }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    /// <param name="quiet">true = avvisa solo se c'è una versione nuova</param>
    public static async Task CheckAsync(Window owner, bool quiet)
    {
        if (StoreInfo.IsPackaged)
        {
            var available = await StoreInfo.StoreUpdateAvailable();
            if (available == true)
            {
                if (Ask(owner, L.T("È disponibile una versione nuova di S-PDF Note.\nVuoi installarla ora? Il programma verrà chiuso e riaperto.")))
                {
                    var ok = await StoreInfo.InstallStoreUpdate(new WindowInteropHelper(owner).Handle);
                    if (!ok) Info(owner, L.T("L'aggiornamento non è stato completato. Puoi installarlo dal Microsoft Store."));
                }
            }
            else if (!quiet)
                Info(owner, available == false ? L.T("Hai già la versione più recente.") : L.T("Non è stato possibile controllare gli aggiornamenti. Verifica la connessione a Internet."));
            return;
        }

        if (!Updates.Available)
        {
            if (!quiet) Info(owner, L.T("La versione con installer si aggiorna scaricando e avviando l'installer della versione nuova."));
            return;
        }
        var release = await Updates.CheckAsync();
        if (release != null)
        {
            if (Ask(owner, L.T("È disponibile S-PDF Note {0} (hai la {1}).\nVuoi aprire la pagina da cui scaricarla?", release.Version, StoreInfo.Version)))
                Open(release.Url);
        }
        else if (!quiet)
            Info(owner, L.T("Hai già la versione più recente, oppure non è stato possibile controllare (connessione a Internet)."));
    }

    public static void Open(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception e) { AppPaths.Log("Apertura del collegamento non riuscita: " + e.Message); }
    }

    private static bool Ask(Window owner, string text) =>
        MessageBox.Show(owner, text, L.T("S-PDF Note"), MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    private static void Info(Window owner, string text) =>
        MessageBox.Show(owner, text, L.T("S-PDF Note"), MessageBoxButton.OK, MessageBoxImage.Information);
}
