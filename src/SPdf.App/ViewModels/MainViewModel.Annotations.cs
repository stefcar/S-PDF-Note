using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SPdf.App.Ink;
using SPdf.Core;
using SPdf.Core.Annotations;
using SPdf.Core.Ink;
using SPdf.Core.Settings;

namespace SPdf.App.ViewModels;

/// <summary>Modalità dello strumento Testo.</summary>
public enum TextToolMode
{
    Highlight = 0,
    Underline = 1,
    StrikeOut = 2,
    Copy = 3,
}

/// <summary>Timbro o firma nella barra dello strumento Timbro.</summary>
public sealed class StampItem : ObservableObject
{
    public StampTemplate? Template { get; init; }
    public SavedSignature? Signature { get; init; }
    public string Label { get; init; } = "";
    public SolidColorBrush Brush { get; init; } = Brushes.Black;
    public ImageSource? Preview { get; init; }
    public bool CanDelete { get; init; }
    public string Key => Template?.Id ?? Signature?.Id ?? "";

    private bool _isSelected;
    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }
}

public sealed partial class MainViewModel
{
    // ================================================================== strumenti annotazione

    public bool IsAnnotationTool => _tool is ToolKind.Select or ToolKind.Text or ToolKind.Note
        or ToolKind.TextBox or ToolKind.Shape or ToolKind.Stamp or ToolKind.Measure;

    /// <summary>L'InkCanvas riceve l'input solo con gli strumenti di disegno.</summary>
    public bool IsInkInputActive => !IsAnnotationTool;

    public bool IsSelectTool => _tool == ToolKind.Select;
    public bool IsTextTool => _tool == ToolKind.Text;
    public bool IsNoteTool => _tool == ToolKind.Note;
    public bool IsTextBoxTool => _tool == ToolKind.TextBox;
    public bool IsShapeTool => _tool == ToolKind.Shape;
    public bool IsStampTool => _tool == ToolKind.Stamp;
    public bool ShowWidthControls => IsInkTool || IsShapeTool;

    private void RaiseAnnotationToolProperties()
    {
        OnPropertyChanged(nameof(IsAnnotationTool));
        OnPropertyChanged(nameof(IsInkInputActive));
        OnPropertyChanged(nameof(IsSelectTool));
        OnPropertyChanged(nameof(IsTextTool));
        OnPropertyChanged(nameof(IsNoteTool));
        OnPropertyChanged(nameof(IsTextBoxTool));
        OnPropertyChanged(nameof(IsShapeTool));
        OnPropertyChanged(nameof(IsStampTool));
        OnPropertyChanged(nameof(IsMeasureTool));
        OnPropertyChanged(nameof(ShowWidthControls));
        OnPropertyChanged(nameof(ShowPalette));
        RaiseSelectedObjectProperties();
        if (IsStampTool && StampItems.Count == 0) LoadStampItems();
    }

    private (uint Argb, string Name)[] BasePaletteFor(ToolKind tool) => tool switch
    {
        ToolKind.Highlighter or ToolKind.Note => Palettes.Highlighter,
        ToolKind.Laser => Palettes.Laser,
        ToolKind.Text when _textMode == TextToolMode.Highlight => Palettes.Highlighter,
        _ => Palettes.Ink,
    };

    private TextToolMode _textMode = TextToolMode.Highlight;
    public TextToolMode TextMode
    {
        get => _textMode;
        set
        {
            if (!SetProperty(ref _textMode, value)) return;
            if (value != TextToolMode.Copy) Settings.LastMarkup = (MarkupType)(int)value;
            if (_tool == ToolKind.Text)
            {
                // tavolozza adatta: chiara per evidenziare, scura per sottolineare e barrare
                Palette.Clear();
                FillPalette(ToolKind.Text);
                if (Palette.All(p => p.Argb != _currentColor))
                {
                    _currentColor = 0;
                    CurrentColor = value == TextToolMode.Highlight ? 0xFFFFD43B : 0xFFE5484D;
                }
                else
                {
                    foreach (var p in Palette) p.IsSelected = p.Argb == _currentColor;
                }
            }
            ClearTextSelection();
            OnPropertyChanged(nameof(ShowPalette));
            OnPropertyChanged(nameof(ToolHint));
        }
    }

