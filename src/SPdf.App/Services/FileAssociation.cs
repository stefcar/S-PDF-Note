using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using SPdf.Core.Settings;
using SPdf.Core;

namespace SPdf.App.Services;

/// <summary>
/// Registrazione di S-PDF in "Apri con" per .pdf e .p7m, solo per l'utente corrente (HKCU, senza diritti
/// di amministratore). Windows non permette di diventare il programma predefinito da codice: lo sceglie l'utente.
/// </summary>
public static class FileAssociation
{
    private const string ProgId = "SPDF.Document";
    private const string P7mProgId = "SPDF.Signed";
    private static readonly string[] Extensions = { ".pdf", ".p7m" };

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);

    public static void Register()
    {
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException(L.T("Percorso del programma non disponibile."));
        var open = $"\"{exe}\" \"%1\"";
        var icon = $"\"{exe}\",0";

        using (var classes = Registry.CurrentUser.CreateSubKey(@"Software\Classes"))
        {
            foreach (var (id, name) in new[] { (ProgId, L.T("Documento PDF (S-PDF Note)")), (P7mProgId, L.T("Documento firmato (S-PDF Note)")) })
            {
                using var k = classes.CreateSubKey(id);
                k.SetValue("", name);
                using (var ic = k.CreateSubKey("DefaultIcon")) ic.SetValue("", icon);
                using (var cmd = k.CreateSubKey(@"shell\open\command")) cmd.SetValue("", open);
            }
            using (var k = classes.CreateSubKey(@".pdf\OpenWithProgids")) k.SetValue(ProgId, Array.Empty<byte>(), RegistryValueKind.None);
            using (var k = classes.CreateSubKey(@".p7m\OpenWithProgids")) k.SetValue(P7mProgId, Array.Empty<byte>(), RegistryValueKind.None);

            using var app = classes.CreateSubKey(@"Applications\" + Path.GetFileName(exe));
            app.SetValue("FriendlyAppName", "S-PDF Note");
            using (var cmd = app.CreateSubKey(@"shell\open\command")) cmd.SetValue("", open);
            using (var types = app.CreateSubKey("SupportedTypes"))
                foreach (var ext in Extensions) types.SetValue(ext, "");
        }
        Notify();
        AppPaths.Log("Tipi di file registrati per " + exe);
    }

    public static void Unregister()
    {
        var exe = Environment.ProcessPath ?? "S-PDF-Note.exe";
        using (var classes = Registry.CurrentUser.OpenSubKey(@"Software\Classes", writable: true))
        {
            if (classes == null) return;
            classes.DeleteSubKeyTree(ProgId, false);
            classes.DeleteSubKeyTree(P7mProgId, false);
            classes.DeleteSubKeyTree(@"Applications\" + Path.GetFileName(exe), false);
            using (var k = classes.OpenSubKey(@".pdf\OpenWithProgids", true)) k?.DeleteValue(ProgId, false);
            using (var k = classes.OpenSubKey(@".p7m\OpenWithProgids", true)) k?.DeleteValue(P7mProgId, false);
        }
        Notify();
    }

    private static void Notify()
    {
        try { SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); } // SHCNE_ASSOCCHANGED
        catch { /* solo aggiornamento delle icone */ }
    }

    /// <summary>Elimina i file temporanei di S-PDF tranne quelli dei documenti aperti.</summary>
    public static (int Count, long Bytes) CleanTemp(IReadOnlyCollection<string> keep)
    {
        int count = 0;
        long bytes = 0;
        if (!Directory.Exists(AppPaths.TempDir)) return (0, 0);
        foreach (var f in Directory.EnumerateFiles(AppPaths.TempDir, "*", SearchOption.AllDirectories))
        {
            if (keep.Any(k => string.Equals(k, f, StringComparison.OrdinalIgnoreCase))) continue;
            try
            {
                var len = new FileInfo(f).Length;
                File.Delete(f);
                count++;
                bytes += len;
            }
            catch { /* in uso */ }
        }
        return (count, bytes);
    }
}
