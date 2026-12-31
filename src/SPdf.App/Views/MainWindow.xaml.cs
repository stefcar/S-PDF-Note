using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using SPdf.App.Services;
using SPdf.App.ViewModels;
using SPdf.Core;
using SPdf.Core.Annotations;
using SPdf.Core.Documents;
using SPdf.Core.Settings;

namespace SPdf.App.Views;

public partial class MainWindow : Window, IMainView
{
    private readonly MainViewModel _vm;
    private readonly string? _startFile;
    private ScrollViewer? _scroll;

    // trascinamento con lo strumento Mano o con il tasto centrale
    private bool _panning;
    private Point _panStart;
    private double _panH, _panV;

    // punto (nell'area visibile) da tenere fermo durante lo zoom
    private Point? _zoomAnchor;

    public MainWindow(AppSettings settings, string? startFile)
    {
        InitializeComponent();
        CaptureToolbarKeys();
        UiTranslator.TranslateWindow(this);
        SetupThumbDrag();
        _startFile = startFile;
        _vm = new MainViewModel(settings, Dispatcher);
        _vm.AttachView(this);
        DataContext = _vm;

        Width = Math.Max(MinWidth, settings.WindowWidth);
        Height = Math.Max(MinHeight, settings.WindowHeight);
        if (settings.WindowMaximized) WindowState = WindowState.Maximized;

        Loaded += OnLoaded;
        Closing += OnClosing;
        Drop += OnDrop;
        DragOver += OnDragOver;
        PreviewKeyDown += OnPreviewKeyDown;
        DpiChanged += (_, _) => _vm.OnDpiChanged();

        _vm.ZoomChanging += OnZoomChanging;
        _vm.PropertyChanged += OnViewModelPropertyChanged;
        InitTabs();
        SPdf.App.Ink.SpdfInkCanvas.RulerEdge = ink => (Window.GetWindow(ink) as MainWindow)?.RulerEdgeFor(ink);

        PagesList.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(OnPagesScrollChanged));
        PagesList.PreviewMouseWheel += OnPagesMouseWheel;
        PagesList.PreviewMouseDown += OnPagesMouseDown;
        PagesList.PreviewMouseMove += OnPagesMouseMove;
        PagesList.PreviewMouseUp += OnPagesMouseUp;
        PagesList.LostMouseCapture += (_, _) => EndPan();

