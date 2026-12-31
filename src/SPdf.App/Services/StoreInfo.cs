using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Windows.ApplicationModel;
using Windows.Services.Store;
using Windows.Storage;
using SPdf.Core.Settings;

namespace SPdf.App.Services;

/// <summary>Quello che cambia quando S-PDF Note è installato dal Microsoft Store (pacchetto MSIX).</summary>
public static class StoreInfo
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentPackageFullName(ref int length, char[]? name);

    /// <summary>Vero se il programma gira dal pacchetto del Microsoft Store.</summary>
    public static readonly bool IsPackaged = Packaged();

    private static bool Packaged()
    {
        try
        {
            var len = 0;
            return GetCurrentPackageFullName(ref len, null) != 15700; // APPMODEL_ERROR_NO_PACKAGE
        }
        catch { return false; }
    }

    /// <summary>Cartella dei dati del pacchetto: quella solita verrebbe deviata da Windows in un posto nascosto.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static string? PackageDataFolder()
    {
        if (!IsPackaged) return null;
        try { return ApplicationData.Current.LocalFolder.Path; }
        catch (Exception) { return null; }
    }

    /// <summary>Versione del programma, con il numero di build: "0.6.0.12".</summary>
    public static string Version
    {
        get
        {
            if (IsPackaged)
            {
                try { return PackageVersion(); } catch { /* si usa quella dell'eseguibile */ }
            }
            return typeof(StoreInfo).Assembly.GetName().Version?.ToString(4) ?? "0.0.0.0";
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string PackageVersion()
    {
        var v = Package.Current.Id.Version;
        return $"{v.Major}.{v.Minor}.{v.Build}.{v.Revision}";
    }

    // ------------------------------------------------------------ aggiornamenti dallo Store

    /// <summary>null = il controllo non è riuscito, ad esempio senza Internet.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static async Task<bool?> StoreUpdateAvailable()
    {
        try { return (await StoreContext.GetDefault().GetAppAndOptionalStorePackageUpdatesAsync()).Count > 0; }
        catch (Exception e) { AppPaths.Log("Controllo aggiornamenti dello Store non riuscito: " + e.Message); return null; }
    }

    /// <summary>Windows chiede conferma, chiude il programma, installa e lo riapre.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static async Task<bool> InstallStoreUpdate(IntPtr window)
    {
        try
        {
            var c = StoreContext.GetDefault();
            WinRT.Interop.InitializeWithWindow.Initialize(c, window);
            var list = await c.GetAppAndOptionalStorePackageUpdatesAsync();
            if (list.Count == 0) return false;
            return (await c.RequestDownloadAndInstallStorePackageUpdatesAsync(list)).OverallState == StorePackageUpdateState.Completed;
        }
        catch (Exception e) { AppPaths.Log("Aggiornamento dallo Store non riuscito: " + e.Message); return false; }
    }
}
