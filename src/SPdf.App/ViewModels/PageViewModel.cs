using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Windows.Ink;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using SPdf.App.Ink;
using SPdf.Core;
using SPdf.Core.Annotations;

namespace SPdf.App.ViewModels;

/// <summary>Riquadro evidenziato da una ricerca.</summary>
public sealed class HitRect : ObservableObject
{
    public double X { get; init; }
    public double Y { get; init; }
    public double Width { get; init; }
    public double Height { get; init; }

    private bool _isCurrent;
    public bool IsCurrent
    {
        get => _isCurrent;
        set => SetProperty(ref _isCurrent, value);
    }
}

/// <summary>Una pagina del documento: immagine, tratti e risultati di ricerca.</summary>
public sealed class PageViewModel : ObservableObject
{
    public MainViewModel Owner { get; }

    private int _index;
    public int Index
    {
        get => _index;
        internal set
        {
            if (SetProperty(ref _index, value)) OnPropertyChanged(nameof(Number));
        }
    }

    public int Number => Index + 1;

    /// <summary>Dimensioni della pagina mostrata, in punti.</summary>
    public double WidthPt { get; private set; }
    public double HeightPt { get; private set; }

    /// <summary>Nuove dimensioni (pagina ruotata): l'immagine va ridisegnata.</summary>
    internal void SetSize(double widthPt, double heightPt)
    {
        if (Math.Abs(widthPt - WidthPt) < 0.01 && Math.Abs(heightPt - HeightPt) < 0.01) return;
        WidthPt = widthPt;
        HeightPt = heightPt;
        OnPropertyChanged(nameof(WidthPt));
        OnPropertyChanged(nameof(HeightPt));
    }

    public ObservableCollection<HitRect> SearchRects { get; } = new();

    public PageViewModel(MainViewModel owner, int index, double widthPt, double heightPt)
    {
        Owner = owner;
        _index = index;
        WidthPt = widthPt;
        HeightPt = heightPt;
        _strokes = new StrokeCollection();
        _strokes.StrokesChanged += OnStrokesChanged;
    }

    // ------------------------------------------------------------------ immagini

    private ImageSource? _bitmap;
    public ImageSource? Bitmap
    {
        get => _bitmap;
        private set
        {
            if (SetProperty(ref _bitmap, value)) OnPropertyChanged(nameof(IsLoading));
        }
    }

    public bool IsLoading => _bitmap == null;

    private ImageSource? _thumbnail;
    public ImageSource? Thumbnail
    {
        get => _thumbnail;
        set => SetProperty(ref _thumbnail, value);
    }

    /// <summary>Scala (pixel per punto) dell'immagine attuale; 0 se assente.</summary>
    public double RenderedScale { get; private set; }

    /// <summary>Identifica l'ultima richiesta di disegno: risposte più vecchie vengono scartate.</summary>
    public int RenderToken { get; set; }

    public void ApplyRender(ImageSource bmp, double scale, int token)
    {
        if (token != RenderToken) return;
        Bitmap = bmp;
        RenderedScale = scale;
    }

    public void ReleaseBitmap()
    {
        RenderToken++;
        Bitmap = null;
        RenderedScale = 0;
    }

    // ------------------------------------------------------------------ tratti

    private StrokeCollection _strokes;
    public StrokeCollection Strokes
    {
        get => _strokes;
        private set
        {
            _strokes.StrokesChanged -= OnStrokesChanged;
            _strokes = value;
            _strokes.StrokesChanged += OnStrokesChanged;
            OnPropertyChanged();
        }
    }

    /// <summary>Sostituisce tutti i tratti (apertura o recupero), senza registrare l'annullamento.</summary>
    public void ReplaceStrokes(IEnumerable<Stroke> strokes) => Strokes = new StrokeCollection(strokes);

    /// <summary>Parole riconosciute nella scrittura a mano (null = da rileggere).</summary>
    public List<SPdf.App.Services.InkWord>? InkWords { get; set; }

    private void OnStrokesChanged(object? sender, StrokeCollectionChangedEventArgs e)
    {
        InkWords = null;
        if (Owner.Undo.IsApplying)
        {
            Owner.MarkDirty();
            return;
        }
        if (e.Added.Count == 0 && e.Removed.Count == 0) return;
        Owner.Undo.Push(new StrokesChangedAction(_strokes, e.Added, e.Removed));
        Owner.MarkDirty();
        if (e.Added.Count == 1 && e.Removed.Count == 0) Owner.OnStrokeAdded(this, e.Added[0]);
    }

    // ------------------------------------------------------------------ annotazioni (testo, note, forme, timbri)

    public List<PageAnnotation> Annotations { get; } = new();

    /// <summary>Le annotazioni sono cambiate: il livello va ridisegnato.</summary>
    public event EventHandler? AnnotationsChanged;

    public void RaiseAnnotationsChanged() => AnnotationsChanged?.Invoke(this, EventArgs.Empty);

    /// <summary>Caratteri della pagina (caricati alla prima selezione di testo).</summary>
    public IReadOnlyList<TextChar>? Chars { get; set; }

    public void ReplaceAnnotations(IEnumerable<PageAnnotation> list)
    {
        Annotations.Clear();
        Annotations.AddRange(list);
        RaiseAnnotationsChanged();
    }

    public List<PageAnnotation> Snapshot() => Annotations.Select(a => a.Clone()).ToList();

    /// <summary>Esegue una modifica registrandola per annulla/ripeti.</summary>
    public void ChangeAnnotations(Action change)
    {
        var before = Snapshot();
        change();
        CommitAnnotations(before);
    }

    /// <summary>Registra la modifica rispetto a uno stato precedente (es. inizio di un trascinamento).</summary>
    public void CommitAnnotations(List<PageAnnotation> before)
    {
        Owner.Undo.Push(new AnnotationsAction(this, before, Snapshot()));
        Owner.MarkDirty();
        RaiseAnnotationsChanged();
    }

    internal void Restore(List<PageAnnotation> snapshot)
    {
        Annotations.Clear();
        Annotations.AddRange(snapshot.Select(a => a.Clone()));
        Owner.OnAnnotationsRestored(this);
        Owner.MarkDirty();
        RaiseAnnotationsChanged();
    }

    // ------------------------------------------------------------------ stato

    private bool _isCurrent;
    public bool IsCurrent
    {
        get => _isCurrent;
        set => SetProperty(ref _isCurrent, value);
    }

    private bool _isSelected;

    /// <summary>Selezionata nelle miniature (selezione multipla).</summary>
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (SetProperty(ref _isSelected, value)) Owner.OnPageSelectionChanged();
        }
    }
}

/// <summary>Annulla/ripeti per le annotazioni: stato della pagina prima e dopo.</summary>
public sealed class AnnotationsAction : IUndoAction
{
    private readonly PageViewModel _page;
    private readonly List<PageAnnotation> _before;
    private readonly List<PageAnnotation> _after;

    public AnnotationsAction(PageViewModel page, List<PageAnnotation> before, List<PageAnnotation> after)
    {
        _page = page;
        _before = before;
        _after = after;
    }

    public void Undo() => _page.Restore(_before);
    public void Redo() => _page.Restore(_after);
}
