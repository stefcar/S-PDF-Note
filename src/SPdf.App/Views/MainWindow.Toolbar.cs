using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using SPdf.Core;
using Path = System.Windows.Shapes.Path;

namespace SPdf.App.Views;

/// <summary>Barra degli strumenti personalizzabile: si possono nascondere i pulsanti che non si usano.</summary>
public partial class MainWindow
{
    /// <summary>Avvisa tutte le schede quando cambia la barra.</summary>
    private static event Action? ToolbarChanged;

    private bool _toolbarHooked;

    /// <summary>Chiave di ogni pulsante, presa dal testo italiano prima della traduzione: le scelte valgono in ogni lingua.</summary>
    private readonly Dictionary<FrameworkElement, string> _toolbarKeys = new();

    private static readonly string[] ToolbarGroupNames = { "HeaderLeft", "HeaderRight", "ToolGroupInk", "ToolGroupAnnot" };

    private Panel GroupPanel(string name) => name switch
    {
        "HeaderLeft" => HeaderLeft, "HeaderRight" => HeaderRight, "ToolGroupInk" => ToolGroupInk, _ => ToolGroupAnnot,
    };

    /// <summary>Da chiamare dopo InitializeComponent e prima di tradurre la finestra.</summary>
    private void CaptureToolbarKeys()
    {
        foreach (var name in ToolbarGroupNames)
            foreach (var child in GroupPanel(name).Children.OfType<ButtonBase>())
            {
                if (child == HeaderOverflow || child == ToolOverflow) continue;
                var tip = child.ToolTip as string;
                if (string.IsNullOrWhiteSpace(tip) || tip == "Impostazioni") continue; // no-L: Impostazioni resta sempre visibile
                _toolbarKeys[child] = name + ":" + tip;
            }
    }

    /// <summary>Pulsanti personalizzabili: (gruppo, chiave, descrizione, elemento).</summary>
    private IEnumerable<(string Group, string Key, string Label, FrameworkElement Element)> ToolbarItems()
    {
        var titles = new Dictionary<string, string>
        {
            ["HeaderLeft"] = L.T("File e modifica"),
            ["HeaderRight"] = L.T("Ricerca e visualizzazione"),
            ["ToolGroupInk"] = L.T("Penne e gomma"),
            ["ToolGroupAnnot"] = L.T("Annotazioni"),
        };
        foreach (var name in ToolbarGroupNames)
            foreach (var child in GroupPanel(name).Children.OfType<FrameworkElement>())
                if (_toolbarKeys.TryGetValue(child, out var key))
                    yield return (titles[name], key, child.ToolTip as string ?? key, child);
    }

    private void InitToolbarCustomization()
    {
        ApplyToolbar();
        if (_toolbarHooked) return;
        _toolbarHooked = true;
        Action handler = () => Dispatcher.BeginInvoke(new Action(ApplyToolbar));
        ToolbarChanged += handler;
        Closed += (_, _) => ToolbarChanged -= handler;

        foreach (var panel in new Panel[] { HeaderLeft, HeaderRight, ToolGroupInk, ToolGroupAnnot })
        {
            var menu = new ContextMenu();
            var item = new MenuItem { Header = L.T("Personalizza la barra degli strumenti…") };
            item.Click += (_, _) => CustomizeToolbar();
            menu.Items.Add(item);
            panel.ContextMenu = menu;
        }
    }

    private void ApplyToolbar()
    {
        var hidden = new HashSet<string>(_vm.Settings.HiddenToolbarItems);
        foreach (var (_, key, _, element) in ToolbarItems())
            element.Visibility = hidden.Contains(key) ? Visibility.Collapsed : Visibility.Visible;
        _overflowed.Clear();
        UpdateOverflow();
    }

    private void CustomizeToolbar()
    {
        var items = ToolbarItems().ToList();
        var hidden = new HashSet<string>(_vm.Settings.HiddenToolbarItems);
        var surface = (Brush)FindResource("SurfaceBrush");
        var muted = (Brush)FindResource("MutedBrush");

        var list = new StackPanel { Margin = new Thickness(20, 8, 20, 8) };
        var boxes = new List<(string Key, CheckBox Box)>();
        foreach (var group in items.GroupBy(i => i.Group))
        {
            list.Children.Add(new TextBlock
            {
                Text = group.Key.ToUpperInvariant(), FontSize = 11, FontWeight = FontWeights.SemiBold,
                Foreground = muted, Margin = new Thickness(0, 12, 0, 4),
            });
            foreach (var (_, key, label, element) in group)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                if (IconOf(element) is { } icon) row.Children.Add(icon);
                row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 380 });
                var box = new CheckBox { Content = row, IsChecked = !hidden.Contains(key), Margin = new Thickness(0, 3, 0, 3), VerticalContentAlignment = VerticalAlignment.Center };
                boxes.Add((key, box));
                list.Children.Add(box);
            }
        }

        var dlg = new Window
        {
            Title = L.T("Personalizza la barra degli strumenti"),
            Owner = this, Width = 500, Height = 640, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = surface, ResizeMode = ResizeMode.CanResize, ShowInTaskbar = false,
            FontFamily = (FontFamily)FindResource("UiFont"),
        };
        var root = new DockPanel();
        var header = new TextBlock
        {
            Text = L.T("Togli la spunta ai pulsanti che non usi: spariscono dalla barra in tutte le schede. Le scorciatoie da tastiera restano attive."),
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(20, 16, 20, 4), Foreground = muted,
        };
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(20, 10, 20, 16) };
        var reset = new Button { Content = L.T("Mostra tutti"), Style = (Style)FindResource("SecondaryButton"), Margin = new Thickness(0, 0, 8, 0) };
        reset.Click += (_, _) => { foreach (var (_, b) in boxes) b.IsChecked = true; };
        var ok = new Button { Content = L.T("Applica"), Style = (Style)FindResource("PrimaryButton"), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        ok.Click += (_, _) => dlg.DialogResult = true;
        var cancel = new Button { Content = L.T("Annulla"), Style = (Style)FindResource("SecondaryButton"), IsCancel = true };
        buttons.Children.Add(reset);
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        root.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        dlg.Content = root;

        if (dlg.ShowDialog() != true) return;
        // le chiavi di altri pulsanti (es. di versioni future) restano come sono
        var known = new HashSet<string>(boxes.Select(b => b.Key));
        var keep = _vm.Settings.HiddenToolbarItems.Where(k => !known.Contains(k)).ToList();
        keep.AddRange(boxes.Where(b => b.Box.IsChecked != true).Select(b => b.Key));
        _vm.Settings.HiddenToolbarItems = keep;
        _vm.Settings.Save();
        ApplyToolbar();
        ToolbarChanged?.Invoke();
    }

    /// <summary>Copia dell'icona del pulsante per l'elenco.</summary>
    private FrameworkElement? IconOf(FrameworkElement element)
    {
        var path = (element as ContentControl)?.Content as Path
                   ?? ((element as ContentControl)?.Content as Panel)?.Children.OfType<Path>().FirstOrDefault();
        if (path == null) return null;
        return new Path
        {
            Data = path.Data, Style = (Style)FindResource("SmallIconPath"), Margin = new Thickness(0, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
    }
}
