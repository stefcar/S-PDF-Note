using System.Net.Http;
using System.Text.Json;
using SPdf.Core.Settings;

namespace SPdf.App.Services;

/// <summary>
/// Versione con installer: controlla su GitHub se è uscita una versione nuova.
/// La versione del Microsoft Store si aggiorna dallo Store (vedi StoreInfo).
/// </summary>
public static class Updates
{
    /// <summary>Repository pubblico dei sorgenti ("proprietario/nome").</summary>
    public const string Repository = "stefcar/S-PDF-Note";

    public static string SourcesUrl => Repository.Length > 0 ? "https://github.com/" + Repository : "";

    public static bool Available => Repository.Length > 0;

    public sealed record Release(string Version, string Url);

    /// <summary>null = nessuna versione più nuova, o controllo non riuscito (es. senza Internet).</summary>
    public static async Task<Release?> CheckAsync()
    {
        if (!Available) return null;
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("S-PDF-Note/" + StoreInfo.Version);
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            using var doc = JsonDocument.Parse(await http.GetStringAsync($"https://api.github.com/repos/{Repository}/releases/latest"));
            var tag = doc.RootElement.GetProperty("tag_name").GetString()?.TrimStart('v', 'V') ?? "";
            var url = doc.RootElement.GetProperty("html_url").GetString() ?? SourcesUrl + "/releases";
            if (!System.Version.TryParse(tag, out var latest) || !System.Version.TryParse(StoreInfo.Version, out var mine)) return null;
            return Normalize(latest) > Normalize(mine) ? new Release(tag, url) : null;
        }
        catch (Exception e)
        {
            AppPaths.Log("Controllo aggiornamenti non riuscito: " + e.Message);
            return null;
        }
    }

    private static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision));
}
