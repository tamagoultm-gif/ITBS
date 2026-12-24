using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ITBS.Contracts;

namespace ITBS.Desktop.ViewModels.Student;

public record WizardStep(int Number, string Title, string Icon);

/// <summary>Assistant d'inscription / réinscription en 6 étapes (BF-E3 à BF-E8).</summary>
public partial class ApplicationWizardViewModel : PageViewModel
{
    public const int DocumentsStep = 5;
    public const int SummaryStep = 6;

    public ApplicationWizardViewModel()
    {
        Title = "Mon dossier d'inscription";
    }

    public List<WizardStep> Steps { get; } = new()
    {
        new(1, "Formation", "SchoolOutline"),
        new(2, "Identité", "CardAccountDetailsOutline"),
        new(3, "Coordonnées", "MapMarkerOutline"),
        new(4, "Parcours", "BookOpenPageVariantOutline"),
        new(5, "Pièces", "FileDocumentMultipleOutline"),
        new(6, "Validation", "SendCheckOutline")
    };

    public List<Option<ApplicationType>> TypeOptions { get; } = new()
    {
        new(ApplicationType.NouvelleInscription, "Nouvelle inscription"),
        new(ApplicationType.Reinscription, "Réinscription")
    };

    public List<Option<Gender?>> GenderOptions { get; } = new()
    {
        new(Gender.Feminin, "Féminin"),
        new(Gender.Masculin, "Masculin")
    };

