using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ITBS.Contracts;
using ITBS.Desktop.Services;
using ITBS.Desktop.ViewModels.Common;
using ITBS.Desktop.Views;

namespace ITBS.Desktop.ViewModels.Admin;

public record ChartBar(string Label, string Tooltip, double Value, double Secondary = 0);

/// <summary>Tableau de bord administration : indicateurs, graphiques, activité récente (BF-A1).</summary>
public partial class AdminDashboardViewModel : PageViewModel
{
    public AdminDashboardViewModel()
    {
        Title = "Tableau de bord";
    }

    [ObservableProperty] private AdminDashboardDto? _data;
    public ObservableCollection<ChartBar> ProgramBars { get; } = new();
    public ObservableCollection<ChartBar> DailyBars { get; } = new();
    [ObservableProperty] private double _programMax = 1;
    [ObservableProperty] private double _dailyMax = 1;
    [ObservableProperty] private int _dailyTotal;

    public double ApprovalRate => Data is { } d && d.Approved + d.Rejected > 0 ? Math.Round(100.0 * d.Approved / (d.Approved + d.Rejected)) : 0;
    public int ToProcess => Data is null ? 0 : Data.Submitted + Data.UnderReview;

    protected override async Task OnLoadAsync()
    {
        Data = await Api.GetAsync<AdminDashboardDto>("api/admin/tableau-de-bord");
        ProgramBars.Clear();
        foreach (var p in Data.ByProgram.OrderByDescending(p => p.Total))
            ProgramBars.Add(new ChartBar(p.ProgramCode,
                $"{p.ProgramName}\n{p.Total} dossier(s) · {p.Approved} validé(s) · {p.Pending} en attente · {p.Rejected} rejeté(s)", p.Total, p.Approved));
        ProgramMax = Math.Max(1, ProgramBars.Select(b => b.Value).DefaultIfEmpty(0).Max());
        DailyBars.Clear();
        foreach (var d in Data.SubmissionsLast14Days.OrderBy(d => d.Date))
            DailyBars.Add(new ChartBar(d.Date.ToString("dd/MM"), $"{d.Date:dddd dd/MM} : {d.Count} soumission(s)", d.Count));
        DailyMax = Math.Max(1, DailyBars.Select(b => b.Value).DefaultIfEmpty(0).Max());
        DailyTotal = Data.SubmissionsLast14Days.Sum(d => d.Count);
        OnPropertyChanged(nameof(ApprovalRate));
        OnPropertyChanged(nameof(ToProcess));
    }

    [RelayCommand] private Task OpenApplications(ApplicationStatus? status) => Nav.NavigateRootAsync<ApplicationsViewModel>(status);
    [RelayCommand] private Task OpenTrainingRequests() => Nav.NavigateRootAsync<TrainingRequestsAdminViewModel>();
    [RelayCommand] private Task OpenSessions() => Nav.NavigateRootAsync<SessionsViewModel>();
    [RelayCommand] private Task OpenClassrooms() => Nav.NavigateRootAsync<ClassroomsViewModel>();
    [RelayCommand] private Task OpenCalendar() => Nav.NavigateRootAsync<CalendarViewModel>();
}

/// <summary>Liste des dossiers avec recherche, filtres, pagination et export (BF-A2, BF-A8).</summary>
public partial class ApplicationsViewModel : PageViewModel
{
    public ApplicationsViewModel()
    {
        Title = "Dossiers d'inscription";
    }

    public ObservableCollection<ApplicationListItemDto> Items { get; } = new();
    public ObservableCollection<Option<int?>> ProgramOptions { get; } = new();
    public ObservableCollection<Option<int?>> PeriodOptions { get; } = new();

    public List<Option<ApplicationStatus?>> StatusOptions { get; } =
        new[] { new Option<ApplicationStatus?>(null, "Tous les statuts") }
            .Concat(Enum.GetValues<ApplicationStatus>().Select(s => new Option<ApplicationStatus?>(s, s.ToLabel())))
            .ToList();

    public List<Option<ApplicationType?>> TypeOptions { get; } = new()
    {
        new(null, "Tous les types"), new(ApplicationType.NouvelleInscription, "Nouvelle inscription"), new(ApplicationType.Reinscription, "Réinscription")
    };

