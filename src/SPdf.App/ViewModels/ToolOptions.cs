using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using SPdf.App.Ink;
using SPdf.Core.Settings;
using SPdf.Core;

namespace SPdf.App.ViewModels;

/// <summary>Colore della tavolozza.</summary>
public sealed class ColorSwatch : ObservableObject
{
    public uint Argb { get; }
    public string Name { get; }
    public SolidColorBrush Brush { get; }

    private bool _isSelected;
    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    /// <summary>Posizione nella tavolozza (-1 = colore libero).</summary>
    public int Slot { get; init; } = -1;

    /// <summary>Colore cambiato dall'utente al posto di quello originale.</summary>
    public bool IsCustomized { get; init; }

    public ColorSwatch(uint argb, string name)
    {
        Argb = argb;
        Name = name;
        Brush = new SolidColorBrush(InkTools.ToColor(argb));
        Brush.Freeze();
    }
}

/// <summary>Spessore rapido mostrato come pallino.</summary>
public sealed class WidthPreset : ObservableObject
{
    public double Width { get; }

    /// <summary>Diametro del pallino nell'interfaccia (DIP).</summary>
    public double DotSize { get; }

    public string Label { get; }

    private bool _isSelected;
    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    public WidthPreset(double width, double maxWidth)
    {
        Width = width;
        DotSize = 4 + 16 * Math.Sqrt(width / maxWidth);
        Label = width.ToString("0.##") + " pt";
    }
}

public static class Palettes
{
    public static readonly (uint Argb, string Name)[] Ink =
    {
        (0xFF111827, L.T("Nero")),
        (0xFF1F2B5B, L.T("Blu inchiostro")),
        (0xFF2563EB, L.T("Blu")),
        (0xFF0EA5E9, L.T("Azzurro")),
        (0xFFE5484D, L.T("Rosso")),
        (0xFFF97316, L.T("Arancio")),
        (0xFF16A34A, L.T("Verde")),
        (0xFF7C3AED, L.T("Viola")),
        (0xFF92400E, L.T("Marrone")),
        (0xFF6B7280, L.T("Grigio")),
    };

    public static readonly (uint Argb, string Name)[] Highlighter =
    {
        (0xFFFFD43B, L.T("Giallo")),
        (0xFF86EFAC, L.T("Verde")),
        (0xFF7DD3FC, L.T("Azzurro")),
        (0xFFF9A8D4, L.T("Rosa")),
        (0xFFFDBA74, L.T("Arancio")),
        (0xFFC4B5FD, L.T("Lilla")),
    };

    public static readonly (uint Argb, string Name)[] Laser =
    {
        (0xFFFF2D2D, L.T("Rosso")),
        (0xFF22C55E, L.T("Verde")),
        (0xFF3B82F6, L.T("Blu")),
        (0xFFEC4899, L.T("Magenta")),
        (0xFFFACC15, L.T("Giallo")),
    };

    public static double[] WidthsFor(ToolKind tool) => tool switch
    {
        ToolKind.Marker => new[] { 2.0, 3.0, 4.0, 6.0, 9.0 },
        ToolKind.Highlighter => new[] { 8.0, 12.0, 16.0, 22.0 },
        ToolKind.Fountain => new[] { 0.8, 1.5, 2.2, 3.0, 4.5 },
        ToolKind.Shape => new[] { 1.0, 2.0, 3.0, 5.0, 8.0 },
        _ => new[] { 0.8, 1.2, 1.6, 2.4, 3.5 },
    };
}
