using System.Windows.Controls;
using SPdf.App.ViewModels;

namespace SPdf.App.Views;

/// <summary>Blocca pagina: con la pagina bloccata spariscono anche le barre di scorrimento.</summary>
public partial class MainWindow
{
    private bool _lockHooked;

    private void InitPageLock()
    {
        if (_lockHooked) return;
        _lockHooked = true;
        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(MainViewModel.PageLocked) || _scroll == null) return;
            var v = _vm.PageLocked ? ScrollBarVisibility.Hidden : ScrollBarVisibility.Auto;
            _scroll.VerticalScrollBarVisibility = v;
            _scroll.HorizontalScrollBarVisibility = v;
        };
    }
}
