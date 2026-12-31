using SPdf.Core;
using WinOcr = global::Windows.Media.Ocr;
using WinGlob = global::Windows.Globalization;

namespace SPdf.App.Services;

/// <summary>Motore di riconoscimento del testo (OCR) di Windows, nella lingua del programma se disponibile.</summary>
public static class Ocr
{
    public static bool HasLanguage(string tag)
    {
        try { return WinOcr.OcrEngine.IsLanguageSupported(new WinGlob.Language(tag)) || WinOcr.OcrEngine.IsLanguageSupported(new WinGlob.Language(tag[..2])); }
        catch (Exception) { return false; }
    }

    public static WinOcr.OcrEngine? CreateEngine()
    {
        try
        {
            return WinOcr.OcrEngine.TryCreateFromLanguage(new WinGlob.Language(L.WindowsTag))
                   ?? WinOcr.OcrEngine.TryCreateFromLanguage(new WinGlob.Language(L.Current))
                   ?? WinOcr.OcrEngine.TryCreateFromUserProfileLanguages();
        }
        catch (Exception) { return null; }
    }
}
