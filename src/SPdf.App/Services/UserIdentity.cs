using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace SPdf.App.Services;

/// <summary>Nome e cognome dell'utente, per l'autore delle annotazioni.</summary>
public static class UserIdentity
{
    [DllImport("secur32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetUserNameEx(int nameFormat, StringBuilder buffer, ref uint size);

    private const int NameDisplay = 3;

    /// <summary>Usato quando Windows non fornisce un nome e cognome.</summary>
    public const string Fallback = "S-PDF Note";

    /// <summary>
    /// Prova nell'ordine: nome visualizzato dell'account Windows, nome utente di Office,
    /// proprietario registrato di Windows. Un nome utente tecnico (es. "mrossi") non basta:
    /// in quel caso si usa il nome del programma, modificabile nelle impostazioni.
    /// </summary>
    public static string DetectFullName()
    {
        try
        {
            uint size = 256;
            var sb = new StringBuilder((int)size);
            if (GetUserNameEx(NameDisplay, sb, ref size) && IsFullName(sb.ToString()))
                return sb.ToString().Trim();
        }
        catch { /* non disponibile */ }

        foreach (var (key, value) in new[]
                 {
                     (@"Software\Microsoft\Office\Common\UserInfo", "UserName"),
                     (@"Software\Microsoft\Office\16.0\Common\UserInfo", "UserName"),
                 })
        {
            try
            {
                using var k = Registry.CurrentUser.OpenSubKey(key);
                if (k?.GetValue(value) is string name && IsFullName(name)) return name.Trim();
            }
            catch { /* chiave assente */ }
        }

        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            if (k?.GetValue("RegisteredOwner") is string owner && IsFullName(owner) && !owner.Contains('@'))
                return owner.Trim();
        }
        catch { /* chiave assente */ }

        return Fallback;
    }

    /// <summary>Iniziali da "Mario Rossi" → "MR".</summary>
    public static string InitialsOf(string name) =>
        string.Concat(name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(3).Select(p => char.ToUpper(p[0])));

    private static bool IsFullName(string? s) =>
        !string.IsNullOrWhiteSpace(s) && s.Trim().Contains(' ') && s.Trim().Length >= 3
        && !s.Contains('@') && !s.Contains('\\') && s.Any(char.IsLetter);
}
