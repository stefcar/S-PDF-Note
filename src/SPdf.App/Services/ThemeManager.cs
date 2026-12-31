using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Microsoft.Win32;
using SPdf.Core.Settings;

namespace SPdf.App.Services;

/// <summary>
/// Tema scuro: all'avvio, prima che si apra qualunque finestra, cambia i colori dei pennelli del tema.
/// Le pagine del PDF restano bianche (sono la carta).
/// </summary>
public static class ThemeManager
{
    public static bool IsDark { get; private set; }

    public static bool WindowsUsesDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch { return false; }
    }

    public static void Apply(Application app, AppTheme theme)
    {
        IsDark = theme == AppTheme.Dark || (theme == AppTheme.System && WindowsUsesDark());
        if (!IsDark) return;

        var colors = new Dictionary<string, string>
        {
            ["BrandSoftBrush"] = "#4A2528",
            ["NavyBrush"] = "#A9B8F5",
            ["InkTextBrush"] = "#E7E9F0",
            ["MutedBrush"] = "#A2A8BA",
            ["BorderBrush"] = "#3A3F4C",
            ["CanvasBrush"] = "#14161B",
            ["SurfaceBrush"] = "#23262E",
            ["HoverBrush"] = "#2E323C",
            ["PressedBrush"] = "#393E4A",
            ["OverlayBrush"] = "#B3101216",
        };
        foreach (var (key, hex) in colors)
        {
            var color = (Color)ColorConverter.ConvertFromString(hex);
            var dict = Owner(app.Resources, key);
            if (dict == null) continue;
            if (dict[key] is SolidColorBrush { IsFrozen: false } brush) brush.Color = color;
            else dict[key] = new SolidColorBrush(color);
        }

        // testo predefinito chiaro in tutte le finestre
        var text = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#E7E9F0"));
        text.Freeze();
        try
        {
            Control.ForegroundProperty.OverrideMetadata(typeof(Window),
                new FrameworkPropertyMetadata(text, FrameworkPropertyMetadataOptions.Inherits));
        }
        catch (Exception ex) { SPdf.Core.Settings.AppPaths.Log("Tema scuro: " + ex.Message); }

        // caselle di testo e di spunta leggibili sullo sfondo scuro
        var surface = (Brush)app.Resources["SurfaceBrush"];
        var border = (Brush)app.Resources["BorderBrush"];
        var tb = new Style(typeof(TextBox));
        tb.Setters.Add(new Setter(Control.BackgroundProperty, surface));
        tb.Setters.Add(new Setter(Control.ForegroundProperty, text));
        tb.Setters.Add(new Setter(Control.BorderBrushProperty, border));
        tb.Setters.Add(new Setter(TextBoxBase.CaretBrushProperty, text));
        app.Resources[typeof(TextBox)] = tb;
        var cb = new Style(typeof(CheckBox));
        cb.Setters.Add(new Setter(Control.ForegroundProperty, text));
        app.Resources[typeof(CheckBox)] = cb;
        var rb = new Style(typeof(RadioButton));
        rb.Setters.Add(new Setter(Control.ForegroundProperty, text));
        app.Resources[typeof(RadioButton)] = rb;
    }

    private static ResourceDictionary? Owner(ResourceDictionary root, string key)
    {
        foreach (var d in root.MergedDictionaries)
        {
            var found = Owner(d, key);
            if (found != null) return found;
        }
        return root.Contains(key) ? root : null;
    }
}