        // tocco: un dito scorre, due dita scorrono e fanno zoom
        PagesList.IsManipulationEnabled = true;
        PagesList.ManipulationStarting += OnManipulationStarting;
        PagesList.ManipulationDelta += OnManipulationDelta;
        PagesList.ManipulationInertiaStarting += OnManipulationInertiaStarting;
        PagesList.ManipulationCompleted += OnManipulationCompleted;
        PagesList.ManipulationBoundaryFeedback += (_, e) => e.Handled = true;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        EnsureScrollViewer();
        InitToolbarCustomization();
        InitOverflow();
        InitPageLock();
        if (_startFile != null)
            await _vm.OpenPathAsync(_startFile);
        else if (TabManager.Tabs.Count <= 1)
        {
            await _vm.OfferOrphanRecoveryAsync();
            if (!_vm.HasDocument && _vm.Settings.ReopenLastDocument &&
                _vm.Settings.RecentFiles.FirstOrDefault() is { } last && File.Exists(last))
                await _vm.OpenPathAsync(last);
        }
    }

    private ScrollViewer? EnsureScrollViewer()
    {
        if (_scroll != null) return _scroll;
        PagesList.ApplyTemplate();
        _scroll = PagesList.FindDescendant<ScrollViewer>();
        if (_scroll != null)
        {
            _scroll.PanningRatio = 1;
            UpdatePanningMode();
        }
        return _scroll;
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (!_vm.ConfirmCloseCurrent())
        {
            e.Cancel = true;
            return;
        }

        var s = _vm.Settings;
        s.WindowMaximized = WindowState == WindowState.Maximized;
        if (WindowState == WindowState.Normal)
        {
            s.WindowWidth = ActualWidth;
            s.WindowHeight = ActualHeight;
        }
        _vm.CloseDocument(force: true);
        _vm.SaveSettings();
        _vm.Dispose();
        AppPaths.Log("Finestra chiusa");
    }

    /// <summary>Scorrimento e zoom a tocco sono gestiti da S-PDF (manipolazione), non dal ScrollViewer.</summary>
    private void UpdatePanningMode()
    {
        if (_scroll != null) _scroll.PanningMode = PanningMode.None;
    }

    /// <summary>Bordo del righello di questa finestra, nelle coordinate del foglio indicato.</summary>
    private (Point A, Point B, double Tolerance)? RulerEdgeFor(Visual ink) =>
        _vm.ShowRuler && Ruler.EdgeIn(ink) is { } edge ? (edge.A, edge.B, 14 / Math.Max(0.1, _vm.DisplayScale)) : null;

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.DisplayScale))
        {
            Ruler.PixelsPerMm = 72 / 25.4 * _vm.DisplayScale;
            Ruler.InvalidateVisual();
        }
        if (e.PropertyName == nameof(MainViewModel.ShowRuler) && _vm.ShowRuler)
        {
            Ruler.PixelsPerMm = 72 / 25.4 * _vm.DisplayScale;
            Ruler.Reset(PagesList.RenderSize);
        }
        if (e.PropertyName is nameof(MainViewModel.PenOnly) or nameof(MainViewModel.Tool))
            UpdatePanningMode();

        if (e.PropertyName == nameof(MainViewModel.CurrentPageIndex) && _vm.ShowThumbnailPanel)
        {
            var i = _vm.CurrentPageIndex;
            if (i >= 0 && i < _vm.Pages.Count) ThumbList.ScrollIntoView(_vm.Pages[i]);
        }
    }

    // ================================================================== trascina e rilascia

    private static string? DroppedPdf(DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return null;
        var files = e.Data.GetData(DataFormats.FileDrop) as string[];
        return files?.FirstOrDefault(f => f.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".p7m", StringComparison.OrdinalIgnoreCase));
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = DroppedPdf(e) != null ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        // più file trascinati: ognuno nella sua scheda
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
            foreach (var f in files.Where(f => f.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".p7m", StringComparison.OrdinalIgnoreCase)))
                await _vm.OpenFromUserAsync(f);
    }

    // ================================================================== tastiera

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var mods = Keyboard.Modifiers;

        if (e.Key == Key.Tab && (mods & ModifierKeys.Control) != 0)
        {
            CycleTab((mods & ModifierKeys.Shift) != 0 ? -1 : 1);
            e.Handled = true;
            return;
        }
        if (ThumbList.IsKeyboardFocusWithin && mods == ModifierKeys.Control && e.Key == Key.A && _vm.HasDocument)
        {
            _vm.SelectAllPages();
            e.Handled = true;
            return;
        }
        // pagine nelle miniature: copia, incolla (anche tra schede), duplica
        if (ThumbList.IsKeyboardFocusWithin && mods == ModifierKeys.Control && _vm.HasDocument && e.Key is Key.C or Key.V or Key.D)
        {
            var current = _vm.Pages.Count > 0 ? _vm.Pages[Math.Clamp(_vm.CurrentPageIndex, 0, _vm.Pages.Count - 1)] : null;
            var target = _vm.HasPageSelection ? _vm.SelectedPages : current != null ? new[] { current } : Array.Empty<PageViewModel>();
            if (e.Key == Key.C) _ = _vm.CopyPagesAsync(target);
            else if (e.Key == Key.D && !_vm.IsReadOnly) _ = _vm.DuplicatePagesAsync(target);
            else if (e.Key == Key.V && !_vm.IsReadOnly && MainViewModel.HasCopiedPages) _ = _vm.PastePagesAsync(current);
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && CancelEyedropper())
        {
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && _vm.HasPageSelection && mods == ModifierKeys.None)
        {
            _vm.PageSelectMode = false;
            _vm.ClearPageSelection();
            e.Handled = true;
            return;
        }
        if (mods == ModifierKeys.Control && e.Key == Key.T)
        {
            NewTab();
            e.Handled = true;
            return;
        }
        if (mods == ModifierKeys.Control && e.Key == Key.W && (TabManager.Tabs.Count > 1 || _vm.HasDocument))
        {
            // chiude la scheda (con la richiesta di salvataggio); se è l'unica, chiude solo il documento
            if (TabManager.Tabs.Count > 1) Close();
            else _vm.CloseCommand.Execute(null);
            e.Handled = true;
            return;
        }
        if (e.Key == Key.F1 && mods == ModifierKeys.None)
        {
            GuideWindow.ShowGuide(this);
            e.Handled = true;
            return;
        }
        if (e.Key == Key.F5 && _vm.HasDocument)
        {
            StartPresentation();
            e.Handled = true;
            return;
        }
        if (mods == ModifierKeys.Control && e.Key == Key.P && _vm.HasDocument)
        {
            _ = PrintAsync();
            e.Handled = true;
            return;
        }
        if (mods == ModifierKeys.Control && e.Key is Key.C or Key.X or Key.V && Keyboard.FocusedElement is not TextBox)
        {
            if (e.Key == Key.V) _vm.Paste();
            else _vm.Copy(e.Key == Key.X);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.F && mods == ModifierKeys.Control)
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
            return;
        }

        // Nei campi di testo i tasti restano al campo
        if (Keyboard.FocusedElement is TextBox) return;
        if (!_vm.HasDocument || mods != ModifierKeys.None) return;

        switch (e.Key)
        {
            case Key.Delete:
            case Key.Back:
                if (_vm.DeleteSelectedAnnotation() || DeleteSelection()) e.Handled = true;
                return;
            case Key.Escape:
                ClearSelection();
                _vm.SelectAnnotation(null, null);
                foreach (var v in PageView.Live) v.Layer.CancelMeasure();
                e.Handled = true;
                return;
        }

        if (_vm.IsReadOnly) return;
        ToolKind? tool = e.Key switch
        {
            Key.D1 or Key.NumPad1 => ToolKind.Hand,
            Key.D2 or Key.NumPad2 => ToolKind.Ballpoint,
            Key.D3 or Key.NumPad3 => ToolKind.Fountain,
            Key.D4 or Key.NumPad4 => ToolKind.Pencil,
            Key.D5 or Key.NumPad5 => ToolKind.Marker,
            Key.D6 or Key.NumPad6 => ToolKind.Highlighter,
            Key.D7 or Key.NumPad7 => ToolKind.Line,
            Key.D8 or Key.NumPad8 => ToolKind.Eraser,
            Key.D9 or Key.NumPad9 => ToolKind.Lasso,
            Key.D0 or Key.NumPad0 => ToolKind.Select,
            Key.T => ToolKind.Text,
            Key.N => ToolKind.Note,
            Key.C => ToolKind.TextBox,
            Key.F => ToolKind.Shape,
            Key.S => ToolKind.Stamp,
            Key.M => ToolKind.Measure,
            Key.L => ToolKind.Laser,
            _ => null,
        };
        if (tool.HasValue)
        {
            _vm.Tool = tool.Value;
            e.Handled = true;
        }
    }

    private void SearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) _vm.SearchPrevCommand.Execute(null);
            else _vm.SearchCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            _vm.ClearSearchCommand.Execute(null);
            _vm.SearchText = "";
            PagesList.Focus();
            e.Handled = true;
        }
    }

    private void PageBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        _vm.GoToPageCommand.Execute(PageBox.Text);
        PagesList.Focus();
        e.Handled = true;
    }

    private void RecentButton_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = RecentButton, Placement = PlacementMode.Bottom };
        if (_vm.RecentFiles.Count == 0)
        {
            menu.Items.Add(new MenuItem { Header = L.T("Nessun file recente"), IsEnabled = false });
        }
        else
        {
            foreach (var f in _vm.RecentFiles)
            {
                menu.Items.Add(new MenuItem
                {
                    Header = Path.GetFileName(f),
                    ToolTip = f,
                    Command = _vm.OpenRecentCommand,
                    CommandParameter = f,
                });
            }
        }
        menu.IsOpen = true;
    }

    private void Thumb_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: PageViewModel page })
            _vm.RequestThumbnail(page);
    }

    // ================================================================== scorrimento e zoom

    private void OnPagesScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (_scroll == null) EnsureScrollViewer();
        UpdateCurrentPageFromScroll();
    }

    private void UpdateCurrentPageFromScroll()
    {
        if (_scroll == null || PageView.Live.Count == 0) return;
        var centerY = _scroll.ViewportHeight / 2;
        PageView? best = null;
        var bestDistance = double.MaxValue;

        foreach (var view in PageView.Live)
        {
            if (view.Page == null || !view.IsVisible) continue;
            Rect bounds;
            try
            {
                if (!_scroll.IsAncestorOf(view)) continue;
                bounds = view.TransformToAncestor(_scroll).TransformBounds(new Rect(0, 0, view.ActualWidth, view.ActualHeight));
            }
            catch (InvalidOperationException)
            {
                continue;
            }
            if (bounds.Top <= centerY && bounds.Bottom >= centerY)
            {
                best = view;
                break;
            }
            var d = Math.Min(Math.Abs(bounds.Top - centerY), Math.Abs(bounds.Bottom - centerY));
            if (d < bestDistance)
            {
                bestDistance = d;
                best = view;
            }
        }

        if (best?.Page != null && best.Page.Index != _vm.CurrentPageIndex)
            _vm.CurrentPageIndex = best.Page.Index;
    }

    private void OnPagesMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_vm.PageLocked && _vm.HasDocument)
        {
            _vm.ShowLockHint();
            e.Handled = true;
            return;
        }
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0 || !_vm.HasDocument) return;
        if (_scroll != null) _zoomAnchor = e.GetPosition(_scroll);
        var factor = e.Delta > 0 ? 1.1 : 1 / 1.1;
        _vm.SetZoom(_vm.Zoom * factor);
        e.Handled = true;
    }

    private void OnZoomChanging(double oldZoom, double newZoom)
    {
        if (_scroll == null) return;
        var anchor = _zoomAnchor ?? new Point(_scroll.ViewportWidth / 2, _scroll.ViewportHeight / 2);
        _zoomAnchor = null;

        var ratio = newZoom / oldZoom;
        var contentX = _scroll.HorizontalOffset + anchor.X;
        var contentY = _scroll.VerticalOffset + anchor.Y;

        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            _scroll.ScrollToHorizontalOffset(Math.Max(0, contentX * ratio - anchor.X));
            _scroll.ScrollToVerticalOffset(Math.Max(0, contentY * ratio - anchor.Y));
        });
    }

    // ================================================================== tocco: scorrimento e zoom a due dita

    private double _pinchScale = 1;
    private Point _pinchOrigin;

    private void OnManipulationStarting(object? sender, ManipulationStartingEventArgs e)
    {
        e.ManipulationContainer = PagesList;
        e.Mode = ManipulationModes.Translate | ManipulationModes.Scale;
        _pinchScale = 1;
        e.Handled = true;
    }

    private void OnManipulationDelta(object? sender, ManipulationDeltaEventArgs e)
    {
        if (_scroll == null || !_vm.HasDocument) return;
        if (_vm.PageLocked)
        {
            if (!e.IsInertial && e.Manipulators.Count() >= 2) _vm.ShowLockHint();
            e.Handled = true;
            return;
        }
        var fingers = e.Manipulators.Count();

        // con il dito che disegna (solo penna spento) un dito solo non scorre
        var panAllowed = _vm.PenOnly || _vm.Tool == ToolKind.Hand || fingers >= 2 || e.IsInertial;
        if (panAllowed)
        {
            var t = e.DeltaManipulation.Translation;
            _scroll.ScrollToHorizontalOffset(_scroll.HorizontalOffset - t.X);
            _scroll.ScrollToVerticalOffset(_scroll.VerticalOffset - t.Y);
        }

        var scale = e.DeltaManipulation.Scale.X;
        if (!e.IsInertial && fingers >= 2 && Math.Abs(scale - 1) > 0.0001)
        {
            var target = Math.Clamp(_vm.Zoom * _pinchScale * scale, MainViewModel.MinZoom, MainViewModel.MaxZoom);
            _pinchScale = target / _vm.Zoom;
            _pinchOrigin = e.ManipulationOrigin;
            // anteprima immediata con una trasformazione grafica; lo zoom vero si applica al rilascio
            PagesList.RenderTransform = new ScaleTransform(_pinchScale, _pinchScale, _pinchOrigin.X, _pinchOrigin.Y);
        }
        e.Handled = true;
    }

    private void OnManipulationInertiaStarting(object? sender, ManipulationInertiaStartingEventArgs e)
    {
        // inerzia solo per lo scorrimento, non per lo zoom
        e.TranslationBehavior.DesiredDeceleration = 0.0025;
        e.ExpansionBehavior.DesiredDeceleration = 1;
        ApplyPinchZoom();
        e.Handled = true;
    }

    private void OnManipulationCompleted(object? sender, ManipulationCompletedEventArgs e)
    {
        ApplyPinchZoom();
        e.Handled = true;
    }

    private void ApplyPinchZoom()
    {
        if (Math.Abs(_pinchScale - 1) < 0.001)
        {
            PagesList.RenderTransform = Transform.Identity;
            return;
        }
        PagesList.RenderTransform = Transform.Identity;
        if (_scroll != null) _zoomAnchor = PagesList.TranslatePoint(_pinchOrigin, _scroll);
        _vm.SetZoom(_vm.Zoom * _pinchScale);
        _pinchScale = 1;
    }

    private void OnPagesMouseDown(object sender, MouseButtonEventArgs e)
    {
        var handTool = e.ChangedButton == MouseButton.Left && _vm.Tool == ToolKind.Hand;
        var middle = e.ChangedButton == MouseButton.Middle;
        if (!(handTool || middle) || _scroll == null || !_vm.HasDocument) return;
        if (_vm.PageLocked)
        {
            _vm.ShowLockHint();
            e.Handled = true;
            return;
        }
        // il dito è gestito dallo scorrimento a tocco del ScrollViewer
        if (e.StylusDevice?.TabletDevice?.Type == TabletDeviceType.Touch) return;
        // non trascinare quando si clicca sulle barre di scorrimento
        if (e.OriginalSource is DependencyObject d && FindParent<ScrollBar>(d) != null) return;

        _panning = true;
        _panStart = e.GetPosition(_scroll);
        _panH = _scroll.HorizontalOffset;
        _panV = _scroll.VerticalOffset;
        PagesList.CaptureMouse();
        PagesList.Cursor = Cursors.SizeAll;
        e.Handled = true;
    }

    private void OnPagesMouseMove(object sender, MouseEventArgs e)
    {
        if (!_panning || _scroll == null) return;
        var p = e.GetPosition(_scroll);
        _scroll.ScrollToHorizontalOffset(_panH - (p.X - _panStart.X));
        _scroll.ScrollToVerticalOffset(_panV - (p.Y - _panStart.Y));
        e.Handled = true;
    }

    private void OnPagesMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_panning) return;
        EndPan();
        e.Handled = true;
    }

    private void EndPan()
    {
        if (!_panning) return;
        _panning = false;
        PagesList.ReleaseMouseCapture();
        PagesList.Cursor = null;
    }

    private static T? FindParent<T>(DependencyObject child) where T : DependencyObject
    {
        var current = child;
        while (current != null)
        {
            if (current is T t) return t;
            current = current is Visual || current is System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }
        return null;
    }

    // ================================================================== IMainView

    public double ViewportWidth
    {
        get
        {
            var sv = EnsureScrollViewer();
            return sv != null && sv.ViewportWidth > 0 ? sv.ViewportWidth : PagesList.ActualWidth;
        }
    }

    public double ViewportHeight
    {
        get
        {
            var sv = EnsureScrollViewer();
            return sv != null && sv.ViewportHeight > 0 ? sv.ViewportHeight : PagesList.ActualHeight;
        }
    }

    public double DpiScale => VisualTreeHelper.GetDpi(this).DpiScaleX;

    public void ScrollToPage(int pageIndex)
    {
        if (pageIndex < 0 || pageIndex >= _vm.Pages.Count) return;
        PagesList.ScrollIntoView(_vm.Pages[pageIndex]);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            var sv = EnsureScrollViewer();
            if (sv == null) return;
            if (PagesList.ItemContainerGenerator.ContainerFromIndex(pageIndex) is FrameworkElement c && sv.IsAncestorOf(c))
            {
                var top = c.TransformToAncestor(sv).Transform(new Point(0, 0)).Y;
                sv.ScrollToVerticalOffset(sv.VerticalOffset + top - 4);
            }
        });
    }

    public void BringIntoView(int pageIndex, PageRect rect)
    {
        ScrollToPage(pageIndex);
        Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () =>
        {
            var view = PageView.Live.FirstOrDefault(v => v.Page?.Index == pageIndex);
            view?.Surface.BringIntoView(new Rect(rect.X - 40, rect.Y - 80, rect.Width + 80, rect.Height + 160));
        });
    }

    public bool ApplyToSelection(uint? color, double? width)
    {
        var any = false;
        foreach (var v in PageView.Live.ToList())
            any |= v.ApplyToSelection(color, width);
        return any;
    }

    public bool DeleteSelection()
    {
        var any = false;
        foreach (var v in PageView.Live.ToList())
            any |= v.DeleteSelection();
        return any;
    }

    public void ClearSelection()
    {
        foreach (var v in PageView.Live.ToList()) v.ClearSelection();
    }

    public string? AskNoteText(string initial)
    {
        var dlg = new TextEditWindow(L.T("Nota"), $"{MainViewModel.UserDisplayName} · {MainViewModel.NowText}", initial, showFormat: false)
        {
            Owner = this,
        };
        return dlg.ShowDialog() == true ? dlg.Text : null;
    }

    public bool EditTextBox(TextBoxAnnotation box)
    {
        var dlg = new TextEditWindow(L.T("Casella di testo"), L.T("Il testo va a capo da solo nella larghezza della casella."),
            box.Text, showFormat: true, box.FontSize, box.Bold) { Owner = this };
        if (dlg.ShowDialog() != true) return false;
        box.Text = dlg.Text;
        box.FontSize = dlg.FontSizeValue;
        box.Bold = dlg.IsBold;
        return true;
    }

    public StampTemplate? AskTextStamp()
    {
        var dlg = new StampWindow { Owner = this };
        return dlg.ShowDialog() == true ? dlg.Result : null;
    }

    public string? AskImageFile()
    {
        var dlg = new OpenFileDialog
        {
            Title = L.T("Immagine per il timbro"),
            Filter = L.T("Immagini") + " (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg",
            CheckFileExists = true,
        };
        return dlg.ShowDialog(this) == true ? dlg.FileName : null;
    }

    public string? AskNewSignaturePassword()
    {
        var dlg = new PasswordWindow(L.T("Proteggi le tue firme"),
            L.T("Scegli una password: servirà ogni volta che apri S-PDF Note per usare le firme salvate."),
            wrongPassword: false, confirm: true, okText: L.T("Crea")) { Owner = this };
        return dlg.ShowDialog() == true ? dlg.Password : null;
    }

    public string? AskSignaturePassword(bool wrongPassword)
    {
        var dlg = new PasswordWindow(L.T("Le mie firme"), L.T("Inserisci la password della libreria firme."),
            wrongPassword, confirm: false, okText: L.T("Sblocca")) { Owner = this };
        return dlg.ShowDialog() == true ? dlg.Password : null;
    }

    public SavedSignature? AskNewSignature()
    {
        var dlg = new SignatureWindow(MainViewModel.UserDisplayName) { Owner = this };
        return dlg.ShowDialog() == true ? dlg.Result : null;
    }

    public void SetClipboardText(string text)
    {
        try { Clipboard.SetText(text); }
        catch (Exception ex) { AppPaths.Log("Appunti non disponibili: " + ex.Message); }
    }

    public void SetClipboard(string text, System.Windows.Media.Imaging.BitmapSource? image)
    {
        try
        {
            var data = new DataObject();
            data.SetText(text);
            if (image != null)
            {
                data.SetImage(image);
                // PNG: conserva la trasparenza (es. sfondo rimosso) nei programmi che lo leggono
                var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
                var png = new MemoryStream();
                encoder.Save(png);
                png.Position = 0;
                data.SetData("PNG", png);
            }
            Clipboard.SetDataObject(data, true);
        }
        catch (Exception ex) { AppPaths.Log("Appunti non disponibili: " + ex.Message); }
    }

    public Point? VisibleCenter(int pageIndex)
    {
        var view = PageView.Live.FirstOrDefault(v => v.Page?.Index == pageIndex);
        if (view?.Page == null || _scroll == null) return null;
        try
        {
            if (!_scroll.IsAncestorOf(view.Surface)) return null;
            var p = _scroll.TransformToDescendant(view.Surface)
                .Transform(new Point(_scroll.ViewportWidth / 2, _scroll.ViewportHeight / 2));
            var page = view.Page;
            var mx = Math.Min(60, page.WidthPt / 4);
            var my = Math.Min(60, page.HeightPt / 4);
            return new Point(Math.Clamp(p.X, mx, page.WidthPt - mx), Math.Clamp(p.Y, my, page.HeightPt - my));
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    public bool CopyInkSelection(bool cut)
    {
        foreach (var v in PageView.Live.ToList())
            if (v.CopySelection(cut)) return true;
        return false;
    }

    public bool PasteInk(int pageIndex, Point center)
    {
        var view = PageView.Live.FirstOrDefault(v => v.Page?.Index == pageIndex);
        return view != null && view.PasteInk(center);
    }

    public List<List<int>>? AskSplit(int pageCount)
    {
        var dlg = new SplitWindow(pageCount) { Owner = this };
        return dlg.ShowDialog() == true ? dlg.Result : null;
    }

    public string? AskFolder(string title)
    {
        var dlg = new OpenFolderDialog { Title = title };
        var current = _vm.Session?.OriginalPath;
        if (current != null && Path.GetDirectoryName(current) is { } dir && Directory.Exists(dir)) dlg.InitialDirectory = dir;
        return dlg.ShowDialog(this) == true ? dlg.FolderName : null;
    }

    public string[]? AskImageFiles()
    {
        var dlg = new OpenFileDialog
        {
            Title = L.T("Immagini per il nuovo PDF (una per pagina)"),
            Filter = L.T("Immagini") + " (*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff)|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff",
            Multiselect = true,
            CheckFileExists = true,
        };
        if (dlg.ShowDialog(this) != true) return null;
        // ordine naturale per nome (foto1, foto2, foto10)
        return dlg.FileNames.OrderBy(f => Path.GetFileName(f), NaturalComparer.Instance).ToArray();
    }

    /// <summary>Confronto "naturale": i numeri nei nomi si confrontano per valore.</summary>
    private sealed class NaturalComparer : IComparer<string>
    {
        public static readonly NaturalComparer Instance = new();

        public int Compare(string? a, string? b)
        {
            a ??= ""; b ??= "";
            int i = 0, j = 0;
            while (i < a.Length && j < b.Length)
            {
                if (char.IsDigit(a[i]) && char.IsDigit(b[j]))
                {
                    var si = i; while (i < a.Length && char.IsDigit(a[i])) i++;
                    var sj = j; while (j < b.Length && char.IsDigit(b[j])) j++;
                    var na = a[si..i].TrimStart('0'); var nb = b[sj..j].TrimStart('0');
                    if (na.Length != nb.Length) return na.Length.CompareTo(nb.Length);
                    var c = string.CompareOrdinal(na, nb);
                    if (c != 0) return c;
                }
                else
                {
                    var c = char.ToLowerInvariant(a[i]).CompareTo(char.ToLowerInvariant(b[j]));
                    if (c != 0) return c;
                    i++; j++;
                }
            }
            return (a.Length - i).CompareTo(b.Length - j);
        }
    }

    // ================================================================== menu pagine e documento

    private ContextMenu BuildPageMenu(PageViewModel page)
    {
        var menu = new ContextMenu();
        var editable = _vm.HasDocument && !_vm.IsReadOnly;
        var pages = _vm.PagesForMenu(page).OrderBy(p => p.Index).ToList();
        var many = pages.Count > 1;
        var indexes = pages.Select(p => p.Index).ToList();
        var first = pages[0];
        var last = pages[^1];

        MenuItem Item(string header, string icon, Action? action, bool enabled = true)
        {
            var item = new MenuItem { Header = header, IsEnabled = enabled };
            if (TryFindResource(icon) is Geometry g)
                item.Icon = new System.Windows.Shapes.Path
                {
                    Data = g, Stroke = (Brush)FindResource("InkTextBrush"), StrokeThickness = 1.6,
                    Width = 16, Height = 16, Stretch = Stretch.Uniform,
                    StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                };
            if (action != null) item.Click += (_, _) => action();
            return item;
        }
        void Add(string header, string icon, Action action, bool enabled = true) => menu.Items.Add(Item(header, icon, action, enabled));

        menu.Items.Add(new MenuItem
        {
            Header = many ? L.T("{0} pagine ({1})", pages.Count, MainViewModel.FormatRanges(indexes)) : L.T("Pagina {0}", page.Number),
            IsEnabled = false, FontWeight = FontWeights.SemiBold,
        });

        // condivisione: subito appiattita, con le app di Windows
        var share = Item(many ? L.T("Condividi {0} pagine", pages.Count) : L.T("Condividi pagina"), "IconShare", null, _vm.HasDocument);
        void ShareItem(string header, int how)
        {
            var it = new MenuItem { Header = header };
            it.Click += (_, _) => _ = SharePagesAsync(indexes, how);
            share.Items.Add(it);
        }
        ShareItem(L.T("Condivisione di Windows (Teams, WhatsApp, posta…)"), 0);
        ShareItem(L.T("Invia per e-mail (Outlook)"), 1);
        ShareItem(L.T("Copia come file (da incollare in una chat o cartella)"), 2);
        ShareItem(L.T("Salva con nome…"), 3);
        share.Items.Add(new Separator());
        var more = new MenuItem { Header = L.T("Altre opzioni…") };
        more.Click += (_, _) => _ = ShareAsync(indexes);
        share.Items.Add(more);
        menu.Items.Add(share);
        menu.Items.Add(new Separator());

        Add(L.T("Ruota a destra"), "IconRotate", () => _ = _vm.RotatePagesAsync(pages, 90), editable);
        Add(L.T("Ruota a sinistra"), "IconRotateLeft", () => _ = _vm.RotatePagesAsync(pages, -90), editable);
        menu.Items.Add(new Separator());
        var others = _vm.PageCount - pages.Count;
        Add(L.T("Sposta su"), "IconChevronUp", () => _ = _vm.MovePagesAsync(pages, Math.Max(0, first.Index - 1)), editable && first.Index > 0);
        Add(L.T("Sposta giù"), "IconChevronDown", () => _ = _vm.MovePagesAsync(pages, Math.Min(others, first.Index + 1)), editable && last.Index < _vm.PageCount - 1);
        Add(L.T("Sposta all'inizio"), "IconChevronUp", () => _ = _vm.MovePagesAsync(pages, 0), editable && first.Index > 0);
        Add(L.T("Sposta in fondo"), "IconChevronDown", () => _ = _vm.MovePagesAsync(pages, others), editable && last.Index < _vm.PageCount - 1);
        menu.Items.Add(new Separator());
        Add(many ? L.T("Duplica {0} pagine", pages.Count) : L.T("Duplica pagina"), "IconPages", () => _ = _vm.DuplicatePagesAsync(pages), editable);
        Add(many ? L.T("Copia {0} pagine (Ctrl+C)", pages.Count) : L.T("Copia pagina (Ctrl+C)"), "IconCopy", () => _ = _vm.CopyPagesAsync(pages), _vm.HasDocument);
        Add(MainViewModel.CopiedPageCount > 1 ? L.T("Incolla {0} pagine dopo (Ctrl+V)", MainViewModel.CopiedPageCount) : L.T("Incolla pagina dopo (Ctrl+V)"),
            "IconPaste", () => _ = _vm.PastePagesAsync(last), editable && MainViewModel.HasCopiedPages);
        menu.Items.Add(new Separator());
        Add(L.T("Inserisci pagina vuota prima"), "IconAddPage", () => _ = _vm.InsertBlankPageBeforeAsync(first), editable);
        Add(L.T("Inserisci pagina vuota dopo"), "IconAddPage", () => _ = _vm.InsertBlankPageAsync(last), editable);
        Add(L.T("Inserisci PDF dopo…"), "IconMerge", () => _ = _vm.InsertPdfAsync(last), editable);
        Add(many ? L.T("Estrai {0} pagine in un nuovo PDF…", pages.Count) : L.T("Estrai questa pagina…"), "IconSplit", () => _ = _vm.ExtractPagesAsync(indexes), _vm.HasDocument);
        Add(many ? L.T("Appiattisci le pagine selezionate…") : L.T("Appiattisci questa pagina…"), "IconFlatten", () => _ = _vm.FlattenPagesAsync(pages), editable);
        menu.Items.Add(new Separator());
        if (many)
            Add(L.T("Togli la selezione"), "IconClose", () => _vm.ClearPageSelection());
        Add(many ? L.T("Elimina {0} pagine", pages.Count) : L.T("Elimina pagina"), "IconTrash", () => _ = _vm.DeletePagesAsync(pages),
            editable && _vm.PageCount > pages.Count);
        return menu;
    }

    private void Thumb_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: PageViewModel page }) return;
        var mods = Keyboard.Modifiers;
        _vm.ThumbnailClicked(page, (mods & ModifierKeys.Shift) != 0, (mods & ModifierKeys.Control) != 0);
        ThumbList.Focus();
        e.Handled = true;
    }

    private void Thumb_ContextMenu(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: PageViewModel page } fe) return;
        var menu = BuildPageMenu(page);
        menu.PlacementTarget = fe;
        menu.IsOpen = true;
        e.Handled = true;
    }

    private void ThumbMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: PageViewModel page } fe) return;
        var menu = BuildPageMenu(page);
        menu.PlacementTarget = fe;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
        e.Handled = true;
    }

    private void ClearPageSelection_Click(object sender, RoutedEventArgs e)
    {
        _vm.PageSelectMode = false;
        _vm.ClearPageSelection();
    }

    private void SelRotateLeft_Click(object sender, RoutedEventArgs e) => _ = _vm.RotatePagesAsync(_vm.SelectedPages, -90);
    private void SelRotateRight_Click(object sender, RoutedEventArgs e) => _ = _vm.RotatePagesAsync(_vm.SelectedPages, 90);
    private void SelDelete_Click(object sender, RoutedEventArgs e) => _ = _vm.DeletePagesAsync(_vm.SelectedPages);
    private void SelShare_Click(object sender, RoutedEventArgs e) => _ = SharePagesAsync(_vm.SelectedPages.Select(p => p.Index).ToList(), 0);

    private void SelMore_Click(object sender, RoutedEventArgs e)
    {
        var sel = _vm.SelectedPages;
        if (sel.Count == 0) return;
        var menu = BuildPageMenu(sel[0]);
        menu.PlacementTarget = SelMoreButton;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void DocumentMenu_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = DocumentMenuButton, Placement = PlacementMode.Bottom };
        var has = _vm.HasDocument;
        var editable = has && !_vm.IsReadOnly;
        void Add(string header, Action action, bool enabled)
        {
            var item = new MenuItem { Header = header, IsEnabled = enabled };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        var current = has && _vm.Pages.Count > 0 ? _vm.Pages[Math.Clamp(_vm.CurrentPageIndex, 0, _vm.Pages.Count - 1)] : null;

        Add(L.T("Inserisci PDF in fondo…"), () => _ = _vm.InsertPdfAsync(null), editable);
        Add(L.T("Inserisci PDF dopo la pagina corrente…"), () => _ = _vm.InsertPdfAsync(current), editable && current != null);
        Add(L.T("Inserisci pagina vuota dopo la corrente"), () => _ = _vm.InsertBlankPageAsync(current), editable && current != null);
        menu.Items.Add(new Separator());
        Add(L.T("Duplica pagina corrente"), () => _ = _vm.DuplicatePagesAsync(new[] { current! }), editable && current != null);
        Add(L.T("Copia pagina corrente"), () => _ = _vm.CopyPagesAsync(new[] { current! }), has && current != null);
        Add(L.T("Incolla pagine copiate dopo la corrente"), () => _ = _vm.PastePagesAsync(current), editable && MainViewModel.HasCopiedPages);
        Add(L.T("Ruota pagina corrente a destra"), () => _ = _vm.RotatePageAsync(current, 90), editable && current != null);
        Add(L.T("Ruota pagina corrente a sinistra"), () => _ = _vm.RotatePageAsync(current, -90), editable && current != null);
        Add(L.T("Elimina pagina corrente"), () => _ = _vm.DeletePageAsync(current), editable && _vm.PageCount > 1);
        menu.Items.Add(new Separator());
        Add(L.T("Estrai pagina corrente…"), () => _ = _vm.ExtractPagesAsync(new[] { _vm.CurrentPageIndex }), has);
        Add(L.T("Dividi documento…"), () => _ = _vm.SplitAsync(), has && _vm.PageCount > 1);
        menu.Items.Add(new Separator());
        Add(L.T("Nuovo PDF da immagini…"), () => _ = _vm.NewFromImagesAsync(), !_vm.IsBusy);
        Add(L.T("Unisci PDF…"), () => _ = MergeDialogAsync(), !_vm.IsBusy);
        Add(L.T("Cerca in una cartella…"), () => _ = SearchFolderDialogAsync(), !_vm.IsBusy);
        Add(L.T("Rendi ricercabile il testo delle scansioni (OCR)…"), () => _ = _vm.OcrAsync(null), editable);
        Add(L.T("Esporta misure (Excel)…"), _vm.ExportMeasures, has);
        Add(L.T("Nuova scheda (Ctrl+T)"), NewTab, true);
        Add(L.T("Affianca due documenti"), SideBySide, has);
        Add(L.T("Due pagine affiancate (sì/no)"), ToggleTwoPages, has);
        Add(L.T("Presentazione (F5)"), StartPresentation, has);
        Add(L.T("Confronta con un altro PDF…"), () => _ = CompareAsync(), has);
        Add(L.T("Aggiungi pagina da fotocamera…"), () => _ = AddCameraPageAsync(), editable);
        menu.Items.Add(new Separator());
        Add(L.T("Condividi (Teams, WhatsApp, posta)…"), () => _ = ShareAsync(), has);
        Add(L.T("Stampa… (Ctrl+P)"), () => _ = PrintAsync(), has);
        Add(L.T("Esporta pagine come immagini…"), () => _ = _vm.ExportImagesAsync(), has);
        Add(L.T("Comprimi (copia più leggera)…"), () => _ = _vm.CompressAsync(), has);
        Add(L.T("Intestazioni, numeri di pagina e filigrana…"), () => _ = _vm.HeaderFooterAsync(), editable);
        Add(L.T("Salva una copia appiattita…"), () => _ = _vm.FlattenCopyAsync(), has);
        Add(L.T("Appiattisci il documento…"), () => _ = _vm.FlattenAsync(null), editable);
        Add(L.T("Appiattisci la pagina corrente…"), () => _ = _vm.FlattenAsync(current), editable && current != null);
        Add(L.T("Proteggi con password…"), () => _ = _vm.ProtectAsync(), has);
        Add(L.T("Salva una copia senza password…"), () => _ = _vm.RemoveProtectionAsync(), has);
        Add(L.T("Allegati…"), () => { _vm.ShowThumbnails = true; _vm.SideTab = SideTab.Attachments; }, has);
        menu.Items.Add(new Separator());
        Add(L.T("Imposta me come autore ({0})", MainViewModel.UserDisplayName), () => _vm.SetMeAsAuthor(), editable);
        Add(L.T("Personalizza la barra degli strumenti…"), CustomizeToolbar, true);
        Add(L.T("Impostazioni…"), () => Settings_Click(this, new RoutedEventArgs()), true);
        menu.Items.Add(new Separator());
        Add(L.T("Guida (F1)"), () => GuideWindow.ShowGuide(this), true);
        if (StoreInfo.IsPackaged || Updates.Available)
            Add(L.T("Controlla aggiornamenti…"), () => _ = UpdateChecker.CheckAsync(this, quiet: false), true);
        Add(L.T("Informazioni su S-PDF Note"), () => new AboutWindow(this).ShowDialog(), true);
        menu.IsOpen = true;
    }

    private void Favorite_RightClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: FavoriteItem f })
        {
            _vm.RemoveFavorite(f);
            e.Handled = true;
        }
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SettingsWindow(_vm) { Owner = this };
        dlg.ShowDialog();
    }

    public void ShowP7m(SPdf.Core.Documents.P7mContent content, bool alreadyOpen)
    {
        var dlg = new P7mWindow(_vm, content, alreadyOpen) { Owner = this };
        dlg.ShowDialog();
    }

    public string? AskBackgroundRemoval(string imageBase64)
    {
        var image = Services.ImageTools.Decode(imageBase64);
        if (image == null) return null;
        var dlg = new BackgroundRemovalWindow(image) { Owner = this };
        return dlg.ShowDialog() == true ? dlg.ResultBase64 : null;
    }

    public string? AskOpenNotebook(string folder)
    {
        var dlg = new OpenFileDialog
        {
            Title = L.T("Apri blocco appunti"),
            Filter = L.T("Blocchi appunti") + " (*.pdf)|*.pdf",
            CheckFileExists = true,
            InitialDirectory = folder,
        };
        return dlg.ShowDialog(this) == true ? dlg.FileName : null;
    }

    public string[]? AskOpenFiles()
    {
        var dlg = new OpenFileDialog
        {
            Title = L.T("Apri PDF (puoi sceglierne più di uno)"),
            Filter = L.T("Documenti PDF e firmati") + " (*.pdf;*.p7m)|*.pdf;*.p7m|" + L.T("Documenti PDF") + " (*.pdf)|*.pdf|" + L.T("File firmati") + " (*.p7m)|*.p7m|" + L.T("Tutti i file") + " (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = true,
        };
        var last = _vm.Settings.RecentFiles.FirstOrDefault();
        var lastDir = last != null ? Path.GetDirectoryName(last) : null;
        if (lastDir != null && Directory.Exists(lastDir)) dlg.InitialDirectory = lastDir;
        return dlg.ShowDialog(this) == true ? dlg.FileNames : null;
    }

    public string? AskOpenFile()
    {
        var dlg = new OpenFileDialog
        {
            Title = L.T("Apri PDF"),
            Filter = L.T("Documenti PDF e firmati") + " (*.pdf;*.p7m)|*.pdf;*.p7m|" + L.T("Documenti PDF") + " (*.pdf)|*.pdf|" + L.T("File firmati") + " (*.p7m)|*.p7m|" + L.T("Tutti i file") + " (*.*)|*.*",
            CheckFileExists = true,
        };
        var last = _vm.Settings.RecentFiles.FirstOrDefault();
        if (last != null)
        {
            var dir = Path.GetDirectoryName(last);
            if (dir != null && Directory.Exists(dir)) dlg.InitialDirectory = dir;
        }
        return dlg.ShowDialog(this) == true ? dlg.FileName : null;
    }

    public string? AskSaveFile(string suggestedName)
    {
        var dlg = new SaveFileDialog
        {
            Title = L.T("Salva PDF"),
            Filter = L.T("Documento PDF") + " (*.pdf)|*.pdf",
            FileName = suggestedName,
            DefaultExt = ".pdf",
            AddExtension = true,
            OverwritePrompt = true,
        };
        var current = _vm.Session?.OriginalPath ?? _vm.Session?.P7m?.SourcePath;
        if (current == null && _vm.Session != null && _vm.EnsureNotebookFolder() is { } notebooks)
            dlg.InitialDirectory = _vm.NotebookSaveFolder.StartsWith(notebooks, StringComparison.OrdinalIgnoreCase) ? _vm.NotebookSaveFolder : notebooks; // primo salvataggio di un quaderno: cartella dei blocchi appunti
        else
        {
            current ??= _vm.Settings.RecentFiles.FirstOrDefault();
            var dir = current != null ? Path.GetDirectoryName(current) : null;
            if (dir != null && Directory.Exists(dir)) dlg.InitialDirectory = dir;
        }
        return dlg.ShowDialog(this) == true ? dlg.FileName : null;
    }

    public NewDocumentOptions? AskNewDocument(NewDocumentOptions defaults)
    {
        var dlg = new NewDocumentWindow(defaults) { Owner = this };
        return dlg.ShowDialog() == true ? dlg.Result : null;
    }

    public string? AskPassword(string fileName, bool wrongPassword)
    {
        var dlg = new PasswordWindow(fileName, wrongPassword) { Owner = this };
        return dlg.ShowDialog() == true ? dlg.Password : null;
    }

    public MessageBoxResult Ask(string message, MessageBoxButton buttons, MessageBoxImage icon = MessageBoxImage.Question)
        => MessageBox.Show(this, L.Translate(message), L.T("S-PDF Note"), buttons, icon);

    public void ShowError(string message)
        => MessageBox.Show(this, L.Translate(message), L.T("S-PDF Note"), MessageBoxButton.OK, MessageBoxImage.Error);

    public void ShowInfo(string message)
        => MessageBox.Show(this, L.Translate(message), L.T("S-PDF Note"), MessageBoxButton.OK, MessageBoxImage.Information);
}
