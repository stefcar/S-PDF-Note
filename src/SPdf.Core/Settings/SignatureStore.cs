using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SPdf.Core.Ink;

namespace SPdf.Core.Settings;

/// <summary>Firma grafica salvata: tratti con coordinate relative (0..1) e proporzioni del riquadro.</summary>
public sealed class SavedSignature
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Firma";
    public double AspectRatio { get; set; } = 3;
    public List<InkStrokeData> Strokes { get; set; } = new();
}

/// <summary>
/// Libreria delle firme grafiche in Data\signatures.dat, cifrata con AES-GCM.
/// La chiave deriva dalla password scelta dall'utente (PBKDF2-SHA256, 200.000 iterazioni),
/// così la cartella portable copiata su un altro PC resta protetta.
/// </summary>
public sealed class SignatureStore
{
    private const int Iterations = 200_000;
    private static readonly byte[] Magic = "SPDFSIG1"u8.ToArray();

    private byte[]? _key;
    private byte[]? _salt;

    public static string FilePath => Path.Combine(AppPaths.DataRoot, "signatures.dat");

    public bool Exists => File.Exists(FilePath);
    public bool IsUnlocked => _key != null;

    public List<SavedSignature> Signatures { get; private set; } = new();

    /// <summary>Prima configurazione: nuova libreria vuota protetta dalla password.</summary>
    public void Create(string password)
    {
        _salt = RandomNumberGenerator.GetBytes(16);
        _key = DeriveKey(password, _salt);
        Signatures = new List<SavedSignature>();
        Save();
    }

    /// <summary>Apre la libreria. Restituisce false se la password è errata.</summary>
    public bool Unlock(string password)
    {
        var data = File.ReadAllBytes(FilePath);
        if (data.Length < Magic.Length + 16 + 12 + 16 || !data.AsSpan(0, Magic.Length).SequenceEqual(Magic))
            throw new InvalidDataException(L.T("File delle firme non valido."));

        var salt = data.AsSpan(Magic.Length, 16).ToArray();
        var nonce = data.AsSpan(Magic.Length + 16, 12).ToArray();
        var tag = data.AsSpan(Magic.Length + 28, 16).ToArray();
        var cipher = data.AsSpan(Magic.Length + 44).ToArray();
        var key = DeriveKey(password, salt);
        var plain = new byte[cipher.Length];
        try
        {
            using var aes = new AesGcm(key, 16);
            aes.Decrypt(nonce, cipher, tag, plain);
        }
        catch (CryptographicException)
        {
            return false;
        }

        _salt = salt;
        _key = key;
        Signatures = JsonSerializer.Deserialize<List<SavedSignature>>(Encoding.UTF8.GetString(plain)) ?? new();
        return true;
    }

    /// <summary>Cambia la password della libreria (deve essere aperta).</summary>
    public void ChangePassword(string newPassword)
    {
        if (_key == null) throw new InvalidOperationException(L.T("Libreria delle firme bloccata."));
        CryptographicOperations.ZeroMemory(_key);
        _salt = RandomNumberGenerator.GetBytes(16);
        _key = DeriveKey(newPassword, _salt);
        Save();
    }

    public void Lock()
    {
        if (_key != null) CryptographicOperations.ZeroMemory(_key);
        _key = null;
        Signatures = new List<SavedSignature>();
    }

    public void Save()
    {
        if (_key == null || _salt == null) throw new InvalidOperationException(L.T("Libreria delle firme bloccata."));
        var plain = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(Signatures));
        var nonce = RandomNumberGenerator.GetBytes(12);
        var tag = new byte[16];
        var cipher = new byte[plain.Length];
        using (var aes = new AesGcm(_key, 16))
            aes.Encrypt(nonce, plain, cipher, tag);

        using var ms = new MemoryStream();
        ms.Write(Magic);
        ms.Write(_salt);
        ms.Write(nonce);
        ms.Write(tag);
        ms.Write(cipher);
        var tmp = FilePath + ".tmp";
        File.WriteAllBytes(tmp, ms.ToArray());
        File.Move(tmp, FilePath, true);
    }

    private static byte[] DeriveKey(string password, byte[] salt)
        => Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, Iterations, HashAlgorithmName.SHA256, 32);
}
