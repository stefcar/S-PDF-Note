using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using SPdf.Core.Settings;

namespace SPdf.App.Views;

/// <summary>Scheda: una finestra di S-PDF con il suo documento.</summary>
public sealed class TabInfo : INotifyPropertyChanged
{
    public required MainWindow Window { get; init; }

    public string Title => Window.TabTitle;

    private bool _isActive;
    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (_isActive == value) return;
            _isActive = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsActive)));
        }
    }

    public void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Title)));

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>
/// Documenti in schede: ogni scheda è una finestra; si vede solo quella attiva, nella stessa posizione.
/// "Affianca" mostra due schede una accanto all'altra (metà schermo ciascuna).
/// </summary>
public static class TabManager
{
    public static ObservableCollection<TabInfo> Tabs { get; } = new();

    public static bool SideBySide { get; private set; }

    public static void Register(MainWindow w)
    {
        Tabs.Add(new TabInfo { Window = w });
        w.Closed += (_, _) => OnClosed(w);
    }

    public static TabInfo? Find(MainWindow w) => Tabs.FirstOrDefault(t => t.Window == w);

    public static void RefreshTitles()
    {
        foreach (var t in Tabs) t.Refresh();
    }

    /// <summary>Nuova scheda (vuota o con un file), che diventa quella attiva.</summary>
    public static MainWindow Open(AppSettings settings, string? file, MainWindow from)
    {
        var w = new MainWindow(settings, file);
        Register(w);
        Activate(w, from);
        return w;
    }

    /// <summary>Scheda con questo file già aperto, se c'è.</summary>
    public static MainWindow? WithFile(string path) =>
        Tabs.Select(t => t.Window).FirstOrDefault(w => string.Equals(w.OpenPath, path, StringComparison.OrdinalIgnoreCase));

    public static void Activate(MainWindow target, MainWindow? from = null)
    {
        from ??= Tabs.FirstOrDefault(t => t.IsActive)?.Window;
        if (SideBySide) EndSideBySide();
        if (from != null && from != target && from.IsVisible)
        {
            CopyPlacement(from, target);
            if (!target.IsVisible) target.Show();
        }
        else if (!target.IsVisible)
        {
            target.Show();
        }
        target.Activate();
        foreach (var t in Tabs)
        {
            t.IsActive = t.Window == target;
            if (t.Window != target && t.Window.IsVisible) t.Window.Hide();
        }
    }

    /// <summary>
    /// La nuova scheda prende posizione, dimensione e stato di quella che si lascia, prima di comparire:
    /// la finestra resta ferma e cambia solo il contenuto.
    /// </summary>
    private static void CopyPlacement(Window from, Window target)
    {
        var bounds = from.WindowState == WindowState.Normal
            ? new Rect(from.Left, from.Top, from.ActualWidth, from.ActualHeight)
            : from.RestoreBounds;
        target.WindowStartupLocation = WindowStartupLocation.Manual;
        if (target.WindowState != WindowState.Normal) target.WindowState = WindowState.Normal;
        if (!bounds.IsEmpty && bounds.Width > 0 && bounds.Height > 0)
        {
            target.Left = bounds.Left;
            target.Top = bounds.Top;
            target.Width = bounds.Width;
            target.Height = bounds.Height;
        }
        target.WindowState = from.WindowState == WindowState.Minimized ? WindowState.Normal : from.WindowState;
    }

    /// <summary>Mostra la scheda attiva e quella indicata una accanto all'altra.</summary>
    public static void ShowSideBySide(MainWindow left, MainWindow right)
    {
        var area = SystemParameters.WorkArea;
        void Place(Window w, double x)
        {
            w.WindowState = WindowState.Normal;
            if (!w.IsVisible) w.Show();
            w.Left = x;
            w.Top = area.Top;
            w.Width = area.Width / 2;
            w.Height = area.Height;
        }
        Place(left, area.Left);
        Place(right, area.Left + area.Width / 2);
        SideBySide = true;
        foreach (var t in Tabs)
        {
            t.IsActive = t.Window == left || t.Window == right;
            if (!t.IsActive && t.Window.IsVisible) t.Window.Hide();
        }
        left.Activate();
    }

    public static void EndSideBySide()
    {
        SideBySide = false;
    }

    private static void OnClosed(MainWindow w)
    {
        var tab = Find(w);
        if (tab == null) return;
        var index = Tabs.IndexOf(tab);
        var wasActive = tab.IsActive;
        Tabs.Remove(tab);
        if (Tabs.Count == 0) return;
        if (wasActive && !Tabs.Any(t => t.IsActive && t.Window.IsVisible))
        {
            var next = Tabs[Math.Clamp(index - 1, 0, Tabs.Count - 1)].Window;
            next.WindowStartupLocation = WindowStartupLocation.Manual;
            if (w.WindowState == WindowState.Normal)
            {
                if (next.WindowState != WindowState.Normal) next.WindowState = WindowState.Normal;
                next.Left = w.Left; next.Top = w.Top; next.Width = w.ActualWidth; next.Height = w.ActualHeight;
            }
            else if (w.WindowState == WindowState.Maximized)
            {
                // massimizzata sullo stesso schermo
                if (next.WindowState != WindowState.Normal) next.WindowState = WindowState.Normal;
                next.Left = w.Left; next.Top = w.Top;
                next.WindowState = WindowState.Maximized;
            }
            SideBySide = false;
            Activate(next, null);
        }
    }
}
