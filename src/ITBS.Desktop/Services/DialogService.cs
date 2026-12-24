using System.Diagnostics;
using System.IO;
using System.Windows;
using ITBS.Desktop.Views.Dialogs;
using MaterialDesignThemes.Wpf;
using Microsoft.Win32;

namespace ITBS.Desktop.Services;

/// <summary>Boîtes de dialogue (confirmation, saisie d'un motif, erreurs), notifications éphémères et fichiers.</summary>
public class DialogService
{
    public const string RootIdentifier = "RootDialog";
    public SnackbarMessageQueue Snackbar { get; } = new(TimeSpan.FromSeconds(4));

    public async Task<bool> ConfirmAsync(string title, string message, string confirmText = "Confirmer", bool danger = false)
    {
        var vm = new ConfirmDialogViewModel(title, message, confirmText, danger);
        var result = await ShowAsync(new ConfirmDialog { DataContext = vm });
        return result is true;
    }

    /// <summary>Demande un texte (motif de refus, commentaire…). Renvoie null si l'utilisateur annule.</summary>
    public async Task<string?> PromptAsync(string title, string message, string label, int minLength = 0,
        string confirmText = "Valider", bool danger = false, string? initial = null, bool required = true)
    {
        var vm = new PromptDialogViewModel(title, message, label, minLength, confirmText, danger, initial, required);
        var result = await ShowAsync(new PromptDialog { DataContext = vm });
        return result is true ? vm.Text.Trim() : null;
    }

    public Task ShowErrorAsync(string title, string message) =>
        ShowAsync(new MessageDialog { DataContext = new MessageDialogViewModel(title, message, isError: true) });

    public Task ShowInfoAsync(string title, string message) =>
        ShowAsync(new MessageDialog { DataContext = new MessageDialogViewModel(title, message, isError: false) });

    public void Toast(string message) => Snackbar.Enqueue(message);

    private static async Task<object?> ShowAsync(object content)
    {
        if (DialogHost.IsDialogOpen(RootIdentifier)) DialogHost.Close(RootIdentifier);
        return await DialogHost.Show(content, RootIdentifier);
    }

    // ------------------------------------------------------------------ Fichiers

    public string? PickFile(string title, string filter)
    {
        var dlg = new OpenFileDialog { Title = title, Filter = filter, CheckFileExists = true, Multiselect = false };
        return dlg.ShowDialog(Application.Current.MainWindow) == true ? dlg.FileName : null;
    }

    /// <summary>Enregistre un fichier téléchargé à l'emplacement choisi par l'utilisateur. Renvoie le chemin ou null.</summary>
    public async Task<string?> SaveFileAsync(DownloadedFile file, string filter)
    {
        var dlg = new SaveFileDialog { FileName = SafeName(file.FileName), Filter = filter, AddExtension = true, OverwritePrompt = true };
        if (dlg.ShowDialog(Application.Current.MainWindow) != true) return null;
        await File.WriteAllBytesAsync(dlg.FileName, file.Content);
        return dlg.FileName;
    }

    /// <summary>Ouvre un fichier avec l'application par défaut de Windows.</summary>
    public void OpenWithShell(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _ = ShowErrorAsync("Ouverture impossible", $"Le fichier a été enregistré mais n'a pas pu être ouvert :\n{path}\n\n{ex.Message}");
        }
    }

    private static string SafeName(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return name;
    }
}
