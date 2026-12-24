using System.Windows;
using ITBS.Desktop.Services;
using Microsoft.Extensions.DependencyInjection;

namespace ITBS.Desktop;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Snackbar.MessageQueue = App.Services.GetRequiredService<DialogService>().Snackbar;
    }
}