    [ObservableProperty] private string? _search;
    [ObservableProperty] private ApplicationStatus? _status;
    [ObservableProperty] private int? _programId;
    [ObservableProperty] private int? _periodId;
    [ObservableProperty] private bool _includeDrafts;
    [ObservableProperty] private int _page = 1;
    [ObservableProperty] private int _totalPages = 1;
    [ObservableProperty] private int _totalCount;
    [ObservableProperty] private ApplicationListItemDto? _selected;

    private bool _referenceLoaded;
    private bool _suspendFilters;

    public bool CanPrevious => Page > 1;
    public bool CanNext => Page < TotalPages;

    protected override async Task OnLoadAsync()
    {
        if (!_referenceLoaded)
        {
            _suspendFilters = true;
            var programs = await Api.GetAsync<List<ProgramDto>>("api/reference/filieres");
            ProgramOptions.Clear();
            ProgramOptions.Add(new(null, "Toutes les filières"));
            foreach (var p in programs) ProgramOptions.Add(new(p.Id, p.Display));
            var periods = await Api.GetAsync<List<PeriodDto>>("api/admin/parametrage/periodes");
            PeriodOptions.Clear();
            PeriodOptions.Add(new(null, "Toutes les périodes"));
            foreach (var p in periods) PeriodOptions.Add(new(p.Id, p.Display));
            if (Parameter is ApplicationStatus s)
            {
                Status = s;
                IncludeDrafts = s == ApplicationStatus.Brouillon;
            }
            _referenceLoaded = true;
            _suspendFilters = false;
        }

        var result = await Api.GetAsync<PagedResult<ApplicationListItemDto>>(Query.Build("api/admin/dossiers",
            ("search", Search), ("status", Status), ("programId", ProgramId), ("periodId", PeriodId),
            ("includeDrafts", IncludeDrafts), ("page", Page), ("pageSize", 25)));
        Items.Clear();
        foreach (var i in result.Items) Items.Add(i);
        TotalCount = result.TotalCount;
        TotalPages = result.TotalPages;
        IsEmpty = Items.Count == 0;
        OnPropertyChanged(nameof(CanPrevious));
        OnPropertyChanged(nameof(CanNext));
    }

    private void Refilter()
    {
        if (_suspendFilters) return;
        Page = 1;
        _ = LoadAsync(true);
    }

    partial void OnStatusChanged(ApplicationStatus? value) => Refilter();
    partial void OnProgramIdChanged(int? value) => Refilter();
    partial void OnPeriodIdChanged(int? value) => Refilter();
    partial void OnIncludeDraftsChanged(bool value) => Refilter();

    [RelayCommand] private void ApplySearch() => Refilter();

    [RelayCommand]
    private void ClearFilters()
    {
        _suspendFilters = true;
        Search = null; Status = null; ProgramId = null; PeriodId = null; IncludeDrafts = false;
        _suspendFilters = false;
        Refilter();
    }

    [RelayCommand]
    private Task PreviousPage()
    {
        if (!CanPrevious) return Task.CompletedTask;
        Page--;
        return LoadAsync(true);
    }

    [RelayCommand]
    private Task NextPage()
    {
        if (!CanNext) return Task.CompletedTask;
        Page++;
        return LoadAsync(true);
    }

    [RelayCommand]
    private Task Open(ApplicationListItemDto? item)
    {
        item ??= Selected;
        return item is null ? Task.CompletedTask : Nav.NavigateAsync<ApplicationReviewViewModel>(item.Id);
    }

    [RelayCommand]
    private Task ExportCsv() => ExecuteAsync(async () =>
    {
        var file = await Api.DownloadAsync(Query.Build("api/admin/export/inscrits.csv", ("periodeId", PeriodId), ("filiereId", ProgramId)), "inscrits_valides.csv");
        var path = await Dialogs.SaveFileAsync(file, "Fichier CSV compatible Excel (*.csv)|*.csv");
        if (path is null) return;
        Dialogs.Toast("Export enregistré : " + System.IO.Path.GetFileName(path));
        Dialogs.OpenWithShell(path);
    });
}

/// <summary>Vérification d'un dossier : pièces côte à côte, décisions par pièce et décision finale (BF-A3 à BF-A7).</summary>
public partial class ApplicationReviewViewModel : PageViewModel
{
    public ApplicationReviewViewModel()
    {
        Title = "Vérification du dossier";
    }

