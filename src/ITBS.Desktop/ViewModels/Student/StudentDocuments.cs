using System.Windows;
using ITBS.Contracts;
using ITBS.Desktop.Services;
using ITBS.Desktop.Views;
using ITBS.Desktop.Views.Student;
using Microsoft.Extensions.DependencyInjection;

namespace ITBS.Desktop.ViewModels.Student;

/// <summary>Actions communes sur les pièces et l'attestation (assistant et suivi du dossier).</summary>
public static class StudentDocuments
{
    private static ImageQualitySettingsDto? _quality;
    private static ApiClient Api => App.Services.GetRequiredService<ApiClient>();
    private static DialogService Dialogs => App.Services.GetRequiredService<DialogService>();

    /// <summary>Ouvre l'outil de capture puis envoie la pièce. Renvoie le dossier mis à jour, ou null si annulé.</summary>
    public static async Task<ApplicationDto?> AddAsync(ApplicationDto app, RequiredDocumentDto doc)
    {
        _quality ??= await Api.GetAsync<ImageQualitySettingsDto>("api/reference/qualite-image");
        var vm = new DocumentCaptureViewModel(doc, _quality);
        var window = new DocumentCaptureWindow(vm) { Owner = Application.Current.MainWindow };
        if (window.ShowDialog() != true || vm.Result is null) return null;
        var captured = vm.Result;
        return await Api.UploadAsync<ApplicationDto>($"api/dossiers/{app.Id}/documents",
            new Dictionary<string, string> { ["documentTypeId"] = doc.DocumentTypeId.ToString() },
            captured.Content, captured.FileName, captured.ContentType);
    }

    public static async Task PreviewAsync(RequiredDocumentDto doc)
    {
        if (doc.DocumentId is not { } id) return;
        var file = await Api.DownloadAsync($"api/documents/{id}/contenu", doc.FileName ?? "piece");
        DocumentViewerWindow.Open(file, doc.Name);
    }

    public static async Task DownloadCertificateAsync(int applicationId, string url)
    {
        var file = await Api.DownloadAsync(url, $"attestation-inscription-{applicationId}.pdf");
        var path = await Dialogs.SaveFileAsync(file, "Document PDF (*.pdf)|*.pdf");
        if (path is null) return;
        Dialogs.Toast("Attestation enregistrée.");
        Dialogs.OpenWithShell(path);
    }
}
