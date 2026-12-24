using System.Windows.Controls;
using ITBS.Desktop.ViewModels.Admin;

namespace ITBS.Desktop.Views.Admin;

public partial class SettingsView : UserControl
{
    public SettingsView()
    {
        InitializeComponent();
    }

    /// <summary>Changement de filière dans l'éditeur de groupe : la liste des niveaux proposés est recalculée.</summary>
    private void OnGroupProgramChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DataContext is SettingsViewModel vm && vm.RefreshGroupLevelsCommand.CanExecute(null))
            vm.RefreshGroupLevelsCommand.Execute(null);
    }
}
