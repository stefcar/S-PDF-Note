using System.Text;
using Org.BouncyCastle.Asn1;
using Org.BouncyCastle.Asn1.Cms;
using Org.BouncyCastle.Asn1.X509;
using Org.BouncyCastle.Cms;
using Org.BouncyCastle.X509;
using SPdf.Core;
using SPdf.Core.Documents;

namespace SPdf.Writer;

/// <summary>
/// Apertura dei file firmati .p7m (CAdES, busta PKCS#7 con contenuto incorporato): estrae il documento,
/// anche da buste annidate o salvate in Base64/PEM, e legge i firmatari dai certificati.
/// Le firme NON vengono verificate (crittografia, validità, catena di fiducia): sviluppo futuro.
/// </summary>
public static class P7mReader
{
    public static bool IsP7mPath(string path) =>
        path.EndsWith(".p7m", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".p7s", StringComparison.OrdinalIgnoreCase);

    public static P7mContent Read(string path)
    {
        var data = File.ReadAllBytes(path);
        var name = Path.GetFileName(path);
        var signers = new List<P7mSigner>();
        var level = 0;

        while (TryParse(data, out var cms))
        {
            level++;
            if (cms!.SignedContent == null)
                throw new InvalidDataException(level == 1
                    ? L.T("Il file contiene solo la firma (firma \"staccata\"): il documento firmato non è incluso.")
                    : L.T("Busta di firma interna senza contenuto."));
            ReadSigners(cms, level, signers);
            using (var ms = new MemoryStream())
            {
                cms.SignedContent.Write(ms);
                data = ms.ToArray();
            }
            name = StripP7m(name);
            if (level > 10) break;
        }

        if (level == 0)
            throw new InvalidDataException(L.T("Il file non è una busta di firma .p7m valida (CAdES/PKCS#7)."));

        // estensione dal contenuto se il nome non ne ha una utile
        if (!Path.HasExtension(name) || name.EndsWith(".p7m", StringComparison.OrdinalIgnoreCase))
            name = Path.GetFileNameWithoutExtension(name) + GuessExtension(data);

        var result = new P7mContent { SourcePath = path, Content = data, FileName = name, Levels = level };
        result.Signers.AddRange(signers);
        return result;
    }

    /// <summary>Prova a leggere una busta CMS firmata: binaria (DER/BER), Base64 o PEM.</summary>
    private static bool TryParse(byte[] data, out CmsSignedData? cms)
    {
        cms = null;
        if (data.Length < 16) return false;
        var raw = data;
        if (data[0] != 0x30)
        {
            // testo: PEM o Base64
            var text = TryAscii(data);
            if (text == null) return false;
            var lines = text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith("-----"));
            try { raw = Convert.FromBase64String(string.Concat(lines)); }
            catch (FormatException) { return false; }
            if (raw.Length < 16 || raw[0] != 0x30) return false;
        }
        try
        {
            var parsed = new CmsSignedData(raw);
            // deve essere davvero una busta firmata (signedData), non un altro contenuto DER
            if (parsed.ContentInfo.ContentType.Id != CmsObjectIdentifiers.SignedData.Id) return false;
            cms = parsed;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string? TryAscii(byte[] data)
    {
        var n = Math.Min(data.Length, 4096);
        for (var i = 0; i < n; i++)
        {
            var b = data[i];
            if (b is not (9 or 10 or 13) && (b < 32 || b > 126)) return null;
        }
        return Encoding.ASCII.GetString(data);
    }

    private static void ReadSigners(CmsSignedData cms, int level, List<P7mSigner> into)
    {
        var certs = cms.GetCertificates();
        foreach (var si in cms.GetSignerInfos().GetSigners())
        {
            X509Certificate? cert = null;
            try { cert = certs.EnumerateMatches(si.SignerID).FirstOrDefault(); }
            catch { /* certificato assente */ }

            DateTime? signingTime = null;
            try
            {
                var attr = si.SignedAttributes?[CmsAttributes.SigningTime];
                if (attr != null && attr.AttrValues.Count > 0)
                    signingTime = Org.BouncyCastle.Asn1.Cms.Time.GetInstance(attr.AttrValues[0]).ToDateTime().ToLocalTime();
            }
            catch { /* ora non leggibile */ }

            if (cert == null)
            {
                into.Add(new P7mSigner("Firmatario sconosciuto", null, null, null, signingTime, null, null, level));
                continue;
            }

            var subject = cert.SubjectDN;
            string? First(X509Name n, DerObjectIdentifier oid) => n.GetValueList(oid).FirstOrDefault();
            var given = First(subject, X509Name.GivenName);
            var surname = First(subject, X509Name.Surname);
            var cn = First(subject, X509Name.CN);
            var name = given != null && surname != null ? $"{Title(given)} {Title(surname)}" : cn ?? subject.ToString();
            // codice fiscale: SERIALNUMBER "TINIT-RSSMRA80A01H501U" oppure CN "RSSMRA.../..."
            var serial = First(subject, X509Name.SerialNumber);
            string? taxCode = serial != null ? serial.Replace("TINIT-", "", StringComparison.OrdinalIgnoreCase)
                : cn != null && cn.Contains('/') ? cn.Split('/')[^2] : null;

            into.Add(new P7mSigner(
                name,
                taxCode,
                First(subject, X509Name.O),
                First(cert.IssuerDN, X509Name.CN) ?? First(cert.IssuerDN, X509Name.O),
                signingTime,
                cert.NotBefore.ToLocalTime(),
                cert.NotAfter.ToLocalTime(),
                level));
        }
    }

    private static string Title(string s) =>
        string.Join(' ', s.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => w.Length > 1 ? char.ToUpper(w[0]) + w[1..].ToLowerInvariant() : w.ToUpperInvariant()));

    private static string StripP7m(string name)
    {
        foreach (var ext in new[] { ".p7m", ".p7s" })
            if (name.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
                return name[..^ext.Length];
        return name;
    }

    private static string GuessExtension(byte[] d)
    {
        bool Starts(params byte[] sig) => d.Length >= sig.Length && sig.Select((b, i) => d[i] == b).All(x => x);
        if (Starts(0x25, 0x50, 0x44, 0x46)) return ".pdf";
        if (Starts(0x50, 0x4B, 0x03, 0x04)) return ".zip";
        if (Starts(0xD0, 0xCF, 0x11, 0xE0)) return ".doc";
        if (Starts(0x89, 0x50, 0x4E, 0x47)) return ".png";
        if (Starts(0xFF, 0xD8, 0xFF)) return ".jpg";
        if (Starts(0x49, 0x49, 0x2A, 0x00) || Starts(0x4D, 0x4D, 0x00, 0x2A)) return ".tif";
        if (Starts(0x3C, 0x3F, 0x78, 0x6D) || Starts(0xEF, 0xBB, 0xBF, 0x3C)) return ".xml";
        return ".bin";
    }
}
