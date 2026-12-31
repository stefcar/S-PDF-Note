using System.Windows;
using System.Windows.Ink;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.Input;
using SPdf.App.Services;
using SPdf.Core;
using SPdf.Core.Annotations;
using SPdf.Core.Settings;

namespace SPdf.App.ViewModels;

/// <summary>Copia/incolla (immagini catturate, oggetti, tratti, testo) e azioni sull'oggetto selezionato.</summary>
public sealed partial class MainViewModel
{
    private const string ClipboardMarker = "S-PDF-OBJ:";

    /// <summary>Ultimo oggetto copiato in S-PDF (gli appunti contengono solo il riferimento).</summary>
    private static PageAnnotation? _clipObject;
    private static string? _clipId;
    private static int _clipPage = -1;
    private int _pasteCount;

    // ================================================================== oggetto selezionato

    public bool HasSelectedObject => IsSelectTool && SelectedAnnotation != null;
    public bool SelectedIsLocked => SelectedAnnotation?.Locked == true;
    public bool SelectedIsImage => SelectedAnnotation is StampAnnotation { Kind: StampKind.Image };
    public bool SelectedCanRotate => SelectedAnnotation is RotatableAnnotation;
    public string LockLabel => SelectedIsLocked ? L.T("Sblocca") : L.T("Blocca");

    private void RaiseSelectedObjectProperties()
    {
        OnPropertyChanged(nameof(HasSelectedObject));
        OnPropertyChanged(nameof(SelectedIsLocked));
        OnPropertyChanged(nameof(SelectedIsImage));
        OnPropertyChanged(nameof(SelectedCanRotate));
        OnPropertyChanged(nameof(LockLabel));
    }

    private IRelayCommand? _toggleLockCommand;
    public IRelayCommand ToggleLockCommand => _toggleLockCommand ??= new RelayCommand(ToggleLock);

    private IRelayCommand? _rotateSelectedCommand;
    public IRelayCommand RotateSelectedCommand => _rotateSelectedCommand ??= new RelayCommand(() => RotateSelected(90));

    private IRelayCommand? _removeBackgroundCommand;
    public IRelayCommand RemoveBackgroundCommand => _removeBackgroundCommand ??= new RelayCommand(RemoveBackground);

    private IRelayCommand? _bringToFrontCommand;
    public IRelayCommand BringToFrontCommand => _bringToFrontCommand ??= new RelayCommand(() => Reorder(true));

    private IRelayCommand? _sendToBackCommand;
    public IRelayCommand SendToBackCommand => _sendToBackCommand ??= new RelayCommand(() => Reorder(false));

    private IRelayCommand? _deleteObjectCommand;
    public IRelayCommand DeleteObjectCommand => _deleteObjectCommand ??= new RelayCommand(() => DeleteSelectedAnnotation());

    private IRelayCommand? _copyCommand;
    public IRelayCommand CopyCommand => _copyCommand ??= new RelayCommand(() => Copy(false));

    private IRelayCommand? _cutCommand;
    public IRelayCommand CutCommand => _cutCommand ??= new RelayCommand(() => Copy(true));

    private IRelayCommand? _pasteCommand;
    public IRelayCommand PasteCommand => _pasteCommand ??= new RelayCommand(Paste);

    private void ToggleLock()
    {
        if (SelectedPage == null || SelectedAnnotation == null || IsReadOnly) return;
        var a = SelectedAnnotation;
        SelectedPage.ChangeAnnotations(() => a.Locked = !a.Locked);
        RaiseSelectedObjectProperties();
        ShowStatus(a.Locked
            ? L.T("Oggetto bloccato: puoi scriverci sopra senza spostarlo")
            : L.T("Oggetto sbloccato"));
    }

    private void RotateSelected(double degrees)
    {
        if (SelectedPage == null || SelectedAnnotation is not RotatableAnnotation s || IsReadOnly) return;
        if (s.Locked)
        {
            ShowStatus(L.T("Oggetto bloccato: sbloccalo per ruotarlo"));
            return;
        }
        SelectedPage.ChangeAnnotations(() =>
        {
            s.Rotation = ((Math.Round(s.Rotation / 90) * 90 + degrees) % 360 + 360) % 360;
            s.Modified = DateTime.Now;
        });
    }

