using System.Windows;
using ITBS.Desktop.Services;
using Microsoft.Extensions.DependencyInjection;

namespace ITBS.Desktop.Views;

public partial class DocumentViewerWindow : Window
{
    private readonly DownloadedFile _file;

    public DocumentViewerWindow(DownloadedFile file, string title)
    {
        InitializeComponent();
        _file = file;
        Title = title;
        Owner = Application.Current.MainWindow;
        Viewer.File = file;
    }

    public static void Open(DownloadedFile file, string title) => new DocumentViewerWindow(file, title).Show();

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dialogs = App.Services.GetRequiredService<DialogService>();
            var ext = System.IO.Path.GetExtension(_file.FileName);
            var path = await dialogs.SaveFileAsync(_file, $"Fichier (*{ext})|*{ext}");
            if (path is not null) dialogs.Toast("Copie enregistrée.");
        }
        catch (Exception ex)
        {
            AppLog.Error(ex, "Enregistrement d'une pièce");
            MessageBox.Show(this, "L'enregistrement a échoué : " + ex.Message, "ITBS", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
