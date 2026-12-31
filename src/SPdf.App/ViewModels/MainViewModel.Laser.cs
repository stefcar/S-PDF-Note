using SPdf.App.Ink;

namespace SPdf.App.ViewModels;

/// <summary>Strumento Laser: puntatore per presentazioni, non modifica il documento.</summary>
public sealed partial class MainViewModel
{
    /// <summary>0 punto, 1 scia, 2 riflettore (ricordata nelle impostazioni).</summary>
    public int LaserModeIndex
    {
        get => Math.Clamp(Settings.LaserMode, 0, 2);
        set
        {
            var v = Math.Clamp(value, 0, 2);
            if (Settings.LaserMode == v) return;
            Settings.LaserMode = v;
            LaserPointer.Mode = (LaserMode)v;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsLaserDot));
            OnPropertyChanged(nameof(IsLaserTrail));
            OnPropertyChanged(nameof(IsLaserSpotlight));
        }
    }

    public bool IsLaserDot { get => LaserModeIndex == 0; set { if (value) LaserModeIndex = 0; } }
    public bool IsLaserTrail { get => LaserModeIndex == 1; set { if (value) LaserModeIndex = 1; } }
    public bool IsLaserSpotlight { get => LaserModeIndex == 2; set { if (value) LaserModeIndex = 2; } }

    /// <summary>Allinea il puntatore alle impostazioni salvate (all'avvio).</summary>
    private void InitLaser()
    {
        LaserPointer.Mode = (LaserMode)LaserModeIndex;
        if (Settings.Tools.TryGetValue(SPdf.Core.Settings.ToolKind.Laser, out var st) && st.Color != 0)
            LaserPointer.LaserColor = st.Color;
    }
}
