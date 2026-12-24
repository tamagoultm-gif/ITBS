using System.Windows.Controls;
using System.Windows.Input;
using ITBS.Desktop.ViewModels.Admin;

namespace ITBS.Desktop.Views.Admin;

public partial class ApplicationsView : UserControl
{
    public ApplicationsView()
    {
        InitializeComponent();
    }

    /// <summary>Double-clic sur une ligne : ouverture du dossier (raccourci de la colonne « Ouvrir »).</summary>
    private void OnRowDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not System.Windows.DependencyObject source) return;
        var row = ItemsControl.ContainerFromElement((DataGrid)sender, source) as DataGridRow;
        if (row is null || DataContext is not ApplicationsViewModel vm) return;
        if (vm.OpenCommand.CanExecute(row.Item)) vm.OpenCommand.Execute(row.Item);
    }
}