    public List<string> Mentions { get; } = new() { "Passable", "Assez bien", "Bien", "Très bien" };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasApplication), nameof(IsReadOnly), nameof(CanEdit), nameof(CanUpload), nameof(ReadOnlyMessage), nameof(CanDeleteDocuments))]
    private ApplicationDto? _app;

    [ObservableProperty] private PeriodDto? _period;
    [ObservableProperty] private bool _needsCreation;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFirstStep), nameof(IsLastStep), nameof(StepTitle))]
    private int _step = 1;

    public ObservableCollection<ProgramDto> Programs { get; } = new();
    public ObservableCollection<LevelDto> Levels { get; } = new();
    public ObservableCollection<DiplomaDto> Diplomas { get; } = new();

    [ObservableProperty] private ApplicationType _type = ApplicationType.NouvelleInscription;
    [ObservableProperty] private ProgramDto? _program;
    [ObservableProperty] private LevelDto? _level;
    [ObservableProperty] private StudentProfileDto _personal = new();
    [ObservableProperty] private AcademicBackgroundDto _academic = new();
    [ObservableProperty] private bool _declaration;

    public bool HasApplication => App is not null;
    public bool CanEdit => App?.CanEdit == true;
    public bool IsReadOnly => App is not null && !App.CanEdit;
    public bool CanUpload => App?.CanUploadDocuments == true;
    public bool CanDeleteDocuments => App?.Status == ApplicationStatus.Brouillon;
    public bool IsFirstStep => Step == 1;
    public bool IsLastStep => Step == SummaryStep;
    public string StepTitle => Steps[Step - 1].Title;
    public bool PeriodOpen => Period?.IsOpen == true;

    public string ReadOnlyMessage => App?.Status switch
    {
        ApplicationStatus.Soumis or ApplicationStatus.EnVerification => "Votre dossier a été soumis : il est en lecture seule pendant la vérification.",
        ApplicationStatus.Valide => "Votre inscription est validée : le dossier n'est plus modifiable.",
        ApplicationStatus.Rejete => "Ce dossier a été rejeté : il n'est plus modifiable.",
        _ => ""
    };

    protected override async Task OnLoadAsync()
    {
        Period = await Api.GetAsync<PeriodDto?>("api/reference/periode-courante");
        OnPropertyChanged(nameof(PeriodOpen));
        var programs = await Api.GetAsync<List<ProgramDto>>("api/reference/filieres");
        Programs.Clear();
        foreach (var p in programs) Programs.Add(p);

        var app = await Api.GetAsync<ApplicationDto?>("api/dossiers/courant");
        NeedsCreation = app is null;
        if (app is not null) Apply(app, keepStep: false);
        if (Parameter is int requestedStep && requestedStep is >= 1 and <= SummaryStep) Step = requestedStep;
    }

    private void Apply(ApplicationDto app, bool keepStep)
    {
        App = app;
        Title = $"Mon dossier – {app.TypeLabel}";
        Type = app.Type;
        Program = Programs.FirstOrDefault(p => p.Id == app.ProgramId);
        Level = Levels.FirstOrDefault(l => l.Id == app.LevelId);
        Personal = app.Personal;
        Academic = app.Academic;
        Diplomas.Clear();
        foreach (var d in app.Diplomas) Diplomas.Add(d);
        Declaration = app.DeclarationAccepted;
        if (!keepStep) Step = Math.Clamp(app.CurrentStep, 1, SummaryStep);
    }

    partial void OnProgramChanged(ProgramDto? value)
    {
        var keep = Level?.Id ?? App?.LevelId;
        Levels.Clear();
        if (value is null) return;
        foreach (var l in value.Levels.OrderBy(l => l.Order)) Levels.Add(l);
        Level = Levels.FirstOrDefault(l => l.Id == keep);
    }

    // ------------------------------------------------------------ Création

    [RelayCommand]
    private async Task Create()
    {
        if (Program is null || Level is null)
        {
            await Dialogs.ShowErrorAsync("Informations manquantes", "Choisissez votre filière et votre niveau pour commencer.");
            return;
        }
        await ExecuteAsync(async () =>
        {
            var app = await Api.PostAsync<ApplicationDto>("api/dossiers", new CreateApplicationRequest { Type = Type, ProgramId = Program.Id, LevelId = Level.Id });
            NeedsCreation = false;
            Apply(app, keepStep: true);
            Step = 2;
        }, "Votre dossier a été créé. Vos informations précédentes ont été reprises lorsqu'elles existaient.");
    }

    // ------------------------------------------------------------ Navigation entre étapes

    private UpdateApplicationRequest BuildUpdate() => new()
    {
        Type = Type, ProgramId = Program?.Id, LevelId = Level?.Id, Personal = Personal, Academic = Academic,
        Diplomas = Diplomas.Where(d => !string.IsNullOrWhiteSpace(d.Title)).ToList(), CurrentStep = Step
    };

    private async Task<bool> SaveAsync(string? toast)
    {
        if (App is null || !CanEdit) return true;
        return await ExecuteAsync(async () =>
        {
            var updated = await Api.PutAsync<ApplicationDto>($"api/dossiers/{App.Id}", BuildUpdate());
            Apply(updated, keepStep: true);
        }, toast);
    }

    [RelayCommand]
    private Task SaveDraft() => SaveAsync("Brouillon enregistré.");

    [RelayCommand]
    private async Task Next()
    {
        if (Step == 1 && (Program is null || Level is null))
        {
            await Dialogs.ShowErrorAsync("Étape incomplète", "Choisissez votre filière et votre niveau.");
            return;
        }
        if (await SaveAsync(null) && Step < SummaryStep) Step++;
    }

    [RelayCommand]
    private void Previous()
    {
        if (Step > 1) Step--;
    }

    [RelayCommand]
    private async Task GoToStep(WizardStep target)
    {
        if (target.Number == Step) return;
        if (await SaveAsync(null)) Step = target.Number;
    }

    // ------------------------------------------------------------ Parcours

    [RelayCommand]
    private void AddDiploma() => Diplomas.Add(new DiplomaDto { Year = DateTime.Today.Year });

    [RelayCommand]
    private void RemoveDiploma(DiplomaDto d) => Diplomas.Remove(d);

    // ------------------------------------------------------------ Pièces

    [RelayCommand]
    private async Task AddDocument(RequiredDocumentDto doc)
    {
        if (App is null) return;
        if (!await SaveAsync(null)) return;
        await ExecuteAsync(async () =>
        {
            var updated = await StudentDocuments.AddAsync(App, doc);
            if (updated is not null)
            {
                Apply(updated, keepStep: true);
                Dialogs.Toast($"« {doc.Name} » a été envoyée.");
            }
        });
    }

    [RelayCommand]
    private Task PreviewDocument(RequiredDocumentDto doc) => ExecuteAsync(() => StudentDocuments.PreviewAsync(doc));

    [RelayCommand]
    private async Task DeleteDocument(RequiredDocumentDto doc)
    {
        if (App is null || doc.DocumentId is null) return;
        if (!await Dialogs.ConfirmAsync("Retirer la pièce", $"Retirer « {doc.Name} » de votre dossier ?", "Retirer", danger: true)) return;
        await ExecuteAsync(async () =>
        {
            var updated = await Api.DeleteAsync<ApplicationDto>($"api/dossiers/{App.Id}/documents/{doc.DocumentId}");
            Apply(updated, keepStep: true);
        }, "Pièce retirée.");
    }

    // ------------------------------------------------------------ Soumission

    [RelayCommand]
    private async Task Submit()
    {
        if (App is null) return;
        if (!Declaration)
        {
            await Dialogs.ShowErrorAsync("Engagement requis", "Cochez la case certifiant l'exactitude des informations avant d'envoyer votre dossier.");
            return;
        }
        if (!await SaveAsync(null)) return;
        var wasComplement = App.Status == ApplicationStatus.ComplementDemande;
        if (!await Dialogs.ConfirmAsync(wasComplement ? "Resoumettre le dossier" : "Soumettre le dossier",
                "Après l'envoi, votre dossier ne sera plus modifiable pendant sa vérification par la scolarité. Confirmer l'envoi ?",
                wasComplement ? "Resoumettre" : "Soumettre")) return;
        var ok = await ExecuteAsync(async () =>
        {
            var updated = await Api.PostAsync<ApplicationDto>($"api/dossiers/{App.Id}/soumettre", new SubmitApplicationRequest { DeclarationAccepted = true });
            Apply(updated, keepStep: true);
        }, "Votre dossier a bien été envoyé. Vous serez notifié de chaque étape de son traitement.");
        if (ok) await Nav.NavigateRootAsync<ApplicationTrackingViewModel>();
    }
}