    public ShapeType ShapeKind
    {
        get => Settings.LastShape;
        set
        {
            if (Settings.LastShape == value) return;
            Settings.LastShape = value;
            OnPropertyChanged();
        }
    }

    public bool ShapeFilled
    {
        get => Settings.ShapeFilled;
        set
        {
            if (Settings.ShapeFilled == value) return;
            Settings.ShapeFilled = value;
            OnPropertyChanged();
        }
    }

    public double TextBoxFontSize
    {
        get => Settings.TextBoxFontSize;
        set
        {
            value = Math.Clamp(Math.Round(value), 6, 72);
            if (Math.Abs(Settings.TextBoxFontSize - value) < 0.01) return;
            Settings.TextBoxFontSize = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(TextBoxFontSizeText));
        }
    }

    public string TextBoxFontSizeText => L.T("{0:0} pt", TextBoxFontSize);

    private bool _textBoxBold;
    public bool TextBoxBold
    {
        get => _textBoxBold;
        set => SetProperty(ref _textBoxBold, value);
    }

    // ================================================================== selezione oggetti

    public PageViewModel? SelectedPage { get; private set; }
    public PageAnnotation? SelectedAnnotation { get; private set; }

    public void SelectAnnotation(PageViewModel? page, PageAnnotation? annotation)
    {
        if (ReferenceEquals(SelectedAnnotation, annotation) && ReferenceEquals(SelectedPage, page)) return;
        var oldPage = SelectedPage;
        SelectedPage = annotation == null ? null : page;
        SelectedAnnotation = annotation;
        OnPropertyChanged(nameof(SelectedAnnotation));
        OnPropertyChanged(nameof(SelectedIsMeasure));
        RaiseSelectedObjectProperties();
        oldPage?.RaiseAnnotationsChanged();
        page?.RaiseAnnotationsChanged();
        if (annotation != null && IsSelectTool)
            foreach (var s in Palette) s.IsSelected = s.Argb == annotation.Color;
    }

    /// <summary>Dopo annulla/ripeti gli oggetti sono copie nuove: la selezione non è più valida.</summary>
    public void OnAnnotationsRestored(PageViewModel page)
    {
        if (ReferenceEquals(SelectedPage, page)) SelectAnnotation(null, null);
    }

    public bool DeleteSelectedAnnotation()
    {
        if (SelectedPage == null || SelectedAnnotation == null || IsReadOnly) return false;
        var page = SelectedPage;
        var a = SelectedAnnotation;
        if (a.Locked)
        {
            ShowStatus(L.T("Oggetto bloccato: sbloccalo per eliminarlo"));
            return true;
        }
        SelectAnnotation(null, null);
        page.ChangeAnnotations(() => page.Annotations.Remove(a));
        return true;
    }

    private void RecolorSelectedAnnotation(uint color)
    {
        if (SelectedPage == null || SelectedAnnotation == null || SelectedAnnotation.Locked) return;
        var a = SelectedAnnotation;
        SelectedPage.ChangeAnnotations(() =>
        {
            a.Color = color;
            a.Modified = DateTime.Now;
        });
    }

    // ================================================================== testo

    /// <summary>Riquadri della selezione di testo mostrata (modalità copia).</summary>
    public PageViewModel? TextSelectionPage { get; private set; }
    public IReadOnlyList<PageRect> TextSelectionRects { get; private set; } = Array.Empty<PageRect>();
    public string? SelectedText { get; private set; }

    public IReadOnlyList<TextChar> CharsFor(PageViewModel page)
    {
        if (page.Chars == null && Session != null)
        {
            try { page.Chars = Session.Renderer.GetChars(page.Index); }
            catch (Exception ex)
            {
                AppPaths.Log("Lettura testo fallita: " + ex.Message);
                page.Chars = Array.Empty<TextChar>();
            }
        }
        return page.Chars ?? Array.Empty<TextChar>();
    }

    public void CompleteTextSelection(PageViewModel page, List<PageRect> rects, string text)
    {
        if (rects.Count == 0) return;
        if (_textMode == TextToolMode.Copy || IsReadOnly)
        {
            var old = TextSelectionPage;
            TextSelectionPage = page;
            TextSelectionRects = rects;
            SelectedText = text;
            old?.RaiseAnnotationsChanged();
            page.RaiseAnnotationsChanged();
            CopySelectedText();
            return;
        }

        var markup = new MarkupAnnotation
        {
            Type = (MarkupType)(int)_textMode,
            Rects = rects,
            Text = text,
            Color = _currentColor,
            Author = UserDisplayName,
        };
        page.ChangeAnnotations(() => page.Annotations.Add(markup));
    }

    public bool CopySelectedText()
    {
        if (string.IsNullOrEmpty(SelectedText) || _view == null) return false;
        _view.SetClipboardText(SelectedText);
        ShowStatus(L.T("Testo copiato negli appunti"));
        return true;
    }

    private void ClearTextSelection()
    {
        if (TextSelectionPage == null) return;
        var p = TextSelectionPage;
        TextSelectionPage = null;
        TextSelectionRects = Array.Empty<PageRect>();
        SelectedText = null;
        p.RaiseAnnotationsChanged();
    }

    // ================================================================== creazione oggetti

    public void CreateNote(PageViewModel page, Point at)
    {
        if (_view == null || IsReadOnly) return;
        var text = _view.AskNoteText("");
        if (text == null) return;
        var note = new NoteAnnotation
        {
            X = at.X - NoteAnnotation.IconSize / 2,
            Y = at.Y - NoteAnnotation.IconSize / 2,
            Text = text,
            Color = _currentColor,
            Author = UserDisplayName,
        };
        page.ChangeAnnotations(() => page.Annotations.Add(note));
    }

    public void CreateTextBox(PageViewModel page, PageRect rect)
    {
        if (_view == null || IsReadOnly) return;
        var box = new TextBoxAnnotation
        {
            Rect = rect,
            FontSize = TextBoxFontSize,
            Bold = TextBoxBold,
            Color = _currentColor,
            Author = UserDisplayName,
        };
        if (!_view.EditTextBox(box)) return;
        if (string.IsNullOrWhiteSpace(box.Text)) return;
        TextBoxFontSize = box.FontSize;
        TextBoxBold = box.Bold;
        page.ChangeAnnotations(() => page.Annotations.Add(box));
        SelectIfSelectTool(page, box);
    }

    /// <summary>Prossimo numero dei marcatori numerati nel documento.</summary>
    public int NextMarkerNumber() =>
        Pages.SelectMany(p => p.Annotations.OfType<ShapeAnnotation>())
            .Where(x => x.Type == ShapeType.Marker && int.TryParse(x.Text, out _))
            .Select(x => int.Parse(x.Text!)).DefaultIfEmpty(0).Max() + 1;

    public void CreateShape(PageViewModel page, Point a, Point b)
    {
        if (IsReadOnly) return;
        string? text = null;
        if (ShapeKind == ShapeType.Callout)
        {
            text = _view?.AskText(L.T("Richiamo"), L.T("Testo del richiamo (la freccia punta dove hai iniziato a trascinare)."), "");
            if (string.IsNullOrWhiteSpace(text)) return;
        }
        if (ShapeKind == ShapeType.Marker)
        {
            text = NextMarkerNumber().ToString();
            // trascinare stabilisce la dimensione; un tocco usa quella predefinita
            if ((b - a).Length < 8) b = new Point(a.X + 10, a.Y);
        }
        var shape = new ShapeAnnotation
        {
            Text = text?.Trim(),
            Scale = Settings.MeasureScale,
            Unit = Settings.MeasureUnit,
            Type = ShapeKind,
            X1 = a.X, Y1 = a.Y, X2 = b.X, Y2 = b.Y,
            StrokeWidth = _currentWidth,
            Color = _currentColor,
            Fill = ShapeFilled && ShapeKind is ShapeType.Rectangle or ShapeType.Ellipse or ShapeType.Cloud
                ? (0x40u << 24) | (_currentColor & 0x00FFFFFF)
                : 0,
            Author = UserDisplayName,
        };
        page.ChangeAnnotations(() => page.Annotations.Add(shape));
    }

    public void PlaceStamp(PageViewModel page, Point at)
    {
        if (IsReadOnly) return;
        var item = StampItems.Concat(SignatureItems).FirstOrDefault(i => i.IsSelected);
        if (item == null)
        {
            ShowStatus(L.T("Scegli prima un timbro o una firma nella barra"));
            return;
        }

        StampAnnotation stamp;
        if (item.Signature != null)
        {
            var sig = item.Signature;
            var w = 170.0;
            var h = w / Math.Max(0.2, sig.AspectRatio);
            stamp = new StampAnnotation
            {
                Kind = StampKind.Signature,
                Title = sig.Name,
                Rect = new PageRect(at.X - w / 2, at.Y - h / 2, w, h),
                Strokes = sig.Strokes.Select(CloneStroke).ToList(),
                Color = 0xFF1F2B5B,
                Author = UserDisplayName,
            };
        }
        else
        {
            stamp = item.Template!.CreateAt(at.X, at.Y, UserDisplayName, AppSettings.Current.DateFormat);
        }

        page.ChangeAnnotations(() => page.Annotations.Add(stamp));
        // il timbro appena messo resta selezionato per spostarlo o ridimensionarlo
        Tool = ToolKind.Select;
        SelectAnnotation(page, stamp);
    }

    private void SelectIfSelectTool(PageViewModel page, PageAnnotation a)
    {
        if (IsSelectTool) SelectAnnotation(page, a);
    }

    private static InkStrokeData CloneStroke(InkStrokeData s) => new()
    {
        Kind = s.Kind,
        Color = s.Color,
        Width = s.Width,
        Height = s.Height,
        IgnorePressure = s.IgnorePressure,
        Points = s.Points.ToList(),
    };

    /// <summary>Autore delle annotazioni e nome nei timbri (dalle impostazioni).</summary>
    public static string UserDisplayName =>
        string.IsNullOrWhiteSpace(AppSettings.Current.AuthorName) ? Environment.UserName : AppSettings.Current.AuthorName.Trim();

    /// <summary>Data e ora adesso, nel formato delle impostazioni.</summary>
    public static string NowText => StampTemplate.Format(DateTime.Now, AppSettings.Current.DateFormat);

    /// <summary>Doppio tocco su un oggetto: modifica del testo o della nota.</summary>
    public void EditAnnotation(PageViewModel page, PageAnnotation a)
    {
        if (_view == null || IsReadOnly) return;
        switch (a)
        {
            case ShapeAnnotation { Type: ShapeType.Callout or ShapeType.Marker } sh:
            {
                var text = _view.AskText(sh.Type == ShapeType.Callout ? L.T("Richiamo") : L.T("Marcatore"), "", sh.Text ?? "");
                if (string.IsNullOrWhiteSpace(text) || text == sh.Text) return;
                page.ChangeAnnotations(() => { sh.Text = text.Trim(); sh.Modified = DateTime.Now; });
                break;
            }
            case NoteAnnotation note:
            {
                var text = _view.AskNoteText(note.Text);
                if (text == null || text == note.Text) return;
                page.ChangeAnnotations(() => { note.Text = text; note.Modified = DateTime.Now; });
                break;
            }
            case TextBoxAnnotation box:
            {
                var before = page.Snapshot();
                var copy = (TextBoxAnnotation)box.Clone();
                if (!_view.EditTextBox(copy)) return;
                box.Text = copy.Text;
                box.FontSize = copy.FontSize;
                box.Bold = copy.Bold;
                box.Modified = DateTime.Now;
                page.CommitAnnotations(before);
                break;
            }
            case MarkupAnnotation m when !string.IsNullOrEmpty(m.Text):
                _view.SetClipboardText(m.Text);
                ShowStatus(L.T("Testo copiato negli appunti"));
                break;
        }
    }

    // ================================================================== timbri e firme

    public ObservableCollection<StampItem> StampItems { get; } = new();
    public ObservableCollection<StampItem> SignatureItems { get; } = new();
    public SignatureStore SignatureLibrary { get; } = new();

    public bool SignaturesLocked => SignatureLibrary.Exists && !SignatureLibrary.IsUnlocked;

    private IRelayCommand<StampItem>? _selectStampCommand;
    public IRelayCommand<StampItem> SelectStampCommand => _selectStampCommand ??= new RelayCommand<StampItem>(item =>
    {
        if (item == null) return;
        foreach (var i in StampItems.Concat(SignatureItems)) i.IsSelected = ReferenceEquals(i, item);
        Settings.LastStampId = item.Key;
    });

    private IRelayCommand<StampItem>? _deleteStampCommand;
    public IRelayCommand<StampItem> DeleteStampCommand => _deleteStampCommand ??= new RelayCommand<StampItem>(DeleteStampItem);

    private IRelayCommand? _addTextStampCommand;
    public IRelayCommand AddTextStampCommand => _addTextStampCommand ??= new RelayCommand(AddTextStamp);

    private IRelayCommand? _addImageStampCommand;
    public IRelayCommand AddImageStampCommand => _addImageStampCommand ??= new RelayCommand(AddImageStamp);

    private IRelayCommand? _addSignatureCommand;
    public IRelayCommand AddSignatureCommand => _addSignatureCommand ??= new RelayCommand(AddSignature);

    private IRelayCommand? _unlockSignaturesCommand;
    public IRelayCommand UnlockSignaturesCommand => _unlockSignaturesCommand ??= new RelayCommand(() => EnsureSignaturesUnlocked());

    private void LoadStampItems()
    {
        StampItems.Clear();
        foreach (var t in StampTemplate.Standard().Concat(Settings.CustomStamps))
            StampItems.Add(MakeStampItem(t));
        RefreshSignatureItems();

        var selected = StampItems.Concat(SignatureItems).FirstOrDefault(i => i.Key == Settings.LastStampId)
                       ?? StampItems.FirstOrDefault();
        if (selected != null) selected.IsSelected = true;
    }

    private static StampItem MakeStampItem(StampTemplate t)
    {
        var brush = new SolidColorBrush(InkTools.ToColor(t.Color));
        brush.Freeze();
        return new StampItem
        {
            Template = t,
            Label = t.Kind == StampKind.Image ? L.T("Immagine") : t.Title,
            Brush = brush,
            Preview = t.Kind == StampKind.Image ? DecodeImage(t.ImageBase64) : null,
            CanDelete = !t.BuiltIn,
        };
    }

    public static ImageSource? DecodeImage(string? base64)
    {
        if (string.IsNullOrEmpty(base64)) return null;
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = new MemoryStream(Convert.FromBase64String(base64));
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    internal void RefreshSignatureItems()
    {
        SignatureItems.Clear();
        if (SignatureLibrary.IsUnlocked)
        {
            var brush = new SolidColorBrush(Color.FromRgb(0x1F, 0x2B, 0x5B));
            brush.Freeze();
            foreach (var s in SignatureLibrary.Signatures)
                SignatureItems.Add(new StampItem { Signature = s, Label = s.Name, Brush = brush, CanDelete = true });
        }
        OnPropertyChanged(nameof(SignaturesLocked));
    }

    private void AddTextStamp()
    {
        var template = _view?.AskTextStamp();
        if (template == null) return;
        Settings.CustomStamps.Add(template);
        Settings.Save();
        var item = MakeStampItem(template);
        StampItems.Add(item);
        SelectStampCommand.Execute(item);
    }

    private void AddImageStamp()
    {
        var path = _view?.AskImageFile();
        if (path == null) return;
        try
        {
            var bytes = File.ReadAllBytes(path);
            if (bytes.Length > 4 * 1024 * 1024)
            {
                _view!.ShowError(L.T("L'immagine è troppo grande (massimo 4 MB)."));
                return;
            }
            var base64 = Convert.ToBase64String(bytes);
            if (DecodeImage(base64) is not BitmapSource bmp) throw new InvalidDataException();
            var w = 140.0;
            var h = w * bmp.PixelHeight / Math.Max(1, bmp.PixelWidth);
            var template = new StampTemplate
            {
                Kind = StampKind.Image,
                Title = Path.GetFileNameWithoutExtension(path),
                ImageBase64 = base64,
                Width = w,
                Height = h,
                Color = 0xFF1F2B5B,
            };
            Settings.CustomStamps.Add(template);
            Settings.Save();
            var item = MakeStampItem(template);
            StampItems.Add(item);
            SelectStampCommand.Execute(item);
        }
        catch
        {
            _view!.ShowError(L.T("Immagine non valida. Usa un file PNG o JPG."));
        }
    }

    private void DeleteStampItem(StampItem? item)
    {
        if (item == null || !item.CanDelete || _view == null) return;
        if (_view.Ask(L.T("Eliminare \"{0}\" dalla libreria?", item.Label), MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        if (item.Template != null)
        {
            Settings.CustomStamps.RemoveAll(t => t.Id == item.Template.Id);
            Settings.Save();
            StampItems.Remove(item);
        }
        else if (item.Signature != null && SignatureLibrary.IsUnlocked)
        {
            SignatureLibrary.Signatures.RemoveAll(s => s.Id == item.Signature.Id);
            SignatureLibrary.Save();
            SignatureItems.Remove(item);
        }
    }

    /// <summary>Crea o sblocca la libreria delle firme chiedendo la password.</summary>
    internal bool EnsureSignaturesUnlocked()
    {
        if (_view == null) return false;
        if (SignatureLibrary.IsUnlocked) return true;
        try
        {
            if (!SignatureLibrary.Exists)
            {
                var pwd = _view.AskNewSignaturePassword();
                if (pwd == null) return false;
                SignatureLibrary.Create(pwd);
            }
            else
            {
                var wrong = false;
                while (true)
                {
                    var pwd = _view.AskSignaturePassword(wrong);
                    if (pwd == null) return false;
                    if (SignatureLibrary.Unlock(pwd)) break;
                    wrong = true;
                }
            }
        }
        catch (Exception ex)
        {
            AppPaths.Log("Libreria firme: " + ex);
            _view.ShowError(L.T("Impossibile aprire la libreria delle firme:\n") + ex.Message);
            return false;
        }
        RefreshSignatureItems();
        return true;
    }

    private void AddSignature()
    {
        if (_view == null || !EnsureSignaturesUnlocked()) return;
        var sig = _view.AskNewSignature();
        if (sig == null) return;
        SignatureLibrary.Signatures.Add(sig);
        SignatureLibrary.Save();
        RefreshSignatureItems();
        var item = SignatureItems.FirstOrDefault(i => i.Signature?.Id == sig.Id);
        if (item != null) SelectStampCommand.Execute(item);
    }

    // ================================================================== messaggi di stato

    private string _statusMessage = "";
    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    private DispatcherTimer? _statusTimer;

    public void ShowStatus(string message)
    {
        StatusMessage = L.Translate(message);
        _statusTimer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _statusTimer.Stop();
        _statusTimer.Tick -= OnStatusTimer;
        _statusTimer.Tick += OnStatusTimer;
        _statusTimer.Start();
    }

    private void OnStatusTimer(object? sender, EventArgs e)
    {
        _statusTimer?.Stop();
        StatusMessage = "";
    }
}
