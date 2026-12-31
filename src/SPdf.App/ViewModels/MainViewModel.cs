using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SPdf.App.Ink;
using SPdf.App.Services;
using SPdf.Core;
using SPdf.Core.Annotations;
using SPdf.Core.Documents;
using SPdf.Core.Ink;
using SPdf.Core.Settings;
using SPdf.Rendering;
using SPdf.Writer;

namespace SPdf.App.ViewModels;

public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    public const double MinZoom = 0.25;
    public const double MaxZoom = 6.0;
    private const double PointsToDip = 96.0 / 72.0;

    private readonly IPdfRenderer _renderer = new PdfiumRenderer();
    private readonly IPdfDocumentStore _store = new PdfDocumentStore();
    private readonly RenderService _renderService;
    private readonly DispatcherTimer _zoomDebounce;
    private readonly DispatcherTimer _recoveryTimer;
    private readonly HashSet<PageViewModel> _realized = new();
    private readonly LinkedList<PageViewModel> _recentlyHidden = new();
    private IMainView? _view;

    public AppSettings Settings { get; }
    public UndoManager Undo { get; } = new();
    public ObservableCollection<PageViewModel> Pages { get; } = new();
    public ObservableCollection<ColorSwatch> Palette { get; } = new();
    public ObservableCollection<WidthPreset> WidthPresets { get; } = new();
    public ObservableCollection<string> RecentFiles { get; } = new();

    public DocumentSession? Session { get; private set; }

    public MainViewModel(AppSettings settings, Dispatcher dispatcher)
    {
        Settings = settings;
        if (string.IsNullOrWhiteSpace(settings.AuthorName))
        {
            settings.AuthorName = Services.UserIdentity.DetectFullName();
            settings.AuthorInitials = Services.UserIdentity.InitialsOf(settings.AuthorName);
            settings.Save();
        }
        ApplyPenSettings();
        _renderService = new RenderService(dispatcher);
        foreach (var f in settings.RecentFiles) RecentFiles.Add(f);

        _penOnly = settings.PenOnly;
        _showThumbnails = settings.ShowThumbnails;
        _eraserMode = settings.EraserMode;
        _eraserSize = settings.EraserSize;

        _zoomDebounce = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromMilliseconds(180) };
        _zoomDebounce.Tick += (_, _) => { _zoomDebounce.Stop(); RefreshRealizedRenders(); };

        _recoveryTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromSeconds(Math.Clamp(settings.RecoveryIntervalSeconds, 15, 900)) };
        _recoveryTimer.Tick += (_, _) => SaveRecoverySnapshot();
        _recoveryTimer.Start();

        OpenCommand = new AsyncRelayCommand(OpenAsync);
        OpenRecentCommand = new AsyncRelayCommand<string>(p => p != null ? OpenFromUserAsync(p) : Task.CompletedTask);
        NewCommand = new AsyncRelayCommand(NewDocumentAsync);
        SaveCommand = new AsyncRelayCommand(() => SaveAsync(false), () => HasDocument);
        SaveAsCommand = new AsyncRelayCommand(() => SaveAsync(true), () => HasDocument);
        CloseCommand = new RelayCommand(() => CloseDocument(), () => HasDocument);
        UndoCommand = new RelayCommand(() => { _view?.ClearSelection(); Undo.Undo(); }, () => Undo.CanUndo);
        RedoCommand = new RelayCommand(() => { _view?.ClearSelection(); Undo.Redo(); }, () => Undo.CanRedo);
        ZoomInCommand = new RelayCommand(() => SetZoom(NextZoomStep(+1)), () => HasDocument);
        ZoomOutCommand = new RelayCommand(() => SetZoom(NextZoomStep(-1)), () => HasDocument);
        FitWidthCommand = new RelayCommand(FitWidth, () => HasDocument);
        FitPageCommand = new RelayCommand(FitPage, () => HasDocument);
        ActualSizeCommand = new RelayCommand(() => SetZoom(1.0), () => HasDocument);
        AddPageCommand = new AsyncRelayCommand(AddPageAsync, () => HasDocument && !IsReadOnly);
        NextPageCommand = new RelayCommand(() => GoToPage(CurrentPageIndex + 1), () => HasDocument);
        PrevPageCommand = new RelayCommand(() => GoToPage(CurrentPageIndex - 1), () => HasDocument);
        GoToPageCommand = new RelayCommand<object>(p =>
        {
            if (p is int i) GoToPage(i);
            else if (p is string s && int.TryParse(s, out var n)) GoToPage(n - 1);
        });
        SelectToolCommand = new RelayCommand<object>(p => { if (p is ToolKind t) Tool = t; });
        SelectColorCommand = new RelayCommand<ColorSwatch>(SelectColor);
        SelectWidthCommand = new RelayCommand<WidthPreset>(p => { if (p != null) CurrentWidth = p.Width; });
        SearchCommand = new RelayCommand(() => Search(forward: true), () => HasDocument);
        SearchPrevCommand = new RelayCommand(() => Search(forward: false), () => HasDocument);
        ClearSearchCommand = new RelayCommand(ClearSearch);
        ToggleThumbnailsCommand = new RelayCommand(() => ShowThumbnails = !ShowThumbnails);
        DeleteSelectionCommand = new RelayCommand(() => _view?.DeleteSelection());

        Undo.Changed += (_, _) =>
        {
            UndoCommand.NotifyCanExecuteChanged();
            RedoCommand.NotifyCanExecuteChanged();
        };

        _textMode = (TextToolMode)(int)settings.LastMarkup;
        _tool = settings.LastTool == ToolKind.Lasso || settings.LastTool == ToolKind.Eraser ? ToolKind.Ballpoint : settings.LastTool;
        ApplyTool(_tool);
        EnsureDocumentHooks();
        EnsureFavorites();
        InitLaser();
        { RefreshRecentNotebooks(); RefreshNotebookBrowser(); }
        PropertyChanged += (_, e) =>
        {
            // tornando alla schermata iniziale l'elenco si aggiorna (es. dopo aver salvato un quaderno)
            if (e.PropertyName == nameof(HasDocument) && !HasDocument) { RefreshRecentNotebooks(); RefreshNotebookBrowser(); }
        };
    }

    public void AttachView(IMainView view) => _view = view;

    /// <summary>Applica le impostazioni della penna (pressione, levigatura).</summary>
    public void ApplyPenSettings()
    {
        SpdfDynamicRenderer.PressureCurve = Math.Clamp(Settings.PressureCurve, 0.3, 3.0);
        SpdfInkCanvas.Smoothing = Math.Clamp(Settings.Smoothing, 0, 2);
        SpdfDynamicRenderer.BarrelSuppresses = Settings.BarrelAction != BarrelAction.None;
        SpdfInkCanvas.RecognizeShapes = Settings.RecognizeShapes;
    }

    /// <summary>Dimensione dell'indicatore della penna (vedi AppSettings.PointerSize).</summary>
    public int PointerSize => Math.Clamp(Settings.PointerSize, 0, 4);

    /// <summary>Dopo la finestra Impostazioni: aggiorna ciò che dipende dalle impostazioni.</summary>
    public void SettingsChanged()
    {
        ApplyPenSettings();
        _recoveryTimer.Interval = TimeSpan.FromSeconds(Math.Clamp(Settings.RecoveryIntervalSeconds, 15, 900));
        if (_penOnly != Settings.PenOnly) PenOnly = Settings.PenOnly;
        if (_showThumbnails != Settings.ShowThumbnails) ShowThumbnails = Settings.ShowThumbnails;
        var max = Math.Clamp(Settings.RecentCount, 1, 30);
        while (RecentFiles.Count > max) RecentFiles.RemoveAt(RecentFiles.Count - 1);
        while (Settings.RecentFiles.Count > max) Settings.RecentFiles.RemoveAt(Settings.RecentFiles.Count - 1);
        OnPropertyChanged(nameof(EditingModeInverted));
        OnPropertyChanged(nameof(PointerSize));
        { RefreshRecentNotebooks(); RefreshNotebookBrowser(); }
        Settings.Save();
    }

    // ================================================================== comandi

    public IAsyncRelayCommand OpenCommand { get; }
    public IAsyncRelayCommand<string> OpenRecentCommand { get; }
    public IAsyncRelayCommand NewCommand { get; }
    public IAsyncRelayCommand SaveCommand { get; }
    public IAsyncRelayCommand SaveAsCommand { get; }
    public IRelayCommand CloseCommand { get; }
    public IRelayCommand UndoCommand { get; }
    public IRelayCommand RedoCommand { get; }
    public IRelayCommand ZoomInCommand { get; }
    public IRelayCommand ZoomOutCommand { get; }
    public IRelayCommand FitWidthCommand { get; }
    public IRelayCommand FitPageCommand { get; }
    public IRelayCommand ActualSizeCommand { get; }
    public IAsyncRelayCommand AddPageCommand { get; }
    public IRelayCommand NextPageCommand { get; }
    public IRelayCommand PrevPageCommand { get; }
    public IRelayCommand<object> GoToPageCommand { get; }
    public IRelayCommand<object> SelectToolCommand { get; }
    public IRelayCommand<ColorSwatch> SelectColorCommand { get; }
    public IRelayCommand<WidthPreset> SelectWidthCommand { get; }
    public IRelayCommand SearchCommand { get; }
    public IRelayCommand SearchPrevCommand { get; }
    public IRelayCommand ClearSearchCommand { get; }
    public IRelayCommand ToggleThumbnailsCommand { get; }
    public IRelayCommand DeleteSelectionCommand { get; }

    private void RefreshCommands()
    {
        SaveCommand.NotifyCanExecuteChanged();
        SaveAsCommand.NotifyCanExecuteChanged();
        CloseCommand.NotifyCanExecuteChanged();
        ZoomInCommand.NotifyCanExecuteChanged();
        ZoomOutCommand.NotifyCanExecuteChanged();
        FitWidthCommand.NotifyCanExecuteChanged();
        FitPageCommand.NotifyCanExecuteChanged();
        ActualSizeCommand.NotifyCanExecuteChanged();
        AddPageCommand.NotifyCanExecuteChanged();
        NextPageCommand.NotifyCanExecuteChanged();
        PrevPageCommand.NotifyCanExecuteChanged();
        SearchCommand.NotifyCanExecuteChanged();
        SearchPrevCommand.NotifyCanExecuteChanged();
    }

    // ================================================================== stato documento

    public bool HasDocument => Session != null;
    public bool IsReadOnly => Session?.ReadOnly ?? false;
    public string? ReadOnlyReason => Session?.ReadOnlyReason;
    public bool HasSignatures => Session?.HasSignatures ?? false;
    public string DocumentName => Session?.DisplayName ?? "";
    public int PageCount => Pages.Count;

    public string Title => Session == null
        ? L.T("S-PDF Note")
        : L.T("{0}{1} — S-PDF Note", (IsDirty ? "• " : ""), Session.DisplayName);

    private bool _isDirty;
    public bool IsDirty
    {
        get => _isDirty;
        private set
        {
            if (SetProperty(ref _isDirty, value)) OnPropertyChanged(nameof(Title));
        }
    }

    public void MarkDirty()
    {
        if (Session != null) IsDirty = true;
    }

    private bool _isBusy;
    public bool IsBusy
    {
        get => _isBusy;
        private set => SetProperty(ref _isBusy, value);
    }

    private string _busyText = "";
    public string BusyText
    {
        get => _busyText;
        private set => SetProperty(ref _busyText, value);
    }

    private void RaiseDocumentProperties()
    {
        OnPropertyChanged(nameof(HasDocument));
        OnPropertyChanged(nameof(IsReadOnly));
        OnPropertyChanged(nameof(ReadOnlyReason));
        OnPropertyChanged(nameof(HasSignatures));
        OnPropertyChanged(nameof(DocumentName));
        OnPropertyChanged(nameof(PageCount));
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(EditingMode));
        OnPropertyChanged(nameof(EditingModeInverted));
        OnPropertyChanged(nameof(ShowThumbnailPanel));
        OnPropertyChanged(nameof(IsFromP7m));
        OnPropertyChanged(nameof(P7mBadge));
        RefreshCommands();
    }

    // ================================================================== zoom e pagine

    private double _zoom = 1.0;
    public double Zoom
    {
        get => _zoom;
        private set
        {
            value = Math.Clamp(value, MinZoom, MaxZoom);
            if (SetProperty(ref _zoom, value))
            {
                OnPropertyChanged(nameof(DisplayScale));
                OnPropertyChanged(nameof(ZoomText));
                _zoomDebounce.Stop();
                _zoomDebounce.Start();
            }
        }
    }

    /// <summary>Scala da punti PDF a DIP applicata alle pagine.</summary>
    public double DisplayScale => _zoom * PointsToDip;

    public string ZoomText => $"{Math.Round(_zoom * 100)}%";

    /// <summary>Evento per la vista: lo zoom sta per cambiare (per mantenere la posizione di scorrimento).</summary>
    public event Action<double, double>? ZoomChanging;

    public void SetZoom(double zoom)
    {
        var old = _zoom;
        var clamped = Math.Clamp(zoom, MinZoom, MaxZoom);
        if (Math.Abs(clamped - old) < 0.0001) return;
        ZoomChanging?.Invoke(old, clamped);
        Zoom = clamped;
    }

    private static readonly double[] ZoomSteps = { 0.25, 0.33, 0.5, 0.67, 0.75, 0.9, 1.0, 1.1, 1.25, 1.5, 1.75, 2.0, 2.5, 3.0, 4.0, 5.0, 6.0 };

    private double NextZoomStep(int direction)
    {
        if (direction > 0)
            return ZoomSteps.FirstOrDefault(z => z > _zoom + 0.001, MaxZoom);
        return ZoomSteps.LastOrDefault(z => z < _zoom - 0.001, MinZoom);
    }

    private void FitWidth()
    {
        if (_view == null || Pages.Count == 0) return;
        var maxW = Pages.Max(p => p.WidthPt);
        SetZoom((_view.ViewportWidth - 48) / (maxW * PointsToDip));
    }

    private void FitPage()
    {
        if (_view == null || Pages.Count == 0) return;
        var p = Pages[Math.Clamp(CurrentPageIndex, 0, Pages.Count - 1)];
        var zw = (_view.ViewportWidth - 48) / (p.WidthPt * PointsToDip);
        var zh = (_view.ViewportHeight - 32) / (p.HeightPt * PointsToDip);
        SetZoom(Math.Min(zw, zh));
        GoToPage(p.Index);
    }

    private int _currentPageIndex;
    public int CurrentPageIndex
    {
        get => _currentPageIndex;
        set
        {
            if (Pages.Count == 0) value = 0;
            else value = Math.Clamp(value, 0, Pages.Count - 1);
            var old = _currentPageIndex;
            if (SetProperty(ref _currentPageIndex, value))
            {
                if (old >= 0 && old < Pages.Count) Pages[old].IsCurrent = false;
                OnPropertyChanged(nameof(CurrentPageNumber));
            }
            if (value < Pages.Count) Pages[value].IsCurrent = true;
        }
    }

    public int CurrentPageNumber => Pages.Count == 0 ? 0 : _currentPageIndex + 1;

    public void GoToPage(int index)
    {
        if (Pages.Count == 0) return;
        index = Math.Clamp(index, 0, Pages.Count - 1);
        CurrentPageIndex = index;
        _view?.ScrollToPage(index);
    }

    private bool _showThumbnails;
    public bool ShowThumbnails
    {
        get => _showThumbnails;
        set
        {
            if (SetProperty(ref _showThumbnails, value))
            {
                Settings.ShowThumbnails = value;
                OnPropertyChanged(nameof(ShowThumbnailPanel));
            }
        }
    }

    public bool ShowThumbnailPanel => _showThumbnails && HasDocument;

    // ================================================================== disegno delle pagine

    private int _renderTokenSeed;

    /// <summary>Chiamato dalla vista quando una pagina entra o esce dall'area visibile.</summary>
    public void SetRealized(PageViewModel page, bool realized)
    {
        if (realized)
        {
            _realized.Add(page);
            _recentlyHidden.Remove(page);
            EnsureRendered(page);
        }
        else
        {
            _realized.Remove(page);
            _renderService.Cancel(page);
            _recentlyHidden.Remove(page);
            _recentlyHidden.AddLast(page);
            // tiene in memoria le ultime 16 pagine uscite dalla vista
            while (_recentlyHidden.Count > 16)
            {
                var old = _recentlyHidden.First!.Value;
                _recentlyHidden.RemoveFirst();
                if (!_realized.Contains(old)) old.ReleaseBitmap();
            }
        }
    }

    private double PixelsPerPoint => DisplayScale * (_view?.DpiScale ?? 1.0);

    public void EnsureRendered(PageViewModel page)
    {
        var target = PixelsPerPoint;
        if (page.Bitmap != null && Math.Abs(page.RenderedScale - target) / target < 0.02) return;
        page.RenderToken = ++_renderTokenSeed;
        _renderService.RequestPage(page, target, page.RenderToken);
    }

    public void RequestThumbnail(PageViewModel page)
    {
        if (page.Thumbnail != null) return;
        var px = (int)Math.Ceiling(120 * (_view?.DpiScale ?? 1.0));
        _renderService.RequestThumbnail(page, px);
    }

    private void RefreshRealizedRenders()
    {
        foreach (var p in _realized.OrderBy(p => Math.Abs(p.Index - CurrentPageIndex)).Reverse())
            EnsureRendered(p);
        // le pagine fuori vista a scala diversa vengono ridisegnate quando tornano visibili
        foreach (var p in _recentlyHidden) p.ReleaseBitmap();
        _recentlyHidden.Clear();
    }

    /// <summary>Da chiamare quando cambia la scala DPI del monitor.</summary>
    public void OnDpiChanged() => RefreshRealizedRenders();

    // ================================================================== strumenti

    private ToolKind _tool;
    public ToolKind Tool
    {
        get => _tool;
        set
        {
            if (_tool == value) return;
            StoreToolState();
            _tool = value;
            if (value != ToolKind.Lasso) _view?.ClearSelection();
            if (value != ToolKind.Select) SelectAnnotation(null, null);
            ClearTextSelection();
            ApplyTool(value);
            OnPropertyChanged();
            if (value != ToolKind.Eraser && value != ToolKind.Lasso && value != ToolKind.Hand && value != ToolKind.Laser)
                Settings.LastTool = value;
        }
    }

    public bool IsInkTool => InkTools.IsInkTool(_tool);
    public bool IsEraser => _tool == ToolKind.Eraser;
    public bool IsLasso => _tool == ToolKind.Lasso;
    public bool IsHand => _tool == ToolKind.Hand;
    public bool IsLaserTool => _tool == ToolKind.Laser;
    public bool ShowPalette => IsInkTool || IsLaserTool || IsLasso || IsSelectTool || IsNoteTool || IsTextBoxTool || IsShapeTool || IsMeasureTool
                               || (IsTextTool && TextMode != TextToolMode.Copy);

    private uint _currentColor;
    public uint CurrentColor
    {
        get => _currentColor;
        private set
        {
            if (SetProperty(ref _currentColor, value))
            {
                if (_tool == ToolKind.Laser) LaserPointer.LaserColor = value;
                foreach (var s in Palette) s.IsSelected = s.Argb == value;
                UpdateDrawingAttributes();
            }
        }
    }

    private double _currentWidth = 1.6;
    public double CurrentWidth
    {
        get => _currentWidth;
        set
        {
            value = Math.Clamp(Math.Round(value, 2), 0.25, 40);
            if (SetProperty(ref _currentWidth, value))
            {
                foreach (var w in WidthPresets) w.IsSelected = Math.Abs(w.Width - value) < 0.01;
                OnPropertyChanged(nameof(CurrentWidthText));
                UpdateDrawingAttributes();
                if (IsLasso) _view?.ApplyToSelection(null, value);
            }
        }
    }

    public string CurrentWidthText => _currentWidth.ToString("0.##") + " pt";

    public double WidthMaximum => _tool == ToolKind.Highlighter ? 40 : _tool == ToolKind.Marker ? 20 : 12;

    private DrawingAttributes _drawingAttributes = new();
    public DrawingAttributes DrawingAttributes
    {
        get => _drawingAttributes;
        private set => SetProperty(ref _drawingAttributes, value);
    }

    public InkCanvasEditingMode EditingMode
    {
        get
        {
            if (Session == null || IsReadOnly) return InkCanvasEditingMode.None;
            return _tool switch
            {
                ToolKind.Hand => InkCanvasEditingMode.None,
                ToolKind.Eraser => _eraserMode == EraserMode.Point && EraserFilter == EraserFilter.All ? InkCanvasEditingMode.EraseByPoint : InkCanvasEditingMode.EraseByStroke,
                ToolKind.Lasso => InkCanvasEditingMode.Select,
                _ when InkTools.IsInkTool(_tool) => InkCanvasEditingMode.Ink,
                _ => InkCanvasEditingMode.None,
            };
        }
    }

    /// <summary>Modalità con il lato gomma della penna.</summary>
    public InkCanvasEditingMode EditingModeInverted =>
        IsReadOnly ? InkCanvasEditingMode.None
        : !Settings.EraserEnd ? EditingMode
        : _eraserMode == EraserMode.Point && EraserFilter == EraserFilter.All ? InkCanvasEditingMode.EraseByPoint : InkCanvasEditingMode.EraseByStroke;

    private EraserMode _eraserMode;
    public EraserMode EraserMode
    {
        get => _eraserMode;
        set
        {
            if (SetProperty(ref _eraserMode, value))
            {
                Settings.EraserMode = value;
                OnPropertyChanged(nameof(EditingMode));
                OnPropertyChanged(nameof(EditingModeInverted));
                OnPropertyChanged(nameof(IsPointEraser));
                OnPropertyChanged(nameof(IsStrokeEraser));
            }
        }
    }

    public bool IsPointEraser
    {
        get => _eraserMode == EraserMode.Point;
        set { if (value) EraserMode = EraserMode.Point; }
    }

    public bool IsStrokeEraser
    {
        get => _eraserMode == EraserMode.Stroke;
        set { if (value) EraserMode = EraserMode.Stroke; }
    }

    private double _eraserSize;
    public double EraserSize
    {
        get => _eraserSize;
        set
        {
            value = Math.Clamp(Math.Round(value), 4, 60);
            if (SetProperty(ref _eraserSize, value))
            {
                Settings.EraserSize = value;
                OnPropertyChanged(nameof(EraserSizeText));
            }
        }
    }

    public string EraserSizeText => L.T("{0:0} pt", _eraserSize);

    private bool _penOnly;
    /// <summary>Solo la penna disegna; il tocco del dito scorre la pagina.</summary>
    public bool PenOnly
    {
        get => _penOnly;
        set
        {
            if (SetProperty(ref _penOnly, value)) Settings.PenOnly = value;
        }
    }

    public string ToolHint => _tool switch
    {
        ToolKind.Hand => L.T("Trascina per scorrere il documento. Ctrl + rotellina per lo zoom."),
        ToolKind.Laser => L.T("Puntatore laser: non scrive nel documento. Tieni premuto per tracciare una scia che poi svanisce."),
        ToolKind.Lasso => L.T("Circonda i tratti per selezionarli: trascinali, ridimensionali o cambia colore. Canc li elimina."),
        ToolKind.Line => L.T("Traccia una linea: viene raddrizzata al rilascio. Vicino a 0°, 45° o 90° si aggancia da sola."),
        ToolKind.Eraser => L.T("Il retro della Surface Pen funziona sempre da gomma, con qualsiasi strumento."),
        ToolKind.Select => L.T("Tocca un oggetto per selezionarlo: trascinalo, ridimensionalo dall'angolo, cambia colore. Doppio tocco per modificarlo, Canc per eliminarlo."),
        ToolKind.Text => TextMode == TextToolMode.Copy
            ? L.T("Trascina sul testo per selezionarlo: viene copiato negli appunti.")
            : L.T("Trascina sul testo da evidenziare, sottolineare o barrare."),
        ToolKind.Note => L.T("Tocca la pagina dove vuoi la nota."),
        ToolKind.TextBox => L.T("Trascina per disegnare la casella (o tocca per una casella standard), poi scrivi il testo."),
        ToolKind.Shape => L.T("Trascina per disegnare la forma."),
        ToolKind.Stamp => L.T("Scegli un timbro o una firma, poi tocca la pagina dove apporlo."),
        ToolKind.Measure => MeasureHint,
        _ => L.T("Linea dritta: tieni premuto il tasto della penna (o Maiusc) mentre tracci."),
    };

    private static bool HasColorState(ToolKind t) =>
        InkTools.IsInkTool(t) || t is ToolKind.Text or ToolKind.Note or ToolKind.TextBox or ToolKind.Shape or ToolKind.Measure or ToolKind.Laser;

    private static bool HasWidthState(ToolKind t) => InkTools.IsInkTool(t) || t == ToolKind.Shape;

    private void StoreToolState()
    {
        if (!HasColorState(_tool)) return;
        if (!Settings.Tools.TryGetValue(_tool, out var st))
            Settings.Tools[_tool] = st = new ToolState();
        st.Color = _currentColor;
        st.Width = _currentWidth;
    }

    private void ApplyTool(ToolKind tool)
    {
        // Tavolozza e spessori dello strumento
        Palette.Clear();
        WidthPresets.Clear();
        FillPalette(tool);

        // il massimo dello slider va aggiornato prima dello spessore, altrimenti lo slider lo limiterebbe
        OnPropertyChanged(nameof(WidthMaximum));

        if (HasColorState(tool))
        {
            if (HasWidthState(tool))
            {
                var max = Palettes.WidthsFor(tool).Max();
                foreach (var w in Palettes.WidthsFor(tool)) WidthPresets.Add(new WidthPreset(w, max));
            }

            var st = Settings.Tools.TryGetValue(tool, out var s) ? s : AppSettings.DefaultTools()[tool];
            _currentColor = 0; // forza l'aggiornamento della selezione
            CurrentColor = st.Color;
            if (HasWidthState(tool))
            {
                _currentWidth = -1;
                CurrentWidth = st.Width;
            }
        }
        else
        {
            foreach (var sw in Palette) sw.IsSelected = false;
        }

        UpdateDrawingAttributes();
        OnPropertyChanged(nameof(IsInkTool));
        OnPropertyChanged(nameof(IsEraser));
        OnPropertyChanged(nameof(IsLasso));
        OnPropertyChanged(nameof(IsHand));
        OnPropertyChanged(nameof(IsLaserTool));
        OnPropertyChanged(nameof(ShowPalette));
        OnPropertyChanged(nameof(EditingMode));
        OnPropertyChanged(nameof(ToolHint));
        RaiseAnnotationToolProperties();
    }

    private void UpdateDrawingAttributes()
    {
        if (!InkTools.IsInkTool(_tool)) return;
        DrawingAttributes = InkTools.ForTool(_tool, _currentColor, _currentWidth);
    }

    private void SelectColor(ColorSwatch? swatch)
    {
        if (swatch == null) return;
        if (IsLasso)
        {
            foreach (var s in Palette) s.IsSelected = s == swatch;
            _view?.ApplyToSelection(swatch.Argb, null);
            return;
        }
        if (IsSelectTool)
        {
            foreach (var s in Palette) s.IsSelected = s == swatch;
            RecolorSelectedAnnotation(swatch.Argb);
            return;
        }
        CurrentColor = swatch.Argb;
    }

    // ================================================================== apertura

    private async Task OpenAsync()
    {
        var paths = _view?.AskOpenFiles();
        if (paths == null) return;
        // il primo qui (se la scheda è vuota), gli altri in nuove schede
        foreach (var path in paths) await OpenFromUserAsync(path);
    }

    /// <summary>Se c'è già un documento, il file si apre in una nuova scheda (la decide la finestra).</summary>
    public Func<string, bool>? OpenInNewTab { get; set; }

    /// <summary>Apertura chiesta dall'utente (Apri, recenti, trascinamento).</summary>
    public async Task OpenFromUserAsync(string path)
    {
        if (OpenInNewTab?.Invoke(path) == true) return;
        await OpenPathAsync(path);
    }

    public async Task OpenPathAsync(string path)
    {
        if (_view == null) return;
        if (!File.Exists(path))
        {
            _view.ShowError(L.T("Il file non esiste più:\n{0}", path));
            RemoveRecent(path);
            return;
        }
        if (P7mReader.IsP7mPath(path))
        {
            await OpenP7mAsync(path);
            return;
        }
        if (!ConfirmCloseCurrent()) return;

        // 1) Password (verifica rapida con PDFium sull'originale)
        string? password = null;
        var wrong = false;
        byte[] originalBytes;
        try
        {
            originalBytes = await Task.Run(() => File.ReadAllBytes(path));
        }
        catch (Exception ex)
        {
            _view.ShowError(L.T("Impossibile leggere il file:\n{0}", ex.Message));
            return;
        }

        while (true)
        {
            try
            {
                using var probe = _renderer.Open(originalBytes, password);
                break;
            }
            catch (PdfPasswordRequiredException ex)
            {
                wrong = ex.WrongPassword;
                password = _view.AskPassword(Path.GetFileName(path), wrong);
                if (password == null) return;
            }
            catch (Exception ex)
            {
                _view.ShowError(ex.Message);
                return;
            }
        }

        // 2) Copia di lavoro + estrazione dei tratti S-PDF
        CloseDocument(force: true);
        SetBusy(L.T("Apertura del documento…"));
        try
        {
            var working = AppPaths.NewTempFile("work");
            var pwd = password;
            var (result, renderDoc) = await Task.Run(() =>
            {
                var r = _store.PrepareWorkingCopy(path, working, pwd);
                var d = _renderer.Open(File.ReadAllBytes(working), pwd);
                return (r, d);
            });

            var session = new DocumentSession(path, working, password, _renderer, renderDoc)
            {
                HasSignatures = result.HasSignatures,
                ReadOnly = result.ReadOnly,
                ReadOnlyReason = result.ReadOnlyReason,
                Template = result.Template,
            };
            LoadSession(session, result.Strokes, result.Annotations);
            AddRecent(path);

            if (session.ReadOnly && session.ReadOnlyReason != null)
                _view.ShowInfo(session.ReadOnlyReason);
            else
                OfferRecovery();
        }
        catch (PdfPasswordRequiredException)
        {
            _view.ShowError(L.T("La password non consente di aprire il documento per la modifica."));
        }
        catch (Exception ex)
        {
            AppPaths.Log("Apertura fallita: " + ex);
            _view.ShowError(L.T("Impossibile aprire il documento:\n{0}", ex.Message));
        }
        finally
        {
            ClearBusy();
        }
    }

    private void LoadSession(DocumentSession session, Dictionary<int, List<InkStrokeData>> strokes,
        Dictionary<int, List<PageAnnotation>>? annotations = null)
    {
        SelectAnnotation(null, null);
        Session = session;
        _renderService.SetDocument(session.Renderer);
        Undo.Clear();
        Pages.Clear();
        _realized.Clear();
        _recentlyHidden.Clear();

        var doc = session.Renderer;
        for (var i = 0; i < doc.PageCount; i++)
        {
            var (w, h) = doc.GetPageSize(i);
            var page = new PageViewModel(this, i, w, h);
            if (strokes.TryGetValue(i, out var list))
                page.ReplaceStrokes(list.Select(InkTools.ToStroke).OfType<Stroke>());
            if (annotations != null && annotations.TryGetValue(i, out var alist))
                page.ReplaceAnnotations(alist);
            Pages.Add(page);
        }

        _currentPageIndex = 0;
        if (Pages.Count > 0) Pages[0].IsCurrent = true;
        OnPropertyChanged(nameof(CurrentPageIndex));
        OnPropertyChanged(nameof(CurrentPageNumber));
        IsDirty = false;
        ClearSearch();
        if (session.ReadOnly) Tool = ToolKind.Hand;
        RaiseDocumentProperties();

        // Zoom iniziale secondo le impostazioni (larghezza pagina: senza superare il 150%)
        Application.Current.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (_view == null || Pages.Count == 0) return;
            _zoom = 0; // forza l'aggiornamento
            switch (Settings.InitialZoom)
            {
                case InitialZoom.FitPage:
                    FitPage();
                    break;
                case InitialZoom.Actual:
                    Zoom = 1.0;
                    break;
                default:
                    var maxW = Pages.Max(p => p.WidthPt);
                    var fit = (_view.ViewportWidth - 48) / (maxW * PointsToDip);
                    Zoom = Math.Min(fit, 1.5);
                    break;
            }
            GoToPage(0);
        });
    }

    // ================================================================== nuovo documento

    private async Task NewDocumentAsync()
    {
        if (_view == null) return;
        var options = _view.AskNewDocument(Settings.LastNewDocument);
        if (options == null) return;
        if (!ConfirmCloseCurrent()) return;
        Settings.LastNewDocument = options;

        CloseDocument(force: true);
        SetBusy(L.T("Creazione del documento…"));
        try
        {
            var path = AppPaths.NewTempFile("nuovo");
            var renderDoc = await Task.Run(() =>
            {
                _store.CreateNew(path, options);
                return _renderer.Open(File.ReadAllBytes(path), null);
            });
            var session = new DocumentSession(null, path, null, _renderer, renderDoc) { Template = options };
            LoadSession(session, new Dictionary<int, List<InkStrokeData>>());
            if (!IsInkTool) Tool = ToolKind.Ballpoint;
        }
        catch (Exception ex)
        {
            AppPaths.Log("Creazione fallita: " + ex);
            _view.ShowError(L.T("Impossibile creare il documento:\n{0}", ex.Message));
        }
        finally
        {
            ClearBusy();
        }
    }

    /// <summary>Aggiunge una pagina in fondo (stesso foglio del quaderno). Si può annullare.</summary>
    private Task AddPageAsync() => InsertBlankPageAsync(Pages.LastOrDefault());

    // ================================================================== salvataggio

    /// <returns>true se il documento è stato salvato.</returns>
    public async Task<bool> SaveAsync(bool saveAs)
    {
        if (Session == null || _view == null) return false;
        var session = Session;
        if (session.ReadOnly)
        {
            _view.ShowError(session.ReadOnlyReason ?? L.T("Il documento è in sola lettura."));
            return false;
        }

        string? target = session.OriginalPath;
        if (saveAs || session.IsNew)
        {
            var suggested = session.IsNew ? session.SuggestedName ?? L.T("Appunti {0:yyyy-MM-dd HH.mm}.pdf", DateTime.Now) : session.DisplayName;
            target = _view.AskSaveFile(suggested);
            if (target == null) return false;
        }

        string source;
        var append = false;
        if (session.HasSignatures && !session.StructureChanged && session.OriginalPath != null)
        {
            // salvataggio incrementale: le firme esistenti restano valide
            source = session.OriginalPath;
            append = true;
        }
        else
        {
            if (session.HasSignatures &&
                _view.Ask(L.T("Il documento contiene firme digitali che, salvando le modifiche alle pagine, non risulteranno più valide.\n\nSalvare comunque?"),
                    MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return false;
            source = session.StructureChanged || session.IsNew ? session.WorkingPath : session.OriginalPath!;
        }

        var strokes = CollectStrokes();
        var annotations = CollectAnnotations();
        var oldRecoveryKey = session.RecoveryKey;
        SetBusy(L.T("Salvataggio…"));
        try
        {
            var inkText = await InkTextForSaveAsync();
            var request = new SaveRequest
            {
                SourcePath = source,
                TargetPath = target!,
                Password = session.Password,
                AppendMode = append,
                Author = UserDisplayName,
                Strokes = strokes,
                Annotations = annotations,
                InkText = inkText,
            };
            var backup = Settings.BackupOnSave;
            await Task.Run(() =>
            {
                // copia di sicurezza dell'originale che sta per essere sovrascritto
                if (backup && File.Exists(request.TargetPath))
                    File.Copy(request.TargetPath, request.TargetPath + ".bak", true);
                _store.Save(request);
            });

            session.OriginalPath = target;
            if (session.StructureChanged)
            {
                // da ora l'originale contiene le pagine aggiunte
                session.StructureChanged = false;
            }
            RecoveryStore.Delete(oldRecoveryKey);
            IsDirty = false;
            AddRecent(target!);
            RaiseDocumentProperties();
            return true;
        }
        catch (IOException ex)
        {
            AppPaths.Log("Salvataggio fallito: " + ex);
            _view.ShowError(L.T("Impossibile salvare: il file potrebbe essere aperto in un altro programma.\n\n{0}", ex.Message));
            return false;
        }
        catch (UnauthorizedAccessException ex)
        {
            _view.ShowError(L.T("Non hai i permessi per scrivere in questa cartella.\n\n{0}", ex.Message));
            return false;
        }
        catch (Exception ex)
        {
            AppPaths.Log("Salvataggio fallito: " + ex);
            _view.ShowError(L.T("Impossibile salvare il documento:\n{0}", ex.Message));
            return false;
        }
        finally
        {
            ClearBusy();
        }
    }

    private Dictionary<int, List<PageAnnotation>> CollectAnnotations()
    {
        var dict = new Dictionary<int, List<PageAnnotation>>();
        foreach (var p in Pages)
            if (p.Annotations.Count > 0) dict[p.Index] = p.Snapshot();
        return dict;
    }

    private Dictionary<int, List<InkStrokeData>> CollectStrokes()
    {
        var dict = new Dictionary<int, List<InkStrokeData>>();
        foreach (var p in Pages)
        {
            if (p.Strokes.Count == 0) continue;
            dict[p.Index] = p.Strokes.Select(InkTools.ToData).Where(s => s.Points.Count > 0).ToList();
        }
        return dict;
    }

    // ================================================================== chiusura

    /// <summary>Chiede se salvare le modifiche. Restituisce false se l'utente annulla.</summary>
    public bool ConfirmCloseCurrent()
    {
        if (Session == null || !IsDirty || _view == null) return true;
        var answer = _view.Ask(L.T("Salvare le modifiche a \"{0}\"?", Session.DisplayName), MessageBoxButton.YesNoCancel);
        if (answer == MessageBoxResult.Cancel) return false;
        if (answer == MessageBoxResult.Yes)
        {
            // salvataggio sincrono dal punto di vista dell'utente
            var task = SaveAsync(false);
            var frame = new DispatcherFrame();
            task.ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
            Dispatcher.PushFrame(frame);
            return task.Result;
        }
        return true;
    }

    public void CloseDocument(bool force = false)
    {
        if (Session == null) return;
        if (!force && !ConfirmCloseCurrent()) return;
        PageLocked = false;

        // L'utente ha già deciso se salvare: la copia di recupero non serve più
        RecoveryStore.Delete(Session.RecoveryKey);

        SelectAnnotation(null, null);
        _renderService.SetDocument(null);
        Session.Dispose();
        Session = null;
        Pages.Clear();
        _realized.Clear();
        _recentlyHidden.Clear();
        Undo.Clear();
        IsDirty = false;
        ClearSearch();
        RaiseDocumentProperties();
    }

    // ================================================================== recupero

    private void SaveRecoverySnapshot()
    {
        if (Session == null || !IsDirty || Session.ReadOnly) return;
        var snap = new RecoverySnapshot
        {
            OriginalPath = Session.OriginalPath,
            WorkingPath = Session.IsNew ? Session.WorkingPath : null,
            Template = Session.Template?.Serialize(),
            PageCount = Pages.Count,
            Strokes = CollectStrokes(),
            Annotations = CollectAnnotations(),
        };
        var key = Session.RecoveryKey;
        Task.Run(() => RecoveryStore.Save(key, snap));
    }

    private void OfferRecovery()
    {
        if (Session == null || _view == null) return;
        var snap = RecoveryStore.TryLoad(Session.RecoveryKey, Session.OriginalPath);
        if (snap == null) return;
        if (snap.PageCount != Pages.Count)
        {
            RecoveryStore.Delete(Session.RecoveryKey);
            return;
        }
        var answer = _view.Ask(
            L.T("Sono state trovate modifiche non salvate del {0:dd/MM/yyyy HH:mm} per questo documento (chiusura imprevista).\n\nRipristinarle?", snap.SavedUtc.ToLocalTime()),
            MessageBoxButton.YesNo);
        if (answer == MessageBoxResult.Yes)
        {
            ApplyStrokes(snap.Strokes);
            foreach (var p in Pages)
                p.ReplaceAnnotations(snap.Annotations.TryGetValue(p.Index, out var al) ? al : new List<PageAnnotation>());
            IsDirty = true;
        }
        else
        {
            RecoveryStore.Delete(Session.RecoveryKey);
        }
    }

    private void ApplyStrokes(Dictionary<int, List<InkStrokeData>> strokes)
    {
        foreach (var p in Pages)
        {
            var list = strokes.TryGetValue(p.Index, out var l) ? l : new List<InkStrokeData>();
            p.ReplaceStrokes(list.Select(InkTools.ToStroke).OfType<Stroke>());
        }
        Undo.Clear();
    }

    /// <summary>All'avvio: appunti nuovi mai salvati rimasti da una sessione interrotta.</summary>
    public async Task OfferOrphanRecoveryAsync()
    {
        if (_view == null) return;
        foreach (var (key, snap) in RecoveryStore.FindOrphanNewDocuments())
        {
            var answer = _view.Ask(
                L.T("Sono stati trovati appunti non salvati del {0:dd/MM/yyyy HH:mm} (chiusura imprevista).\n\nRecuperarli?", snap.SavedUtc.ToLocalTime()),
                MessageBoxButton.YesNo);
            if (answer != MessageBoxResult.Yes)
            {
                RecoveryStore.Delete(key);
                try { File.Delete(snap.WorkingPath!); } catch { /* ignorato */ }
                continue;
            }

            try
            {
                var path = snap.WorkingPath!;
                var renderDoc = await Task.Run(() => _renderer.Open(File.ReadAllBytes(path), null));
                var session = new DocumentSession(null, path, null, _renderer, renderDoc)
                {
                    Template = NewDocumentOptions.TryParse(snap.Template),
                };
                LoadSession(session, snap.Strokes, snap.Annotations);
                IsDirty = true;
                RecoveryStore.Delete(key);
                SaveRecoverySnapshot();
            }
            catch (Exception ex)
            {
                AppPaths.Log("Recupero fallito: " + ex);
                RecoveryStore.Delete(key);
            }
            break; // un documento alla volta
        }
    }

    // ================================================================== ricerca

    private string _searchText = "";
    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value))
            {
                _searchResults = null;
                SearchStatus = "";
            }
        }
    }

    private string _searchStatus = "";
    public string SearchStatus
    {
        get => _searchStatus;
        private set => SetProperty(ref _searchStatus, value);
    }

    private List<SearchHit>? _searchResults;
    private int _searchIndex = -1;
    private HitRect[]? _currentHitRects;

    private async void Search(bool forward)
    {
        if (Session == null || string.IsNullOrWhiteSpace(_searchText)) return;

        if (_searchResults == null)
        {
            var query = _searchText.Trim();
            var doc = Session.Renderer;
            var count = Pages.Count;
            SearchStatus = L.T("Ricerca…");
            List<SearchHit> results;
            try
            {
                results = await Task.Run(() =>
                {
                    var all = new List<SearchHit>();
                    for (var i = 0; i < count; i++) all.AddRange(doc.Search(i, query, false));
                    return all;
                });
            }
            catch (Exception ex)
            {
                SearchStatus = L.T("Errore");
                AppPaths.Log("Ricerca fallita: " + ex.Message);
                return;
            }
            if (Session == null || Session.Renderer != doc) return;

            // anche nella scrittura a mano (riconoscimento di Windows)
            try
            {
                var ink = await SearchInkAsync(query);
                if (ink.Count > 0)
                {
                    results.AddRange(ink);
                    results = results.OrderBy(h => h.PageIndex).ThenBy(h => h.Rects[0].Y).ThenBy(h => h.Rects[0].X).ToList();
                }
            }
            catch (Exception ex)
            {
                AppPaths.Log("Ricerca nella scrittura non riuscita: " + ex.Message);
            }
            if (Session == null || Session.Renderer != doc) return;

            foreach (var p in Pages) p.SearchRects.Clear();
            _searchResults = results;
            _searchIndex = -1;
            foreach (var hit in results)
            {
                var page = Pages[hit.PageIndex];
                foreach (var r in hit.Rects)
                    page.SearchRects.Add(new HitRect { X = r.X, Y = r.Y, Width = r.Width, Height = r.Height });
            }
            if (results.Count == 0)
            {
                SearchStatus = L.T("Nessun risultato");
                return;
            }
            // primo risultato dalla pagina corrente in avanti
            var start = results.FindIndex(h => h.PageIndex >= CurrentPageIndex);
            _searchIndex = (start < 0 ? 0 : start) - (forward ? 1 : -1);
        }

        if (_searchResults.Count == 0) return;
        _searchIndex = forward
            ? (_searchIndex + 1) % _searchResults.Count
            : (_searchIndex - 1 + _searchResults.Count) % _searchResults.Count;
        ShowSearchHit(_searchIndex);
    }

    private void ShowSearchHit(int index)
    {
        if (_searchResults == null || index < 0 || index >= _searchResults.Count) return;
        if (_currentHitRects != null) foreach (var r in _currentHitRects) r.IsCurrent = false;

        var hit = _searchResults[index];
        var page = Pages[hit.PageIndex];
        // i riquadri del risultato corrente sono quelli con le stesse coordinate
        var rects = page.SearchRects.Where(r => hit.Rects.Any(h => Math.Abs(h.X - r.X) < 0.01 && Math.Abs(h.Y - r.Y) < 0.01)).ToArray();
        foreach (var r in rects) r.IsCurrent = true;
        _currentHitRects = rects;

        SearchStatus = L.T("{0} di {1}", index + 1, _searchResults.Count);
        CurrentPageIndex = hit.PageIndex;
        var first = hit.Rects[0];
        _view?.BringIntoView(hit.PageIndex, first);
    }

    private void ClearSearch()
    {
        _searchResults = null;
        _searchIndex = -1;
        _currentHitRects = null;
        foreach (var p in Pages) p.SearchRects.Clear();
        SearchStatus = "";
    }

    // ================================================================== varie

    private void SetBusy(string text)
    {
        BusyText = text;
        IsBusy = true;
    }

    private void ClearBusy() => IsBusy = false;

    private void AddRecent(string path)
    {
        Settings.AddRecent(path);
        RecentFiles.Clear();
        foreach (var f in Settings.RecentFiles) RecentFiles.Add(f);
        Settings.Save();
    }

    private void RemoveRecent(string path)
    {
        Settings.RecentFiles.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        RecentFiles.Remove(path);
        Settings.Save();
    }

    public void SaveSettings()
    {
        StoreToolState();
        Settings.Save();
    }

    public void Dispose()
    {
        _recoveryTimer.Stop();
        _renderService.Dispose();
        Session?.Dispose();
    }
}
