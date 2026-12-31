using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SPdf.Core.Annotations;
using SPdf.Core.Ink;

namespace SPdf.Core.Settings;

/// <summary>Copia di sicurezza dei tratti non salvati, per il recupero dopo una chiusura imprevista.</summary>
public sealed class RecoverySnapshot
{
    public string? OriginalPath { get; set; }
    /// <summary>Copia di lavoro (usata per recuperare i documenti nuovi mai salvati).</summary>
    public string? WorkingPath { get; set; }
    public string? Template { get; set; }
    public DateTime SavedUtc { get; set; }
    public int PageCount { get; set; }
    public Dictionary<int, List<InkStrokeData>> Strokes { get; set; } = new();
    public Dictionary<int, List<PageAnnotation>> Annotations { get; set; } = new();

    [System.Text.Json.Serialization.JsonIgnore] public bool IsEmpty => Strokes.Count == 0 && Annotations.Count == 0;
}

public static class RecoveryStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    public static string KeyFor(string? originalPath, string sessionId)
    {
        if (string.IsNullOrEmpty(originalPath)) return "new-" + sessionId;
        var bytes = SHA1.HashData(Encoding.UTF8.GetBytes(originalPath.ToUpperInvariant()));
        return Convert.ToHexString(bytes)[..16];
    }

    private static string FileFor(string key) => Path.Combine(AppPaths.RecoveryDir, key + ".json");

    public static void Save(string key, RecoverySnapshot snapshot)
    {
        try
        {
            snapshot.SavedUtc = DateTime.UtcNow;
            var tmp = FileFor(key) + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(snapshot, JsonOptions));
            File.Move(tmp, FileFor(key), true);
        }
        catch (Exception ex)
        {
            AppPaths.Log("Recupero non salvato: " + ex.Message);
        }
    }

    /// <summary>Restituisce il recupero se più recente dell'ultima modifica del file originale.</summary>
    public static RecoverySnapshot? TryLoad(string key, string? originalPath)
    {
        try
        {
            var f = FileFor(key);
            if (!File.Exists(f)) return null;
            var snap = JsonSerializer.Deserialize<RecoverySnapshot>(File.ReadAllText(f), JsonOptions);
            if (snap == null || snap.IsEmpty) return null;
            if (originalPath != null && File.Exists(originalPath)
                && File.GetLastWriteTimeUtc(originalPath) > snap.SavedUtc)
            {
                Delete(key);
                return null;
            }
            return snap;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Documenti nuovi (mai salvati) rimasti da una sessione interrotta, con la copia di lavoro ancora presente.</summary>
    public static List<(string Key, RecoverySnapshot Snapshot)> FindOrphanNewDocuments()
    {
        var list = new List<(string, RecoverySnapshot)>();
        try
        {
            foreach (var f in Directory.EnumerateFiles(AppPaths.RecoveryDir, "new-*.json"))
            {
                try
                {
                    var snap = JsonSerializer.Deserialize<RecoverySnapshot>(File.ReadAllText(f), JsonOptions);
                    var key = Path.GetFileNameWithoutExtension(f);
                    if (snap?.WorkingPath != null && File.Exists(snap.WorkingPath) && !snap.IsEmpty)
                        list.Add((key, snap));
                    else
                        File.Delete(f);
                }
                catch
                {
                    // file illeggibile: ignorato
                }
            }
        }
        catch
        {
            // cartella non accessibile
        }
        return list;
    }

    public static void Delete(string key)
    {
        try
        {
            var f = FileFor(key);
            if (File.Exists(f)) File.Delete(f);
        }
        catch
        {
            // ignorato
        }
    }
}
