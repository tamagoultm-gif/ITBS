using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ITBS.Contracts;

namespace ITBS.Desktop.ViewModels.Student;

/// <summary>Suivi du dossier : statut, historique, décisions, pièces refusées à remplacer, attestation (BF-E9 à BF-E12).</summary>
public partial class ApplicationTrackingViewModel : PageViewModel
{
    public ApplicationTrackingViewModel()
    {
        Title = "Suivi de mon dossier";
    }

    public ObservableCollection<ApplicationListItemDto> AllApplications { get; } = new();
    public ObservableCollection<HistoryEntryDto> History { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRefused), nameof(StatusExplanation), nameof(CanResubmit), nameof(IsEditableDraft))]
    private ApplicationDto? _app;

    [ObservableProperty] private ApplicationListItemDto? _selected;

    private bool _loadingSelection;

    public bool HasRefused => App?.Documents.Any(d => d.Status == DocumentStatus.Refuse) == true;
    public bool CanResubmit => App?.Status == ApplicationStatus.ComplementDemande;
    public bool IsEditableDraft => App?.Status == ApplicationStatus.Brouillon;

    public string StatusExplanation => App?.Status switch
    {
        ApplicationStatus.Brouillon => "Votre dossier est en cours de saisie et n'a pas encore été envoyé à la scolarité.",
        ApplicationStatus.Soumis => "Votre dossier a été reçu. Il sera pris en charge prochainement par la scolarité.",
        ApplicationStatus.EnVerification => "La scolarité vérifie vos pièces justificatives. Vous serez notifié de chaque décision.",
        ApplicationStatus.ComplementDemande => "Certaines pièces ont été refusées. Remplacez-les puis renvoyez votre dossier.",
        ApplicationStatus.Valide => "Félicitations ! Votre inscription est validée. Votre attestation est disponible.",
        ApplicationStatus.Rejete => "Votre dossier a été rejeté. Consultez le motif ci-dessous ou contactez la scolarité.",
        _ => ""
    };

    protected override async Task OnLoadAsync()
    {
        var list = await Api.GetAsync<List<ApplicationListItemDto>>("api/dossiers");
        AllApplications.Clear();
        foreach (var a in list) AllApplications.Add(a);
        IsEmpty = list.Count == 0;
        if (IsEmpty)
        {
            App = null;
            return;
        }

        var targetId = Parameter as int? ?? App?.Id ?? list.First().Id;
        _loadingSelection = true;
        Selected = list.FirstOrDefault(a => a.Id == targetId) ?? list.First();
        _loadingSelection = false;
        await LoadApplicationAsync(Selected.Id);
    }

    private async Task LoadApplicationAsync(int id)
    {
        App = await Api.GetAsync<ApplicationDto>($"api/dossiers/{id}");
        var history = await Api.GetAsync<List<HistoryEntryDto>>($"api/dossiers/{id}/historique");
        History.Clear();
        foreach (var h in history) History.Add(h);
    }

    partial void OnSelectedChanged(ApplicationListItemDto? value)
    {
        if (_loadingSelection || value is null || value.Id == App?.Id) return;
        _ = ExecuteAsync(() => LoadApplicationAsync(value.Id));
    }

    [RelayCommand]
    private async Task ReplaceDocument(RequiredDocumentDto doc)
    {
        if (App is null) return;
        await ExecuteAsync(async () =>
        {
            var updated = await StudentDocuments.AddAsync(App, doc);
            if (updated is null) return;
            App = updated;
            Dialogs.Toast($"La nouvelle version de « {doc.Name} » a été envoyée.");
        });
    }

    [RelayCommand]
    private Task PreviewDocument(RequiredDocumentDto doc) => ExecuteAsync(() => StudentDocuments.PreviewAsync(doc));

    [RelayCommand]
    private Task DownloadCertificate() => App is null
        ? Task.CompletedTask
        : ExecuteAsync(() => StudentDocuments.DownloadCertificateAsync(App.Id, $"api/dossiers/{App.Id}/attestation"));

    /// <summary>Renvoi après complément : passe par le récapitulatif de l'assistant (engagement sur l'honneur).</summary>
    [RelayCommand]
    private Task Resubmit() => Nav.NavigateRootAsync<ApplicationWizardViewModel>(ApplicationWizardViewModel.SummaryStep);

    [RelayCommand]
    private Task ContinueDraft() => Nav.NavigateRootAsync<ApplicationWizardViewModel>();
}
