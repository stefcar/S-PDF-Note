using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using SPdf.Core;

namespace SPdf.App.Views;

/// <summary>Pulsante "Appiattisci" della barra in alto.</summary>
public partial class MainWindow
{
    private void FlattenDoc_Click(object sender, RoutedEventArgs e)
    {
        if (!_vm.HasDocument) return;
        var menu = new ContextMenu { PlacementTarget = FlattenButton, Placement = PlacementMode.Bottom };
        var all = new MenuItem { Header = L.T("Appiattisci tutto il documento…"), IsEnabled = !_vm.IsReadOnly };
        all.Click += (_, _) => _ = _vm.FlattenAsync(null);
        var copy = new MenuItem { Header = L.T("Crea una copia appiattita (l'originale resta modificabile)…") };
        copy.Click += (_, _) => _ = _vm.FlattenCopyAsync();
        menu.Items.Add(all);
        menu.Items.Add(copy);
        menu.IsOpen = true;
    }
}
