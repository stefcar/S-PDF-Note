using System.Windows;
using CommunityToolkit.Mvvm.Input;
using SPdf.Core.Annotations;
using SPdf.Core.Settings;
using SPdf.Core;

namespace SPdf.App.ViewModels;

/// <summary>Misure su disegni in scala: distanze, perimetri, aree.</summary>
public sealed partial class MainViewModel
{
    public bool IsMeasureTool => _tool == ToolKind.Measure;

    public static IReadOnlyList<string> MeasureScales { get; } = new[]
    {
        "1:1", "1:10", "1:20", "1:25", "1:50", "1:100", "1:200", "1:250", "1:500", "1:1000", "1:2000", "1:5000",
    };

    public static IReadOnlyList<string> MeasureUnits { get; } = new[] { "m", "cm", "mm" };

    public string MeasureScaleText
    {
        get => "1:" + Settings.MeasureScale.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        set
        {
            var t = value?.Replace("1:", "").Trim().Replace(',', '.');
            if (double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) && v > 0)
            {
                Settings.MeasureScale = v;
                OnPropertyChanged();
            }
        }
    }

    public string MeasureUnit
    {
        get => Settings.MeasureUnit;
        set
        {
            if (value is not ("m" or "cm" or "mm") || value == Settings.MeasureUnit) return;
            Settings.MeasureUnit = value;
            OnPropertyChanged();
        }
    }

    public bool IsMeasureDistance { get => Settings.MeasureMode == MeasureMode.Distance; set { if (value) SetMeasureMode(MeasureMode.Distance); } }
    public bool IsMeasurePerimeter { get => Settings.MeasureMode == MeasureMode.Perimeter; set { if (value) SetMeasureMode(MeasureMode.Perimeter); } }
    public bool IsMeasureArea { get => Settings.MeasureMode == MeasureMode.Area; set { if (value) SetMeasureMode(MeasureMode.Area); } }

    public MeasureMode MeasureMode => Settings.MeasureMode;

    private void SetMeasureMode(MeasureMode m)
    {
        Settings.MeasureMode = m;
        OnPropertyChanged(nameof(IsMeasureDistance));
        OnPropertyChanged(nameof(IsMeasurePerimeter));
        OnPropertyChanged(nameof(IsMeasureArea));
        OnPropertyChanged(nameof(MeasureMode));
        OnPropertyChanged(nameof(ToolHint));
    }

    public string MeasureHint => Settings.MeasureMode switch
    {
        MeasureMode.Perimeter => L.T("Tocca i vertici uno dopo l'altro; doppio tocco sull'ultimo per finire. Maiusc: 0°/45°/90°."),
        MeasureMode.Area => L.T("Tocca i vertici dell'area; tocca il primo punto (o doppio tocco) per chiuderla."),
        _ => L.T("Trascina da un punto all'altro. Maiusc: 0°/45°/90°."),
    };

    public void CreateMeasure(PageViewModel page, IReadOnlyList<Point> points)
    {
        if (IsReadOnly || points.Count < 2) return;
        var m = new MeasureAnnotation
        {
            Mode = Settings.MeasureMode == MeasureMode.Area && points.Count < 3 ? MeasureMode.Distance : Settings.MeasureMode,
            Points = points.Select(p => new PagePoint(p.X, p.Y)).ToList(),
            Scale = Settings.MeasureScale,
            Unit = Settings.MeasureUnit,
            Color = _currentColor != 0 ? _currentColor : 0xFF1F6FEB,
            Author = UserDisplayName,
        };
        page.ChangeAnnotations(() => page.Annotations.Add(m));
        _lastMeasure = (page, m);
        ShowStatus(L.T("{0} (scala {1})", m.Label, MeasureScaleText));
    }

    private (PageViewModel Page, MeasureAnnotation Measure)? _lastMeasure;

    private IRelayCommand? _calibrateCommand;

    /// <summary>Calibra la scala su una misura selezionata di lunghezza nota.</summary>
    public IRelayCommand CalibrateCommand => _calibrateCommand ??= new RelayCommand(Calibrate);

    public bool SelectedIsMeasure => SelectedAnnotation is MeasureAnnotation;

    private void Calibrate()
    {
        if (_view == null) return;
        var page = SelectedPage;
        var m = SelectedAnnotation as MeasureAnnotation;
        if (m == null && _lastMeasure is { } last && last.Page.Annotations.Contains(last.Measure))
        {
            page = last.Page;
            m = last.Measure;
        }
        if (m == null || m.Mode == MeasureMode.Area || page == null)
        {
            _view.ShowInfo(L.T("Per calibrare: misura con lo strumento Misura una distanza nota del disegno (es. una quota), poi tocca \"Calibra\" e indica la lunghezza reale."));
            return;
        }
        var answer = _view.AskText(L.T("Calibra la scala"), L.T("Lunghezza reale della misura selezionata, in {0}:", m.Unit), "");
        if (answer == null) return;
        if (!double.TryParse(answer.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var real) || real <= 0)
        {
            _view.ShowError(L.T("Indica un numero maggiore di zero."));
            return;
        }
        var factor = m.Unit switch { "mm" => 1, "cm" => 10, _ => 1000 };
        var paperMm = m.LengthPt * 25.4 / 72.0;
        if (paperMm <= 0) return;
        var scale = real * factor / paperMm;
        Settings.MeasureScale = Math.Round(scale, scale > 10 ? 1 : 4);
        OnPropertyChanged(nameof(MeasureScaleText));

        var others = Pages.SelectMany(p => p.Annotations.OfType<MeasureAnnotation>()).Count();
        var all = others > 1 && _view.Ask(L.T("Scala impostata a {0}.\n\nApplicarla anche alle altre {1} misure del documento?", MeasureScaleText, others - 1),
            MessageBoxButton.YesNo) == MessageBoxResult.Yes;
        foreach (var p in Pages)
        {
            var targets = p.Annotations.OfType<MeasureAnnotation>().Where(x => all || ReferenceEquals(x, m)).ToList();
            if (targets.Count == 0) continue;
            p.ChangeAnnotations(() => { foreach (var t in targets) t.Scale = Settings.MeasureScale; });
        }
        ShowStatus(L.T("Scala {0}: {1}", MeasureScaleText, m.Label));
    }
}
