using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SPdf.App.Ink;
using SPdf.App.ViewModels;
using SPdf.Core.Ink;
using SPdf.Core.Settings;

namespace SPdf.App.Views;

/// <summary>Una pagina: immagine di PDFium, livello annotazioni e InkCanvas per la penna.</summary>
public partial class PageView : UserControl
{
    /// <summary>Pagine attualmente presenti a schermo (per selezione, scorrimento e ricerca).</summary>
    public static readonly HashSet<PageView> Live = new();

    private enum OverrideKind { None, Touch, Line, BarrelEraser }

    private PageViewModel? _vm;
    private MainViewModel? _owner;
    private bool _isLoaded;
    private OverrideKind _override = OverrideKind.None;
    private List<(Stroke Stroke, StylusPointCollection Before)>? _pendingTransform;

    // linea dritta in diretta
    private int _touches;
    private DateTime _lastTouchDown;
    private bool _lineActive;
    private bool _lineByMouse;
    private Point _lineStart;

    public PageView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;

        Ink.PreviewStylusDown += OnPreviewStylusDown;
        Ink.PreviewStylusMove += OnPreviewStylusMove;
        Ink.PreviewStylusUp += OnPreviewStylusUp;
        Ink.PreviewMouseLeftButtonDown += OnInkMouseDown;
        Ink.PreviewMouseMove += OnInkMouseMove;
        Ink.PreviewMouseLeftButtonUp += OnInkMouseUp;
        Ink.LostStylusCapture += (_, _) => CancelLine();
        Ink.SelectionMoving += OnSelectionEditing;
        Ink.SelectionResizing += OnSelectionEditing;
        Ink.SelectionMoved += OnSelectionEdited;
        Ink.SelectionResized += OnSelectionEdited;
        Ink.StrokeErasing += (_, e) => { if (_owner != null && !_owner.CanErase(e.Stroke)) e.Cancel = true; };
        Ink.StrokeReplaced += (oldStroke, newStroke) => _owner?.Undo.ReplaceStrokeInLast(oldStroke, newStroke);
        Ink.SuspendRecording = () => _owner?.Undo.Suspend() ?? new EmptyDisposable();
        Ink.StrokeDiscarded += stroke => _owner?.Undo.DiscardStrokeInLast(stroke);
    }

    private sealed class EmptyDisposable : IDisposable
    {
        public void Dispose() { }
    }

    public PageViewModel? Page => _vm;
    public InkCanvas InkCanvas => Ink;
    public FrameworkElement Surface => PageRoot;

    // ------------------------------------------------------------------ ciclo di vita

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_isLoaded) Detach();
        _vm = e.NewValue as PageViewModel;
        if (_isLoaded) Attach();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _isLoaded = true;
        Live.Add(this);
        Attach();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _isLoaded = false;
        Live.Remove(this);
        Detach();
    }

    private void Attach()
    {
        if (_vm == null) return;
        _owner = _vm.Owner;
        _owner.PropertyChanged += OnOwnerPropertyChanged;
        _owner.SetRealized(_vm, true);
        Layer.Attach(_vm);
        UpdateEraserShape();
        UpdateLiveRendering();
        UpdatePointer();
    }

    private void Detach()
    {
        CancelLine();
        if (_owner != null)
        {
            _owner.PropertyChanged -= OnOwnerPropertyChanged;
            if (_vm != null) _owner.SetRealized(_vm, false);
        }
        Layer.Attach(null);
        _owner = null;
    }

    private void OnOwnerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.EraserSize) or nameof(MainViewModel.EditingMode))
            UpdateEraserShape();
        if (e.PropertyName == nameof(MainViewModel.Tool))
            UpdateLiveRendering();
        if (e.PropertyName is nameof(MainViewModel.EditingMode) or nameof(MainViewModel.CurrentColor)
            or nameof(MainViewModel.PointerSize) or nameof(MainViewModel.Tool))
            UpdatePointer();
    }

    /// <summary>Indicatore della penna più visibile (Impostazioni › Penna), solo quando si scrive.</summary>
    private void UpdatePointer()
    {
        if (_owner == null) return;
        var cursor = _owner.EditingMode == InkCanvasEditingMode.Ink
            ? InkCursors.Get(_owner.PointerSize, _owner.CurrentColor, VisualTreeHelper.GetDpi(this).DpiScaleX)
            : null;
        Ink.UseCustomCursor = cursor != null;
        Ink.Cursor = cursor;
    }

    private void UpdateEraserShape()
    {
        if (_owner == null) return;
        var size = _owner.EraserSize;
        Ink.EraserShape = new EllipseStylusShape(size, size);
    }

    /// <summary>Con lo strumento Linea il disegno in tempo reale a mano libera è spento: si vede solo la linea.</summary>
    private void UpdateLiveRendering()
    {
        if (_owner != null)
            Ink.LiveRenderer.SuppressAll = _owner.Tool == ToolKind.Line;
    }

    // ------------------------------------------------------------------ penna e tocco

    private void OnPreviewStylusDown(object sender, StylusDownEventArgs e)
    {
        if (_owner == null) return;
        var type = e.StylusDevice.TabletDevice?.Type;

        // Dito con "solo penna" attivo: niente inchiostro, il tocco scorre la pagina
        if (type == TabletDeviceType.Touch && _owner.PenOnly)
        {
            SetOverride(OverrideKind.Touch, InkCanvasEditingMode.None);
            return;
        }

        // Dito che scrive: al secondo dito è uno zoom, il tratto del primo dito si scarta
        if (type == TabletDeviceType.Touch)
        {
            // conteggio rimasto sporco (rilascio perso): un dito nuovo dopo una pausa riparte da zero
            if (_touches > 0 && (DateTime.UtcNow - _lastTouchDown).TotalSeconds > 3 && !Ink.DiscardStrokes) _touches = 0;
            _lastTouchDown = DateTime.UtcNow;
            _touches++;
            if (_touches >= 2)
            {
                Ink.DiscardStrokes = true;
                SetOverride(OverrideKind.Touch, InkCanvasEditingMode.None);
            }
            return;
        }

        if (type != TabletDeviceType.Stylus || e.StylusDevice.Inverted) return;

        var barrel = IsBarrelPressed(e.StylusDevice);
        var action = _owner.Settings.BarrelAction;

        // Tasto della penna come gomma (per questo tratto)
        if (barrel && action == BarrelAction.Eraser && _owner.IsInkTool && !_owner.IsReadOnly)
        {
            SetOverride(OverrideKind.BarrelEraser, _owner.EraserMode == EraserMode.Point
                ? InkCanvasEditingMode.EraseByPoint : InkCanvasEditingMode.EraseByStroke);
            return;
        }

        // Linea dritta: tasto della penna premuto, strumento Linea o Maiusc
        if (_owner.IsInkTool && !_owner.IsReadOnly &&
            ((barrel && action == BarrelAction.StraightLine) || _owner.Tool == ToolKind.Line || (Keyboard.Modifiers & ModifierKeys.Shift) != 0))
        {
            StartLine(e.GetPosition(Ink), byMouse: false);
            Ink.CaptureStylus();
            e.Handled = true;
        }
    }

    private void OnPreviewStylusMove(object sender, StylusEventArgs e)
    {
        if (!_lineActive || _lineByMouse) return;
        UpdateLine(e.GetPosition(Ink));
        e.Handled = true;
    }

    private void OnPreviewStylusUp(object sender, StylusEventArgs e)
    {
        if (e.StylusDevice.TabletDevice?.Type == TabletDeviceType.Touch && _touches > 0)
        {
            _touches--;
            if (_touches == 0 && Ink.DiscardStrokes)
            {
                // dopo che il tratto del primo dito è stato raccolto (e scartato)
                Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
                {
                    if (_touches == 0) Ink.DiscardStrokes = false;
                });
            }
        }
        if (_lineActive && !_lineByMouse)
        {
            FinishLine(e.GetPosition(Ink));
            // il rilascio della cattura si fa dopo, fuori dall'elaborazione dell'evento della penna
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () => Ink.ReleaseStylusCapture());
            e.Handled = true;
            return;
        }
        if (_override == OverrideKind.Touch) ClearOverride();
        else if (_override == OverrideKind.BarrelEraser)
            Dispatcher.BeginInvoke(DispatcherPriority.Input, ClearOverride); // dopo che la gomma ha elaborato il rilascio
    }

    // mouse (senza penna): strumento Linea o Maiusc
    private void OnInkMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.StylusDevice != null || _owner == null || _lineActive) return;
        if (!_owner.IsInkTool || _owner.IsReadOnly) return;
        if (_owner.Tool != ToolKind.Line && (Keyboard.Modifiers & ModifierKeys.Shift) == 0) return;
        StartLine(e.GetPosition(Ink), byMouse: true);
        Ink.CaptureMouse();
        e.Handled = true;
    }

    private void OnInkMouseMove(object sender, MouseEventArgs e)
    {
        if (!_lineActive || !_lineByMouse || e.StylusDevice != null) return;
        UpdateLine(e.GetPosition(Ink));
        e.Handled = true;
    }

    private void OnInkMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_lineActive || !_lineByMouse || e.StylusDevice != null) return;
        FinishLine(e.GetPosition(Ink));
        Ink.ReleaseMouseCapture();
        e.Handled = true;
    }

    private static bool IsBarrelPressed(StylusDevice device)
    {
        foreach (StylusButton b in device.StylusButtons)
        {
            if (b.Guid == StylusPointProperties.BarrelButton.Id && b.StylusButtonState == StylusButtonState.Down)
                return true;
        }
        return false;
    }

    private void SetOverride(OverrideKind kind, InkCanvasEditingMode mode)
    {
        _override = kind;
        Ink.SetCurrentValue(InkCanvas.EditingModeProperty, mode);
    }

    private void ClearOverride()
    {
        if (_override == OverrideKind.None) return;
        _override = OverrideKind.None;
        BindingOperations.GetBindingExpression(Ink, InkCanvas.EditingModeProperty)?.UpdateTarget();
    }

    // ------------------------------------------------------------------ linea dritta in diretta

    private void StartLine(Point start, bool byMouse)
    {
        if (_owner == null) return;
        _lineActive = true;
        _lineByMouse = byMouse;
        _lineStart = start;
        SetOverride(OverrideKind.Line, InkCanvasEditingMode.None);

        var da = _owner.DrawingAttributes;
        var kind = InkTools.KindOf(da);
        Brush brush = kind == PenKind.Pencil
            ? PencilTexture.BrushFor(da.Color)
            : new SolidColorBrush(da.IsHighlighter ? Color.FromArgb(0x80, da.Color.R, da.Color.G, da.Color.B) : da.Color);
        LinePreview.Stroke = brush;
        LinePreview.StrokeThickness = da.IsHighlighter ? da.Height : da.Width;
        var cap = da.IsHighlighter ? PenLineCap.Flat : PenLineCap.Round;
        LinePreview.StrokeStartLineCap = cap;
        LinePreview.StrokeEndLineCap = cap;
        LinePreview.X1 = LinePreview.X2 = start.X;
        LinePreview.Y1 = LinePreview.Y2 = start.Y;
        LinePreview.Visibility = Visibility.Visible;
    }

    private void UpdateLine(Point p)
    {
        var end = InkTools.SnapAngle(_lineStart, p);
        LinePreview.X2 = end.X;
        LinePreview.Y2 = end.Y;
    }

    private void FinishLine(Point p)
    {
        if (!_lineActive || _owner == null) return;
        var end = InkTools.SnapAngle(_lineStart, p);
        _lineActive = false;
        LinePreview.Visibility = Visibility.Collapsed;
        ClearOverride();
        if ((end - _lineStart).Length > 0.5)
            Ink.Strokes.Add(InkTools.CreateLine(_owner.DrawingAttributes, _lineStart, end));
    }

    private void CancelLine()
    {
        if (!_lineActive) return;
        _lineActive = false;
        LinePreview.Visibility = Visibility.Collapsed;
        ClearOverride();
    }

    // ------------------------------------------------------------------ lazo: annulla/ripeti

    private void OnSelectionEditing(object sender, InkCanvasSelectionEditingEventArgs e)
    {
        if (_pendingTransform != null) return;
        _pendingTransform = Ink.GetSelectedStrokes()
            .Select(s => (s, s.StylusPoints.Clone()))
            .ToList();
    }

    private void OnSelectionEdited(object? sender, EventArgs e)
    {
        if (_pendingTransform == null || _owner == null) return;
        var items = _pendingTransform
            .Select(p => (p.Stroke, p.Before, p.Stroke.StylusPoints.Clone()))
            .ToList();
        _pendingTransform = null;
        if (items.Count == 0) return;
        _owner.Undo.Push(new PointsChangedAction(items));
        _owner.MarkDirty();
    }

    // ------------------------------------------------------------------ selezione (lazo)

    public bool HasSelection => Ink.GetSelectedStrokes().Count > 0;

    public bool ApplyToSelection(uint? color, double? width)
    {
        if (_owner == null) return false;
        var selected = Ink.GetSelectedStrokes();
        if (selected.Count == 0) return false;

        var items = new List<(Stroke, DrawingAttributes, DrawingAttributes)>();
        foreach (var s in selected)
        {
            var before = s.DrawingAttributes.Clone();
            var after = before.Clone();
            var kind = InkTools.KindOf(s);

            if (color.HasValue)
            {
                var c = InkTools.ToColor(color.Value);
                after.Color = kind == PenKind.Pencil
                    ? Color.FromArgb(before.Color.A, c.R, c.G, c.B)
                    : Color.FromRgb(c.R, c.G, c.B);
            }
            if (width.HasValue)
            {
                var w = Math.Max(0.25, width.Value);
                switch (kind)
                {
                    case PenKind.Highlighter:
                        after.Height = w;
                        after.Width = Math.Max(1.5, w * 0.3);
                        break;
                    case PenKind.Fountain:
                        after.Width = w;
                        after.Height = Math.Max(0.2, w * 0.35);
                        break;
                    default:
                        after.Width = w;
                        after.Height = w;
                        break;
                }
            }
            s.DrawingAttributes = after;
            items.Add((s, before, after.Clone()));
        }
        _owner.Undo.Push(new AttributesChangedAction(items));
        _owner.MarkDirty();
        return true;
    }

    public bool DeleteSelection()
    {
        var selected = Ink.GetSelectedStrokes();
        if (selected.Count == 0) return false;
        Ink.Strokes.Remove(selected);
        return true;
    }

    /// <summary>Copia (o taglia) negli appunti i tratti selezionati col lazo.</summary>
    public bool CopySelection(bool cut)
    {
        if (Ink.GetSelectedStrokes().Count == 0) return false;
        if (cut) Ink.CutSelection();
        else Ink.CopySelection();
        return true;
    }

    /// <summary>Incolla i tratti degli appunti centrandoli nel punto indicato (punti della pagina).</summary>
    public bool PasteInk(Point center)
    {
        if (!Ink.CanPaste()) return false;
        var before = Ink.Strokes.Count;
        Ink.Paste(new Point(0, 0));
        if (Ink.Strokes.Count == before) return false;
        var pasted = new StrokeCollection(Ink.Strokes.Skip(before));
        var b = pasted.GetBounds();
        var m = Matrix.Identity;
        m.Translate(center.X - (b.X + b.Width / 2), center.Y - (b.Y + b.Height / 2));
        pasted.Transform(m, false);
        Ink.Select(pasted);
        return true;
    }

    public void ClearSelection()
    {
        if (Ink.GetSelectedStrokes().Count > 0)
            Ink.Select(new StrokeCollection());
    }
}
