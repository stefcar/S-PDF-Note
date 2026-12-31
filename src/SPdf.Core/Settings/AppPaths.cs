namespace SPdf.Core.Settings;

/// <summary>
/// Cartelle dei dati. Versione installata: %LocalAppData%\S-PDF (impostazioni, firme, recupero, log).
/// Solo se accanto all'eseguibile c'è il file "portable.txt" i dati stanno nella sottocartella "Data".
/// </summary>
public static class AppPaths
{
    private static string? _dataRoot;

    public static string DataRoot => _dataRoot ?? throw new InvalidOperationException("AppPaths.Initialize non chiamato.");

    public static bool IsPortable { get; private set; }

    public static string SettingsFile => Path.Combine(DataRoot, "settings.json");
    public static string TempDir => Path.Combine(DataRoot, "Temp");
    public static string RecoveryDir => Path.Combine(DataRoot, "Recovery");
    public static string LogDir => Path.Combine(DataRoot, "Logs");

    /// <summary>Cartella dei dati della versione installata.</summary>
    public static string InstalledDataRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "S-PDF Note");

    /// <summary>Cartella dei dati delle versioni precedenti, quando il programma si chiamava S-PDF.</summary>
    public static string OldDataRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "S-PDF");

    /// <param name="packageFolder">versione del Microsoft Store: la cartella dei dati del pacchetto</param>
    public static void Initialize(string? packageFolder = null)
    {
        var portable = Path.Combine(AppContext.BaseDirectory, "Data");
        if (packageFolder != null && TryPrepare(packageFolder))
        {
            _dataRoot = packageFolder;
            IsPortable = false;
        }
        else if (File.Exists(Path.Combine(AppContext.BaseDirectory, "portable.txt")) && TryPrepare(portable))
        {
            _dataRoot = portable;
            IsPortable = true;
        }
        else
        {
            // dalle versioni chiamate S-PDF: impostazioni, firme e recupero passano alla cartella nuova
            if (!Directory.Exists(InstalledDataRoot) && File.Exists(Path.Combine(OldDataRoot, "settings.json")))
            {
                try { Directory.Move(OldDataRoot, InstalledDataRoot); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    try { CopyFolder(OldDataRoot, InstalledDataRoot); } catch (Exception) { /* si riparte da zero */ }
                }
            }
            TryPrepare(InstalledDataRoot);
            _dataRoot = InstalledDataRoot;
            IsPortable = false;
        }

        Directory.CreateDirectory(TempDir);
        Directory.CreateDirectory(RecoveryDir);
        Directory.CreateDirectory(LogDir);
    }

    private static void CopyFolder(string from, string to)
    {
        foreach (var f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(to, Path.GetRelativePath(from, f));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(f, target, true);
        }
    }

    /// <summary>
    /// Copia impostazioni e firme da una vecchia cartella dati (es. la "Data" della versione portable).
    /// Restituisce il numero di file copiati.
    /// </summary>
    public static int ImportFrom(string folder)
    {
        var source = Directory.Exists(Path.Combine(folder, "Data")) ? Path.Combine(folder, "Data") : folder;
        if (string.Equals(Path.GetFullPath(source).TrimEnd('\\'), Path.GetFullPath(DataRoot).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            return 0;
        var copied = 0;
        foreach (var file in Directory.EnumerateFiles(source))
        {
            var name = Path.GetFileName(file);
            if (name.StartsWith('.')) continue;
            File.Copy(file, Path.Combine(DataRoot, name), overwrite: true);
            copied++;
        }
        return copied;
    }

    private static bool TryPrepare(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            var probe = Path.Combine(dir, ".write-test");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Elimina le copie di lavoro rimaste da sessioni precedenti (più vecchie di 7 giorni).</summary>
    public static void CleanupTemp()
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(TempDir))
            {
                try
                {
                    if (File.GetLastWriteTimeUtc(file) < DateTime.UtcNow.AddDays(-7))
                        File.Delete(file);
                }
                catch
                {
                    // file in uso da un'altra istanza: si ignora
                }
            }
        }
        catch
        {
            // cartella non accessibile: nessuna pulizia
        }
    }

    public static string NewTempFile(string prefix, string extension = ".pdf")
        => Path.Combine(TempDir, $"{prefix}-{Guid.NewGuid():N}{extension}");

    public static void Log(string message)
    {
        try
        {
            var file = Path.Combine(LogDir, $"s-pdf-{DateTime.Now:yyyyMMdd}.log");
            File.AppendAllText(file, $"{DateTime.Now:HH:mm:ss} {message}{Environment.NewLine}");
        }
        catch
        {
            // il log non deve mai bloccare il programma
        }
    }
}
