using CommunityToolkit.Mvvm.Input;
using SPdf.Core.Settings;
using SPdf.Core;

namespace SPdf.App.ViewModels;

/// <summary>Tavolozze personalizzabili, colore libero e contagocce.</summary>
public sealed partial class MainViewModel
{
    /// <summary>Chiave della tavolozza dello strumento (il testo ha due tavolozze).</summary>
    private string PaletteKey(ToolKind tool) => tool == ToolKind.Text ? $"Text{_textMode}" : tool.ToString(); // no-L: chiave delle impostazioni

    public static string Hex(uint argb) => $"#{(argb >> 16) & 0xFF:X2}{(argb >> 8) & 0xFF:X2}{argb & 0xFF:X2}";

    /// <summary>Tavolozza dello strumento con i colori personalizzati al loro posto.</summary>
    private void FillPalette(ToolKind tool)
    {
        Palette.Clear();
        var baseColors = BasePaletteFor(tool);
        Settings.CustomPalettes.TryGetValue(PaletteKey(tool), out var custom);
        for (var i = 0; i < baseColors.Length; i++)
        {
            var c = custom != null && i < custom.Count && custom[i] != 0 ? custom[i] : 0;
            var (argb, name) = baseColors[i];
            Palette.Add(c != 0
                ? new ColorSwatch(c, L.T("Personalizzato {0} (tasto destro per cambiarlo)", Hex(c))) { Slot = i, IsCustomized = true }
                : new ColorSwatch(argb, name + L.T(" (tasto destro per personalizzarlo)")) { Slot = i });
        }
        foreach (var s in Palette) s.IsSelected = s.Argb == _currentColor;
    }

    private void RememberCustomColor(uint argb)
    {
        argb |= 0xFF000000;
        Settings.RecentCustomColors.Remove(argb);
        Settings.RecentCustomColors.Insert(0, argb);
        while (Settings.RecentCustomColors.Count > 8) Settings.RecentCustomColors.RemoveAt(8);
    }

    /// <summary>Usa un colore qualsiasi con lo strumento attivo (come toccare un colore della tavolozza).</summary>
    public void UseColor(uint argb)
    {
        argb |= 0xFF000000;
        SelectColor(new ColorSwatch(argb, Hex(argb)));
        foreach (var s in Palette) s.IsSelected = s.Argb == argb;
    }

    private IRelayCommand? _pickColorCommand, _eyedropperCommand;

    /// <summary>Cerchio "+": colore completamente libero.</summary>
    public IRelayCommand PickColorCommand => _pickColorCommand ??= new RelayCommand(() =>
    {
        if (_view == null) return;
        var c = _view.PickColor(_currentColor == 0 ? 0xFF111827 : _currentColor, Settings.RecentCustomColors, L.T("Colore personalizzato"));
        if (c == null) return;
        RememberCustomColor(c.Value);
        UseColor(c.Value);
        Settings.Save();
    });

    /// <summary>Tasto destro su un colore: lo sostituisce nella tavolozza dello strumento.</summary>
    public void CustomizeSwatch(ColorSwatch swatch)
    {
        if (_view == null || swatch.Slot < 0) return;
        var c = _view.PickColor(swatch.Argb, Settings.RecentCustomColors, L.T("Personalizza il colore della tavolozza"));
        if (c == null) return;
        var key = PaletteKey(_tool);
        var count = BasePaletteFor(_tool).Length;
        if (!Settings.CustomPalettes.TryGetValue(key, out var list)) Settings.CustomPalettes[key] = list = new List<uint>();
        while (list.Count < count) list.Add(0);
        list[swatch.Slot] = c.Value | 0xFF000000;
        RememberCustomColor(c.Value);
        Settings.Save();
        FillPalette(_tool);
        UseColor(c.Value);
    }

    public void ResetSwatch(ColorSwatch swatch)
    {
        if (swatch.Slot < 0 || !Settings.CustomPalettes.TryGetValue(PaletteKey(_tool), out var list) || swatch.Slot >= list.Count) return;
        list[swatch.Slot] = 0;
        if (list.All(x => x == 0)) Settings.CustomPalettes.Remove(PaletteKey(_tool));
        Settings.Save();
        FillPalette(_tool);
    }

    /// <summary>Impostazioni: tutte le tavolozze tornano ai colori originali.</summary>
    public void ResetAllPalettes()
    {
        Settings.CustomPalettes.Clear();
        Settings.Save();
        FillPalette(_tool);
    }

    /// <summary>Contagocce: il prossimo tocco sulla pagina sceglie il colore.</summary>
    public IRelayCommand EyedropperCommand => _eyedropperCommand ??= new RelayCommand(() =>
    {
        if (_view == null || !HasDocument) return;
        ShowStatus(L.T("Contagocce: tocca un punto della pagina per prenderne il colore (Esc per annullare)"));
        _view.StartEyedropper(c =>
        {
            UseColor(c);
            ShowStatus(L.T("Colore preso: {0}", Hex(c)));
        });
    });
}
