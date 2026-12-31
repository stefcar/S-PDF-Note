using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SPdf.App.ViewModels;
using SPdf.Core;

namespace SPdf.App.Views;

/// <summary>Documenti in schede e vista affiancata.</summary>
public partial class MainWindow
{
    /// <summary>Titolo della scheda.</summary>
    public string TabTitle => _vm.HasDocument ? _vm.DocumentName : L.T("Nuova scheda");

    /// <summary>File aperto in questa scheda (originale o .p7m).</summary>
    public string? OpenPath => _vm.Session?.P7m?.SourcePath ?? _vm.Session?.OriginalPath;

    private void InitTabs()
    {
        TabsList.ItemsSource = TabManager.Tabs;
        TabManager.Tabs.CollectionChanged += OnTabsChanged;
        Closed += (_, _) => TabManager.Tabs.CollectionChanged -= OnTabsChanged;
        UpdateTabStrip();

        _vm.OpenInNewTab = path =>
        {
            if (TabManager.WithFile(path) is { } open && open != this)
            {
                TabManager.Activate(open, this);
                return true;
            }
            if (!_vm.HasDocument || TabManager.WithFile(path) == this) return false;
            TabManager.Open(_vm.Settings, path, this);
            return true;
        };
        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MainViewModel.DocumentName) or nameof(MainViewModel.HasDocument))
            {
                TabManager.RefreshTitles();
                UpdateTabStrip();
            }
        };
    }

    private void OnTabsChanged(object? sender, NotifyCollectionChangedEventArgs e) => UpdateTabStrip();

    /// <summary>La barra delle schede si vede appena c'è un documento aperto (o più schede).</summary>
    private void UpdateTabStrip() =>
        TabStrip.Visibility = TabManager.Tabs.Count > 1 || _vm.HasDocument ? Visibility.Visible : Visibility.Collapsed;

    private void NewTab_Click(object sender, RoutedEventArgs e) => NewTab();

    public void NewTab() => TabManager.Open(_vm.Settings, null, this);

    private void Tab_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TabInfo t } && t.Window != this)
            TabManager.Activate(t.Window, this);
    }

    private void CloseTab_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TabInfo t }) t.Window.Close();
        e.Handled = true;
    }

    private void Tab_Menu(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: TabInfo t } fe) return;
        var menu = new ContextMenu { PlacementTarget = fe };
        var side = new MenuItem { Header = L.T("Affianca a questa scheda"), IsEnabled = t.Window != this };
        side.Click += (_, _) => TabManager.ShowSideBySide(this, t.Window);
        var close = new MenuItem { Header = L.T("Chiudi") };
        close.Click += (_, _) => t.Window.Close();
        var others = new MenuItem { Header = L.T("Chiudi le altre schede"), IsEnabled = TabManager.Tabs.Count > 1 };
        others.Click += (_, _) =>
        {
            foreach (var w in TabManager.Tabs.Select(x => x.Window).Where(w => w != t.Window).ToList()) w.Close();
        };
        menu.Items.Add(side);
        menu.Items.Add(new Separator());
        menu.Items.Add(close);
        menu.Items.Add(others);
        menu.IsOpen = true;
        e.Handled = true;
    }

    /// <summary>Ctrl+Tab / Ctrl+Maiusc+Tab: scheda successiva o precedente.</summary>
    private void CycleTab(int direction)
    {
        var tabs = TabManager.Tabs;
        if (tabs.Count < 2) return;
        var i = tabs.IndexOf(TabManager.Find(this)!);
        var next = tabs[(i + direction + tabs.Count) % tabs.Count].Window;
        TabManager.Activate(next, this);
    }

    /// <summary>Affianca: due documenti fianco a fianco (sceglie l'altra scheda o ne apre una).</summary>
    public void SideBySide()
    {
        var other = TabManager.Tabs.Select(t => t.Window).FirstOrDefault(w => w != this);
        if (other == null)
        {
            var path = AskOpenFile();
            if (path == null) return;
            other = new MainWindow(_vm.Settings, path);
            TabManager.Register(other);
        }
        TabManager.ShowSideBySide(this, other);
    }

    private bool _twoPages;

    /// <summary>Due pagine affiancate (documenti fino a 30 pagine: tutte le pagine restano caricate).</summary>
    public void ToggleTwoPages()
    {
        if (!_twoPages && _vm.PageCount > 30)
        {
            ShowInfo(L.T("La vista a due pagine è disponibile per documenti fino a 30 pagine.\n\nPer documenti più lunghi usa \"Affianca due documenti\" o riduci lo zoom."));
            return;
        }
        _twoPages = !_twoPages;
        var factory = _twoPages
            ? new FrameworkElementFactory(typeof(System.Windows.Controls.Primitives.UniformGrid))
            : new FrameworkElementFactory(typeof(VirtualizingStackPanel));
        if (_twoPages) factory.SetValue(System.Windows.Controls.Primitives.UniformGrid.ColumnsProperty, 2);
        PagesList.ItemsPanel = new ItemsPanelTemplate(factory);
        ScrollViewer.SetCanContentScroll(PagesList, !_twoPages);
        _vm.ShowStatus(_twoPages ? L.T("Due pagine affiancate") : L.T("Una pagina per riga"));
        if (_twoPages) _vm.FitPageCommand.Execute(null);
    }
}
