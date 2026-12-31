using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace SPdf.App.Views;

/// <summary>
/// Finestra stretta: i pulsanti che non stanno nelle barre passano nel menu "»", nello stesso ordine.
/// </summary>
public partial class MainWindow
{
    /// <summary>Pulsanti spostati nel menu "»" (nascosti solo per mancanza di spazio).</summary>
    private readonly List<FrameworkElement> _overflowed = new();
    private bool _overflowQueued;

    private void InitOverflow()
    {
        SizeChanged += (_, _) => QueueOverflow();
        // le barre possono cambiare larghezza anche senza che cambi la finestra (massimizzazione, documento aperto)
        if (HeaderLeft.Parent is FrameworkElement header) header.SizeChanged += (_, e) => { if (e.WidthChanged) QueueOverflow(); };
        if (ToolRow is { } tools) tools.SizeChanged += (_, e) => { if (e.WidthChanged) QueueOverflow(); };
        _vm.PropertyChanged += (_, e) =>
        {
            // la seconda barra cambia contenuto con lo strumento
            if (e.PropertyName is "Tool" or "IsInkTool" or "ShowWidthControls" or "HasDocument" or "IsReadOnly" or "HasSelectedObject") QueueOverflow();
        };
        QueueOverflow();
    }

    private void QueueOverflow()
    {
        if (_overflowQueued) return;
        _overflowQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            _overflowQueued = false;
            UpdateOverflow();
        }));
    }

    private void UpdateOverflow()
    {
        if (!IsLoaded) return;
        var hidden = new HashSet<string>(_vm.Settings.HiddenToolbarItems);
        foreach (var e in _overflowed)
            if (!_toolbarKeys.TryGetValue(e, out var k) || !hidden.Contains(k)) e.Visibility = Visibility.Visible;
        _overflowed.Clear();

        Fit(HeaderLeft.Parent as FrameworkElement, HeaderOverflow, HeaderCandidates(), hidden);
        FitToolRow(hidden);
    }

    /// <summary>
    /// Seconda barra: penne, colori, spessori e penne preferite restano sempre visibili.
    /// Il suggerimento in fondo usa solo lo spazio avanzato; poi si stringe il cursore dello spessore;
    /// solo dopo i pulsanti meno usati passano nel menu ».
    /// </summary>
    private FrameworkElement? ToolRow => (ToolGroupInk.Parent as FrameworkElement)?.Parent as FrameworkElement;

    private bool _overflowLogged;

    private void FitToolRow(HashSet<string> hidden)
    {
        var row = ToolRow;
        ToolHintText.MaxWidth = 0;          // il testo non conta come spazio occupato
        WidthSlider.Width = 120;
        ToolOverflow.Visibility = Visibility.Collapsed;
        if (row == null || !row.IsVisible || row.ActualWidth < 50) return;
        var available = row.ActualWidth - 4;

        if (ContentWidth(row) > available) WidthSlider.Width = 60;
        if (ContentWidth(row) > available)
        {
            ToolOverflow.Visibility = Visibility.Visible;
            foreach (var e in ToolCandidates())
            {
                if (e.Visibility != Visibility.Visible || hidden.Contains(_toolbarKeys[e])) continue;
                e.Visibility = Visibility.Collapsed;
                _overflowed.Add(e);
                if (ContentWidth(row) <= available) break;
            }
            if (!_overflowed.Any(o => o.Parent == ToolGroupInk || o.Parent == ToolGroupAnnot)) ToolOverflow.Visibility = Visibility.Collapsed;
        }
        var needed = ContentWidth(row);
        var free = available - needed - 20;
        ToolHintText.MaxWidth = free >= 120 ? Math.Min(460, free) : 0;
        if (!_overflowLogged || _overflowed.Count > 0)
        {
            _overflowLogged = true;
            SPdf.Core.Settings.AppPaths.Log($"Barra strumenti: disponibile {available:0}, occupato {needed:0}, nel menu » {_overflowed.Count} pulsanti");
        }
        row.InvalidateMeasure();
    }

    /// <summary>
    /// Larghezza naturale della seconda barra, senza il suggerimento. Si usano le misure dell'impaginazione vera
    /// (con l'altezza reale della barra): misurare "senza limiti" ingrandisce le icone e sbaglia il conto.
    /// </summary>
    private double ContentWidth(FrameworkElement row)
    {
        row.UpdateLayout();
        double total = 0;
        foreach (var child in LogicalTreeHelper.GetChildren(row).OfType<FrameworkElement>())
        {
            if (child.Visibility == Visibility.Collapsed) continue;
            if (child is StackPanel options && options.Children.Contains(ToolHintText))
            {
                // il pannello è tagliato dalla barra, i suoi pezzi no: la somma dei pezzi è lo spazio che servirebbe
                total += options.Margin.Left + options.Margin.Right;
                foreach (var part in options.Children.OfType<FrameworkElement>())
                    if (part != ToolHintText && part.Visibility != Visibility.Collapsed) total += part.DesiredSize.Width;
                continue;
            }
            total += child.DesiredSize.Width;
        }
        return total;
    }

    private static double Needed(FrameworkElement row)
    {
        row.Measure(new Size(double.PositiveInfinity, row.ActualHeight > 0 ? row.ActualHeight : double.PositiveInfinity));
        return row.DesiredSize.Width;
    }

    /// <summary>Ordine in cui i pulsanti lasciano la barra: prima quelli in fondo, mai il primo di ogni gruppo.</summary>
    private IEnumerable<FrameworkElement> HeaderCandidates()
    {
        var left = Buttons(HeaderLeft).ToList();
        var right = Buttons(HeaderRight).ToList();
        return left.Skip(3).Reverse().Concat(right).Concat(left.Take(3).Skip(1).Reverse());
    }

    /// <summary>Prima gli strumenti di annotazione (tranne Seleziona), poi laser, lazo, gomma, linea; le penne per ultime.</summary>
    private IEnumerable<FrameworkElement> ToolCandidates() =>
        Buttons(ToolGroupAnnot).Skip(1).Reverse().Concat(Buttons(ToolGroupInk).Skip(1).Reverse());

    private IEnumerable<FrameworkElement> Buttons(Panel panel) =>
        panel.Children.OfType<FrameworkElement>().Where(e => _toolbarKeys.ContainsKey(e));

    private void Fit(FrameworkElement? row, Button overflow, IEnumerable<FrameworkElement> candidates, HashSet<string> hidden)
    {
        overflow.Visibility = Visibility.Collapsed;
        if (row == null || row.ActualWidth < 50) return;
        var available = row.ActualWidth - 4;
        if (Needed(row) <= available) return;

        overflow.Visibility = Visibility.Visible;
        foreach (var e in candidates)
        {
            if (e.Visibility != Visibility.Visible || hidden.Contains(_toolbarKeys[e])) continue;
            e.Visibility = Visibility.Collapsed;
            _overflowed.Add(e);
            if (Needed(row) <= available) break;
        }
        if (_overflowed.Count == 0) overflow.Visibility = Visibility.Collapsed;
        row.InvalidateMeasure();
    }

    private void Overflow_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button) return;
        var row = button == HeaderOverflow ? new[] { HeaderLeft, HeaderRight } : new Panel[] { ToolGroupInk, ToolGroupAnnot };
        var menu = new ContextMenu { PlacementTarget = button, Placement = PlacementMode.Bottom };
        foreach (var panel in row)
            foreach (var item in panel.Children.OfType<ButtonBase>().Where(b => _overflowed.Contains(b)))
            {
                var mi = new MenuItem
                {
                    Header = item.ToolTip as string ?? "",
                    Icon = IconOf(item),
                    IsEnabled = item.IsEnabled && (item.Parent as FrameworkElement)?.IsEnabled != false,
                    IsCheckable = item is ToggleButton,
                    IsChecked = item is ToggleButton { IsChecked: true },
                };
                var target = item;
                mi.Click += (_, _) => Invoke(target);
                menu.Items.Add(mi);
            }
        if (menu.Items.Count == 0) return;
        menu.IsOpen = true;
    }

    private static readonly System.Reflection.MethodInfo? OnClickMethod =
        typeof(ButtonBase).GetMethod("OnClick", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

    /// <summary>Esegue il pulsante come se fosse stato premuto (scelta, spunta, comando e clic).</summary>
    private static void Invoke(ButtonBase b)
    {
        if (OnClickMethod != null)
        {
            OnClickMethod.Invoke(b, null);
            return;
        }
        if (b is RadioButton r) r.IsChecked = true;
        else if (b is ToggleButton t) t.IsChecked = t.IsChecked != true;
        else if (b.Command != null) { if (b.Command.CanExecute(b.CommandParameter)) b.Command.Execute(b.CommandParameter); }
        else b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, b));
    }
}