    private void Reorder(bool toFront)
    {
        if (SelectedPage == null || SelectedAnnotation == null || IsReadOnly) return;
        var page = SelectedPage;
        var a = SelectedAnnotation;
        page.ChangeAnnotations(() =>
        {
            page.Annotations.Remove(a);
            if (toFront) page.Annotations.Add(a);
            else page.Annotations.Insert(0, a);
        });
        ShowStatus(toFront ? L.T("Portato in primo piano") : L.T("Portato sullo sfondo"));
    }

    private void RemoveBackground()
    {
        if (_view == null || SelectedPage == null || IsReadOnly) return;
        if (SelectedAnnotation is not StampAnnotation { Kind: StampKind.Image, ImageBase64: { } base64 } s) return;
        if (s.Locked)
        {
            ShowStatus(L.T("Oggetto bloccato: sbloccalo per modificarlo"));
            return;
        }
        var result = _view.AskBackgroundRemoval(base64);
        if (result == null) return;
        SelectedPage.ChangeAnnotations(() =>
        {
            s.ImageBase64 = result;
            s.Modified = DateTime.Now;
        });
        ShowStatus(L.T("Sfondo rimosso"));
    }

    // ================================================================== copia

    /// <summary>Ctrl+C / Ctrl+X: oggetto selezionato, tratti del lazo o testo selezionato.</summary>
    public void Copy(bool cut)
    {
        if (_view == null) return;

        if (IsSelectTool && SelectedAnnotation != null && SelectedPage != null)
        {
            var a = SelectedAnnotation;
            _clipObject = a.Clone();
            _clipId = Guid.NewGuid().ToString("N");
            _clipPage = SelectedPage.Index;
            _pasteCount = 0;
            BitmapSource? image = a is StampAnnotation { Kind: StampKind.Image } st ? ImageTools.Decode(st.ImageBase64) : null;
            _view.SetClipboard(ClipboardMarker + _clipId, image);
            if (cut && !IsReadOnly)
            {
                if (a.Locked)
                {
                    ShowStatus(L.T("Oggetto copiato (è bloccato: non è stato tagliato)"));
                    return;
                }
                DeleteSelectedAnnotation();
                ShowStatus(L.T("Oggetto tagliato"));
            }
            else ShowStatus(L.T("Oggetto copiato"));
            return;
        }

        if (IsLasso && _view.CopyInkSelection(cut && !IsReadOnly))
        {
            ShowStatus(cut ? L.T("Tratti tagliati") : L.T("Tratti copiati"));
            return;
        }

        CopySelectedText();
    }

    // ================================================================== incolla

    /// <summary>
    /// Ctrl+V: un oggetto copiato in S-PDF, tratti, un'immagine (Strumento di cattura, browser, file) o testo,
    /// al centro della parte visibile della pagina corrente.
    /// </summary>
    public void Paste()
    {
        if (_view == null || !HasDocument || Pages.Count == 0) return;
        if (IsReadOnly)
        {
            ShowStatus(L.T("Documento in sola lettura"));
            return;
        }
        var page = Pages[Math.Clamp(CurrentPageIndex, 0, Pages.Count - 1)];
        var center = _view.VisibleCenter(page.Index) ?? new Point(page.WidthPt / 2, page.HeightPt / 2);

        try
        {
            string? text = Clipboard.ContainsText() ? Clipboard.GetText() : null;

            // 1. oggetto di S-PDF
            if (text != null && _clipObject != null && _clipId != null && text == ClipboardMarker + _clipId)
            {
                PasteObject(page, center);
                return;
            }

            // 2. tratti copiati col lazo
            if (Clipboard.ContainsData(StrokeCollection.InkSerializedFormat))
            {
                Tool = ToolKind.Lasso;
                if (_view.PasteInk(page.Index, center))
                {
                    ShowStatus(L.T("Tratti incollati: trascinali dove vuoi"));
                    return;
                }
            }

            // 3. immagine
            if (ImageTools.FromClipboard() is { } image)
            {
                PasteImage(page, center, image);
                return;
            }

            // 4. testo semplice → casella di testo
            if (!string.IsNullOrWhiteSpace(text) && !text.StartsWith(ClipboardMarker, StringComparison.Ordinal))
            {
                PasteText(page, center, text.Trim());
                return;
            }
        }
        catch (Exception ex)
        {
            AppPaths.Log("Incolla fallito: " + ex);
            _view.ShowError(L.T("Impossibile incollare il contenuto degli appunti:\n") + ex.Message);
            return;
        }

        ShowStatus(L.T("Negli appunti non c'è niente da incollare"));
    }

