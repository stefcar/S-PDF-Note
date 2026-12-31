using System.Windows.Ink;
using System.Windows.Media;
using CommunityToolkit.Mvvm.Input;
using SPdf.Core.Settings;
using SPdf.Core;

namespace SPdf.App.ViewModels;

/// <summary>Cosa cancella la gomma.</summary>
public enum EraserFilter { All, Highlighter, Pens, CurrentColor }

/// <summary>Gomma selettiva e lazo intelligente.</summary>
public partial class MainViewModel
{
    private EraserFilter _eraserFilter = EraserFilter.All;
    public EraserFilter EraserFilter
    {
        get => _eraserFilter;
        set
        {
            if (SetProperty(ref _eraserFilter, value))
            {
                OnPropertyChanged(nameof(EditingMode));
                OnPropertyChanged(nameof(EditingModeInverted));
                OnPropertyChanged(nameof(EraserFilterIndex));
                if (value != EraserFilter.All && _eraserMode == EraserMode.Point)
                    ShowStatus(L.T("Con un filtro la gomma cancella sempre il tratto intero"));
            }
        }
    }

    /// <summary>Indice per la casella a discesa della barra.</summary>
    public int EraserFilterIndex
    {
        get => (int)_eraserFilter;
        set => EraserFilter = (EraserFilter)Math.Clamp(value, 0, 3);
    }

    /// <summary>La gomma può cancellare questo tratto?</summary>
    public bool CanErase(Stroke stroke)
    {
        var da = stroke.DrawingAttributes;
        return _eraserFilter switch
        {
            EraserFilter.Highlighter => da.IsHighlighter,
            EraserFilter.Pens => !da.IsHighlighter,
            EraserFilter.CurrentColor => SameColor(da.Color, _currentColor),
            _ => true,
        };
    }

    private static bool SameColor(Color c, uint argb) =>
        c.R == (byte)(argb >> 16) && c.G == (byte)(argb >> 8) && c.B == (byte)argb;

    private IRelayCommand? _selectAllInkCommand, _selectSameColorCommand;

    public IRelayCommand SelectAllInkCommand => _selectAllInkCommand ??= new RelayCommand(() =>
    {
        if (_view == null || Pages.Count == 0) return;
        var n = _view.SelectInk(CurrentPageIndex, _ => true);
        ShowStatus(n == 0 ? L.T("Nessun tratto in questa pagina") : L.T("{0} tratti selezionati", n));
    });

    /// <summary>Seleziona i tratti dello stesso colore della selezione (o del colore attivo).</summary>
    public IRelayCommand SelectSameColorCommand => _selectSameColorCommand ??= new RelayCommand(() =>
    {
        if (_view == null || Pages.Count == 0) return;
        var page = CurrentPageIndex;
        var colors = new List<Color>();
        var sel = _view.SelectedInk();
        if (sel != null)
        {
            page = sel.Value.Page.Index;
            colors.AddRange(sel.Value.Strokes.Select(s => s.DrawingAttributes.Color).Distinct());
        }
        if (colors.Count == 0)
            colors.Add(Color.FromRgb((byte)(_currentColor >> 16), (byte)(_currentColor >> 8), (byte)_currentColor));
        var n = _view.SelectInk(page, s => colors.Any(c => c.R == s.DrawingAttributes.Color.R
            && c.G == s.DrawingAttributes.Color.G && c.B == s.DrawingAttributes.Color.B));
        ShowStatus(n == 0 ? L.T("Nessun tratto di quel colore") : L.T("{0} tratti dello stesso colore selezionati", n));
    });
}