    public ObservableCollection<HistoryEntryDto> History { get; } = new();
    public ObservableCollection<string> Blockers { get; } = new();
    public ObservableCollection<GroupDto> Groups { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDecide), nameof(CanValidate), nameof(IsFinal), nameof(PendingCount), nameof(RefusedCount), nameof(CanReviewSelected))]
    private ApplicationDto? _app;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanReviewSelected))]
    private RequiredDocumentDto? _selectedDocument;

    [ObservableProperty] private DownloadedFile? _currentFile;
    [ObservableProperty] private bool _isFileLoading;
    [ObservableProperty] private string? _fileError;
    [ObservableProperty] private GroupDto? _selectedGroup;

    private int ApplicationId => Parameter as int? ?? App?.Id ?? 0;

    public bool IsFinal => App?.Status is ApplicationStatus.Valide or ApplicationStatus.Rejete;
    public bool CanDecide => App?.Status is ApplicationStatus.Soumis or ApplicationStatus.EnVerification or ApplicationStatus.ComplementDemande;
    public bool CanValidate => CanDecide && Blockers.Count == 0;
    public bool CanReviewSelected => CanDecide && SelectedDocument is { DocumentId: not null };
    public int PendingCount => App?.Documents.Count(d => d.Status == DocumentStatus.Envoye) ?? 0;
    public int RefusedCount => App?.Documents.Count(d => d.Status == DocumentStatus.Refuse) ?? 0;

    protected override async Task OnLoadAsync()
    {
        var keepDoc = SelectedDocument?.DocumentTypeId;
        await RefreshAsync(await Api.GetAsync<ApplicationDto>($"api/admin/dossiers/{ApplicationId}"));
        Title = $"Dossier de {App!.Personal.FirstName} {App.Personal.LastName}";
        var groups = await Api.GetAsync<List<GroupDto>>(Query.Build("api/reference/groupes", ("filiereId", App.ProgramId), ("niveauId", App.LevelId)));
        Groups.Clear();
        foreach (var g in groups.Where(g => g.IsActive)) Groups.Add(g);
        SelectedDocument = App.Documents.FirstOrDefault(d => d.DocumentTypeId == keepDoc)
                           ?? App.Documents.FirstOrDefault(d => d.Status == DocumentStatus.Envoye)
                           ?? App.Documents.FirstOrDefault(d => d.DocumentId is not null);
    }

    private async Task RefreshAsync(ApplicationDto app)
    {
        var keep = SelectedDocument?.DocumentTypeId;
        App = app;
        var blockers = await Api.GetAsync<List<string>>($"api/admin/dossiers/{app.Id}/blocages");
        Blockers.Clear();
        foreach (var b in blockers) Blockers.Add(b);
        var history = await Api.GetAsync<List<HistoryEntryDto>>($"api/admin/dossiers/{app.Id}/historique");
        History.Clear();
        foreach (var h in history) History.Add(h);
        OnPropertyChanged(nameof(CanValidate));
        if (keep is { } typeId && SelectedDocument is null)
            SelectedDocument = app.Documents.FirstOrDefault(d => d.DocumentTypeId == typeId);
    }

    partial void OnSelectedDocumentChanged(RequiredDocumentDto? value) => _ = LoadFileAsync(value);

    private async Task LoadFileAsync(RequiredDocumentDto? doc)
    {
        CurrentFile = null;
        FileError = null;
        if (doc?.DocumentId is not { } id) return;
        IsFileLoading = true;
        try
        {
            var file = await Api.DownloadAsync($"api/documents/{id}/contenu", doc.FileName ?? "piece");
            if (SelectedDocument?.DocumentId == id) CurrentFile = file;
        }
        catch (ApiException ex)
        {
            FileError = ex.FullMessage;
        }
        catch (Exception ex)
        {
            AppLog.Error(ex, "Review.LoadFile");
            FileError = "Impossible d'afficher la pièce : " + ex.Message;
        }
        finally
        {
            IsFileLoading = false;
        }
    }

    // La liste est remplacée à chaque rafraîchissement : la ListBox remet alors SelectedItem à null,
    // d'où l'identifiant de type mémorisé avant l'appel.
    private void SelectNextPending(int typeId)
    {
        if (App is null) return;
        var current = App.Documents.FindIndex(d => d.DocumentTypeId == typeId);
        var next = App.Documents.Skip(current + 1).Concat(App.Documents.Take(Math.Max(0, current + 1)))
            .FirstOrDefault(d => d.Status == DocumentStatus.Envoye);
        SelectedDocument = next ?? App.Documents.ElementAtOrDefault(current);
    }

    [RelayCommand]
    private async Task AcceptDocument()
    {
        if (SelectedDocument?.DocumentId is not { } id) return;
        var name = SelectedDocument.Name;
        var typeId = SelectedDocument.DocumentTypeId;
        var ok = await ExecuteAsync(async () =>
            await RefreshAsync(await Api.PatchAsync<ApplicationDto>($"api/admin/documents/{id}", new ReviewDocumentRequest { Accept = true })),
            $"« {name} » acceptée.");
        if (ok) SelectNextPending(typeId);
    }

    [RelayCommand]
    private async Task RefuseDocument()
    {
        if (SelectedDocument?.DocumentId is not { } id) return;
        var name = SelectedDocument.Name;
        var typeId = SelectedDocument.DocumentTypeId;
        var reason = await Dialogs.PromptAsync("Refuser la pièce", $"Le motif sera communiqué à l'étudiant, qui devra remplacer « {name} ».",
            "Motif du refus (ex. : document illisible, expiré…)", minLength: 5, confirmText: "Refuser la pièce", danger: true);
        if (reason is null) return;
        var ok = await ExecuteAsync(async () =>
            await RefreshAsync(await Api.PatchAsync<ApplicationDto>($"api/admin/documents/{id}", new ReviewDocumentRequest { Accept = false, Reason = reason })),
            $"« {name} » refusée : le dossier passe en « Complément demandé » et l'étudiant est notifié.");
        if (ok) SelectNextPending(typeId);
    }

    [RelayCommand]
    private void OpenInWindow()
    {
        if (CurrentFile is null || SelectedDocument is null) return;
        DocumentViewerWindow.Open(CurrentFile, $"{SelectedDocument.Name} – {App?.Personal.FirstName} {App?.Personal.LastName}");
    }

    private Task DecideAsync(DecisionAction action, string? comment, string success) => ExecuteAsync(async () =>
    {
        var updated = await Api.PostAsync<ApplicationDto>($"api/admin/dossiers/{ApplicationId}/decision",
            new DecisionRequest { Action = action, Comment = comment, GroupId = action == DecisionAction.Validation ? SelectedGroup?.Id : null });
        await RefreshAsync(updated);
    }, success);

    [RelayCommand]
    private async Task Validate()
    {
        if (App is null) return;
        var group = SelectedGroup is null ? "affectation automatique au groupe le moins chargé" : $"groupe {SelectedGroup.Name}";
        if (!await Dialogs.ConfirmAsync("Valider l'inscription",
                $"Valider l'inscription de {App.Personal.FirstName} {App.Personal.LastName} en {App.ProgramCode} {App.LevelCode} ({group}) ?\n" +
                "Un numéro d'inscription et une attestation seront générés et l'étudiant sera notifié.", "Valider l'inscription")) return;
        await DecideAsync(DecisionAction.Validation, null, "Inscription validée : numéro d'inscription et attestation générés.");
    }

    [RelayCommand]
    private async Task RequestComplement()
    {
        var comment = await Dialogs.PromptAsync("Demander un complément", "Précisez à l'étudiant ce qu'il doit corriger ou fournir.",
            "Message à l'étudiant", minLength: 5, confirmText: "Envoyer la demande");
        if (comment is null) return;
        await DecideAsync(DecisionAction.DemandeComplement, comment, "Demande de complément envoyée à l'étudiant.");
    }

    [RelayCommand]
    private async Task Reject()
    {
        var comment = await Dialogs.PromptAsync("Rejeter le dossier",
            "Le rejet est définitif pour ce dossier. Indiquez le motif, qui sera communiqué à l'étudiant.",
            "Motif du rejet (10 caractères minimum)", minLength: 10, confirmText: "Rejeter le dossier", danger: true);
        if (comment is null) return;
        await DecideAsync(DecisionAction.Rejet, comment, "Le dossier a été rejeté et l'étudiant a été notifié.");
    }

    [RelayCommand]
    private Task DownloadCertificate() => ExecuteAsync(async () =>
    {
        var file = await Api.DownloadAsync($"api/admin/dossiers/{ApplicationId}/attestation", $"attestation-{App?.RegistrationNumber}.pdf");
        var path = await Dialogs.SaveFileAsync(file, "Document PDF (*.pdf)|*.pdf");
        if (path is null) return;
        Dialogs.Toast("Attestation enregistrée.");
        Dialogs.OpenWithShell(path);
    });
}
