using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ITBS.Contracts;
using ITBS.Desktop.ViewModels.Common;

namespace ITBS.Desktop.ViewModels.Student;

public record StatusStep(string Label, bool IsDone, bool IsCurrent, bool IsProblem);

public partial class StudentDashboardViewModel : PageViewModel
{
    public StudentDashboardViewModel() => Title = "Tableau de bord";

    [ObservableProperty] private StudentDashboardDto? _data;
    [ObservableProperty] private string _greeting = "";
    [ObservableProperty] private string _nextAction = "";
    [ObservableProperty] private string _nextActionButton = "";
    [ObservableProperty] private List<StatusStep> _steps = new();
    [ObservableProperty] private int _documentsAccepted;
    [ObservableProperty] private int _documentsRefused;
    [ObservableProperty] private int _documentsPending;
    [ObservableProperty] private int _documentsMissing;

    public ApplicationDto? Application => Data?.Application;
    public bool HasApplication => Application is not null;

    protected override async Task OnLoadAsync()
    {
        Data = await Api.GetAsync<StudentDashboardDto>("api/etudiant/tableau-de-bord");
        Greeting = $"Bonjour {Data.FirstName}";
        OnPropertyChanged(nameof(Application));
        OnPropertyChanged(nameof(HasApplication));
        var app = Data.Application;
        if (app is null)
        {
            NextAction = Data.ActivePeriod is { IsOpen: true }
                ? "Les inscriptions sont ouvertes. Créez votre dossier d'inscription ou de réinscription."
                : "Aucune période d'inscription n'est ouverte actuellement.";
            NextActionButton = Data.ActivePeriod is { IsOpen: true } ? "Commencer mon inscription" : "";
            Steps = new();
            return;
        }
        var docs = app.Documents.Where(d => d.IsMandatory).ToList();
        DocumentsAccepted = docs.Count(d => d.Status == DocumentStatus.Accepte);
        DocumentsRefused = docs.Count(d => d.Status == DocumentStatus.Refuse);
        DocumentsPending = docs.Count(d => d.Status == DocumentStatus.Envoye);
        DocumentsMissing = docs.Count(d => d.Status == DocumentStatus.Manquante);

        (NextAction, NextActionButton) = app.Status switch
        {
            ApplicationStatus.Brouillon => ($"Votre dossier est complété à {app.Progress} %. Terminez-le puis soumettez-le avant la clôture du {app.Period.ClosesAt:dd/MM/yyyy}.", "Continuer mon dossier"),
            ApplicationStatus.Soumis => ("Votre dossier a été reçu. Il sera examiné prochainement par la scolarité.", "Suivre mon dossier"),
            ApplicationStatus.EnVerification => ("La scolarité vérifie vos pièces justificatives. Vous serez notifié à chaque étape.", "Suivre mon dossier"),
            ApplicationStatus.ComplementDemande => ($"Action requise : {DocumentsRefused} pièce(s) refusée(s) à remplacer, puis resoumettez votre dossier.", "Remplacer les pièces refusées"),
            ApplicationStatus.Valide => ($"Félicitations ! Votre inscription est validée. Matricule : {app.RegistrationNumber} – groupe {app.GroupName}.", "Télécharger mon attestation"),
            ApplicationStatus.Rejete => ("Votre dossier a été rejeté. Consultez le motif dans le suivi de votre dossier.", "Voir le motif"),
            _ => ("", "")
        };

        var order = new[] { ApplicationStatus.Brouillon, ApplicationStatus.Soumis, ApplicationStatus.EnVerification, ApplicationStatus.Valide };
        var currentIndex = app.Status switch
        {
            ApplicationStatus.ComplementDemande => 2,
            ApplicationStatus.Rejete => 3,
            _ => Array.IndexOf(order, app.Status)
        };
        Steps = order.Select((s, i) => new StatusStep(
            i == 3 && app.Status == ApplicationStatus.Rejete ? "Rejeté" : i == 2 && app.Status == ApplicationStatus.ComplementDemande ? "Complément demandé" : s.ToLabel(),
            i < currentIndex || (i == currentIndex && app.Status == ApplicationStatus.Valide),
            i == currentIndex,
            i == currentIndex && app.Status is ApplicationStatus.ComplementDemande or ApplicationStatus.Rejete)).ToList();
    }

    [RelayCommand]
    private async Task DoNextAction()
    {
        var app = Application;
        if (app is null)
        {
            await Nav.NavigateRootAsync<ApplicationWizardViewModel>();
            return;
        }
        switch (app.Status)
        {
            case ApplicationStatus.Brouillon:
                await Nav.NavigateRootAsync<ApplicationWizardViewModel>();
                break;
            case ApplicationStatus.ComplementDemande:
                await Nav.NavigateRootAsync<ApplicationWizardViewModel>(ApplicationWizardViewModel.DocumentsStep);
                break;
            case ApplicationStatus.Valide:
                await ExecuteAsync(() => StudentDocuments.DownloadCertificateAsync(app.Id, $"api/dossiers/{app.Id}/attestation"));
                break;
            default:
                await Nav.NavigateRootAsync<ApplicationTrackingViewModel>();
                break;
        }
    }

    [RelayCommand]
    private Task OpenTracking() => Nav.NavigateRootAsync<ApplicationTrackingViewModel>();

    [RelayCommand]
    private Task OpenCalendar() => Nav.NavigateRootAsync<CalendarViewModel>();

    [RelayCommand]
    private Task OpenNotification(NotificationDto n) => NotificationRouter.OpenAsync(n);
}