    private void PasteObject(PageViewModel page, Point center)
    {
        var a = _clipObject!.Clone();
        a.Id = Guid.NewGuid().ToString("N");
        a.Locked = false;
        a.Modified = DateTime.Now;
        _pasteCount++;
        // stessa pagina: leggermente spostato per vederlo; altra pagina: al centro della vista
        if (page.Index == _clipPage)
        {
            a.Offset(12 * _pasteCount, 12 * _pasteCount);
        }
        else
        {
            var b = a.Bounds;
            a.Offset(center.X - (b.X + b.Width / 2), center.Y - (b.Y + b.Height / 2));
        }
        AddPasted(page, a);
    }

    private void PasteImage(PageViewModel page, Point center, BitmapSource image)
    {
        // le catture molto grandi vengono ridotte: il PDF resta leggero
        var longest = Math.Max(image.PixelWidth, image.PixelHeight);
        var maxPixels = Math.Clamp(Settings.MaxPastePixels, 600, 8000);
        if (longest > maxPixels)
        {
            var k = (double)maxPixels / longest;
            var scaled = new TransformedBitmap(image, new System.Windows.Media.ScaleTransform(k, k));
            scaled.Freeze();
            image = scaled;
        }
        var base64 = ImageTools.EncodePngBase64(image);

        // dimensione come appariva sullo schermo, entro l'85% della pagina
        var dpi = _view?.DpiScale ?? 1.0;
        var w = image.PixelWidth * 72.0 / 96.0 / dpi;
        var h = image.PixelHeight * 72.0 / 96.0 / dpi;
        var fit = Math.Min(1, Math.Min(page.WidthPt * 0.85 / w, page.HeightPt * 0.85 / h));
        w *= fit;
        h *= fit;

        var stamp = new StampAnnotation
        {
            Kind = StampKind.Image,
            Title = L.T("Immagine incollata"),
            ImageBase64 = base64,
            Rect = new PageRect(center.X - w / 2, center.Y - h / 2, w, h),
            Color = 0xFF1F2B5B,
            Author = UserDisplayName,
            Locked = Settings.AutoLockPasted,
        };
        AddPasted(page, stamp);
        ShowStatus(L.T("Immagine incollata: trascinala, ridimensionala o ruotala. \"Blocca\" per scriverci sopra"));
    }

    private void PasteText(PageViewModel page, Point center, string text)
    {
        if (text.Length > 4000) text = text[..4000];
        var lines = text.Split('\n').Length;
        var size = TextBoxFontSize;
        var w = Math.Min(page.WidthPt * 0.8, Math.Max(120, Math.Min(text.Length, 60) * size * 0.5 + 10));
        var h = Math.Min(page.HeightPt * 0.8, Math.Max(lines, text.Length * size * 0.5 / w + 1) * size * 1.2 + 8);
        var box = new TextBoxAnnotation
        {
            Rect = new PageRect(center.X - w / 2, center.Y - h / 2, w, h),
            Text = text,
            FontSize = size,
            Bold = TextBoxBold,
            Color = _currentColor,
            Author = UserDisplayName,
        };
        AddPasted(page, box);
        ShowStatus(L.T("Testo incollato in una casella"));
    }

    private void AddPasted(PageViewModel page, PageAnnotation a)
    {
        page.ChangeAnnotations(() => page.Annotations.Add(a));
        Tool = ToolKind.Select;
        SelectAnnotation(page, a);
    }
}
