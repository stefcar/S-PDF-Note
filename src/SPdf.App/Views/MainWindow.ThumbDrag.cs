using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using SPdf.App.ViewModels;

namespace SPdf.App.Views;

/// <summary>
/// Trascinamento delle miniature: sposta la pagina (o le pagine selezionate) nel punto indicato dalla linea.
/// Trascinando nelle miniature di un'altra scheda le pagine vengono copiate lì.
/// </summary>
public partial class MainWindow
{
    private const string PageDragFormat = "SPdf.PageDrag";

    private sealed record PageDrag(MainViewModel Source, List<PageViewModel> Pages);

    private Point _dragStart;
    private PageViewModel? _dragPage;
    private InsertionAdorner? _insertion;

    private void SetupThumbDrag()
    {
        ThumbList.AllowDrop = true;
        ThumbList.PreviewMouseLeftButtonDown += (_, e) =>
        {
            _dragStart = e.GetPosition(ThumbList);
            _dragPage = (e.OriginalSource as DependencyObject) is { } d && ItemsControl.ContainerFromElement(ThumbList, d) is ListBoxItem { DataContext: PageViewModel p } ? p : null;
        };
        ThumbList.PreviewMouseMove += ThumbList_PreviewMouseMove;
        ThumbList.DragOver += ThumbList_DragOver;
        ThumbList.DragLeave += (_, _) => HideInsertion();
        ThumbList.Drop += ThumbList_Drop;
    }

    private void ThumbList_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragPage == null || e.LeftButton != MouseButtonState.Pressed || !_vm.HasDocument) return;
        // col dito si scorre l'elenco: si trascina con mouse e penna
        if (e.StylusDevice != null && e.StylusDevice.TabletDevice?.Type == TabletDeviceType.Touch) return;
        var d = e.GetPosition(ThumbList) - _dragStart;
        if (Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance * 3 && Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance * 3) return;

        var page = _dragPage;
        _dragPage = null;
        var pages = _vm.PagesForMenu(page).OrderBy(p => p.Index).ToList();
        var data = new DataObject(PageDragFormat, new PageDrag(_vm, pages));
        try { DragDrop.DoDragDrop(ThumbList, data, DragDropEffects.Move | DragDropEffects.Copy); }
        finally { HideInsertion(); }
        e.Handled = true;
    }

    /// <summary>Posizione d'inserimento (0…numero di pagine) e quota della linea nell'elenco.</summary>
    private (int Index, double Y) InsertionPoint(DragEventArgs e)
    {
        var count = _vm.Pages.Count;
        for (var i = 0; i < count; i++)
        {
            if (ThumbList.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement item || !item.IsVisible) continue;
            var top = item.TranslatePoint(new Point(0, 0), ThumbList).Y;
            var h = item.ActualHeight;
            var y = e.GetPosition(ThumbList).Y;
            if (y < top + h / 2) return (i, top);
            if (y < top + h) return (i + 1, top + h);
        }
        // oltre l'ultima visibile
        var last = count > 0 ? ThumbList.ItemContainerGenerator.ContainerFromIndex(count - 1) as FrameworkElement : null;
        var bottom = last != null && last.IsVisible ? last.TranslatePoint(new Point(0, last.ActualHeight), ThumbList).Y : ThumbList.ActualHeight - 4;
        var pos = e.GetPosition(ThumbList).Y;
        return pos < 20 ? (FirstVisibleIndex(), 2) : (count, Math.Min(bottom, ThumbList.ActualHeight - 2));
    }

    private int FirstVisibleIndex()
    {
        for (var i = 0; i < _vm.Pages.Count; i++)
            if (ThumbList.ItemContainerGenerator.ContainerFromIndex(i) is FrameworkElement { IsVisible: true }) return i;
        return 0;
    }

    private void ThumbList_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(PageDragFormat) is not PageDrag drag || _vm.IsReadOnly || !_vm.HasDocument)
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            return;
        }
        e.Effects = drag.Source == _vm ? DragDropEffects.Move : DragDropEffects.Copy;
        var (_, y) = InsertionPoint(e);
        ShowInsertion(y);
        AutoScroll(e);
        e.Handled = true;
    }

    private void AutoScroll(DragEventArgs e)
    {
        var sv = FindChild<ScrollViewer>(ThumbList);
        if (sv == null) return;
        var y = e.GetPosition(ThumbList).Y;
        if (y < 30) sv.ScrollToVerticalOffset(sv.VerticalOffset - 12);
        else if (y > ThumbList.ActualHeight - 30) sv.ScrollToVerticalOffset(sv.VerticalOffset + 12);
    }

    private async void ThumbList_Drop(object sender, DragEventArgs e)
    {
        HideInsertion();
        if (e.Data.GetData(PageDragFormat) is not PageDrag drag || _vm.IsReadOnly || !_vm.HasDocument) return;
        var (index, _) = InsertionPoint(e);
        e.Handled = true;
        if (drag.Source == _vm)
        {
            // posizione nel documento senza le pagine spostate
            var before = _vm.Pages.Take(index).Count(p => !drag.Pages.Contains(p));
            await _vm.MovePagesAsync(drag.Pages, before);
        }
        else
        {
            await drag.Source.CopyPagesAsync(drag.Pages);
            await _vm.PastePagesAtAsync(index - 1);
            Activate();
        }
    }

    private void ShowInsertion(double y)
    {
        var layer = AdornerLayer.GetAdornerLayer(ThumbList);
        if (layer == null) return;
        if (_insertion == null)
        {
            _insertion = new InsertionAdorner(ThumbList, (Brush)FindResource("BrandBrush"));
            layer.Add(_insertion);
        }
        _insertion.Y = y;
    }

    private void HideInsertion()
    {
        if (_insertion == null) return;
        AdornerLayer.GetAdornerLayer(ThumbList)?.Remove(_insertion);
        _insertion = null;
    }

    private static T? FindChild<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is T t) return t;
            if (FindChild<T>(c) is { } found) return found;
        }
        return null;
    }

    /// <summary>Linea che mostra dove andranno le pagine.</summary>
    private sealed class InsertionAdorner : Adorner
    {
        private readonly Pen _pen;
        private double _y;

        public InsertionAdorner(UIElement element, Brush brush) : base(element)
        {
            IsHitTestVisible = false;
            _pen = new Pen(brush, 3) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            _pen.Freeze();
        }

        public double Y
        {
            get => _y;
            set { _y = value; InvalidateVisual(); }
        }

        protected override void OnRender(DrawingContext dc)
        {
            var w = AdornedElement.RenderSize.Width;
            dc.DrawLine(_pen, new Point(10, _y), new Point(w - 10, _y));
            dc.DrawEllipse(_pen.Brush, null, new Point(10, _y), 4, 4);
        }
    }
}
