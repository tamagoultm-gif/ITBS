using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ITBS.Contracts;
using ITBS.Desktop.Services;
using ITBS.Desktop.ViewModels.Common;

namespace ITBS.Desktop.ViewModels.Teacher;

/// <summary>Tableau de bord enseignant : synthèse des demandes, actions attendues, prochaines séances.</summary>
public partial class TeacherDashboardViewModel : PageViewModel
{
    public TeacherDashboardViewModel()
    {
        Title = "Tableau de bord";
    }

    [ObservableProperty] private TeacherDashboardDto? _data;

    public string Greeting => Data is null ? "" : $"Bonjour {Data.FirstName} 👋";

    protected override async Task OnLoadAsync()
    {
        Data = await Api.GetAsync<TeacherDashboardDto>("api/enseignant/tableau-de-bord");
        OnPropertyChanged(nameof(Greeting));
    }

    [RelayCommand] private Task NewRequest() => Nav.NavigateRootAsync<RequestEditorViewModel>();
    [RelayCommand] private Task OpenRequests() => Nav.NavigateRootAsync<MyRequestsViewModel>();
    [RelayCommand] private Task OpenRequest(TrainingRequestDto r) => Nav.NavigateRootAsync<MyRequestsViewModel>(r.Id);
    [RelayCommand] private Task OpenCalendar() => Nav.NavigateRootAsync<CalendarViewModel>();
    [RelayCommand] private Task OpenNotification(NotificationDto n) => NotificationRouter.OpenAsync(n);
}

/// <summary>Suivi des demandes de formation de l'enseignant (BF-F3 à BF-F6).</summary>
public partial class MyRequestsViewModel : PageViewModel
{
    public MyRequestsViewModel()
    {
        Title = "Mes demandes de formation";
    }

    public ObservableCollection<TrainingRequestDto> Requests { get; } = new();

    public List<Option<TrainingRequestStatus?>> StatusOptions { get; } =
        new[] { new Option<TrainingRequestStatus?>(null, "Tous les états") }
            .Concat(Enum.GetValues<TrainingRequestStatus>().Select(s => new Option<TrainingRequestStatus?>(s, s.ToLabel())))
            .ToList();

    [ObservableProperty] private TrainingRequestStatus? _statusFilter;
    [ObservableProperty] private string? _search;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection), nameof(ProposedSlot))]
    private TrainingRequestDto? _selected;

    public bool HasSelection => Selected is not null;

    /// <summary>Créneau proposé par l'administration en attente de réponse.</summary>
    public TimeSlotDto? ProposedSlot => Selected?.Slots
        .Where(s => s.Origin == SlotOrigin.Administration && s.Status == SlotStatus.Propose)
        .OrderByDescending(s => s.CreatedAtUtc).FirstOrDefault();

    protected override async Task OnLoadAsync()
    {
        var keep = Selected?.Id ?? Parameter as int?;
        var list = await Api.GetAsync<List<TrainingRequestDto>>(Query.Build("api/formations/demandes", ("status", StatusFilter), ("search", Search)));
        Requests.Clear();
        foreach (var r in list) Requests.Add(r);
        IsEmpty = list.Count == 0;
        Selected = Requests.FirstOrDefault(r => r.Id == keep) ?? Requests.FirstOrDefault();
    }

    partial void OnStatusFilterChanged(TrainingRequestStatus? value) => _ = LoadAsync(true);

    [RelayCommand] private Task ApplySearch() => LoadAsync(true);
    [RelayCommand] private Task NewRequest() => Nav.NavigateAsync<RequestEditorViewModel>();

    [RelayCommand]
    private Task Edit()
    {
        if (Selected is null) return Task.CompletedTask;
        return Nav.NavigateAsync<RequestEditorViewModel>(Selected.Id);
    }

    private void Replace(TrainingRequestDto updated)
    {
        var index = Requests.IndexOf(Requests.First(r => r.Id == updated.Id));
        Requests[index] = updated;
        Selected = updated;
    }

    [RelayCommand]
    private async Task Cancel()
    {
        if (Selected is null) return;
        var reason = await Dialogs.PromptAsync("Annuler la demande", $"Annuler la demande « {Selected.Title} » ? Cette action est définitive.",
            "Motif de l'annulation", minLength: 5, confirmText: "Annuler la demande", danger: true);
        if (reason is null) return;
        var id = Selected.Id;
        await ExecuteAsync(async () => Replace(await Api.PostAsync<TrainingRequestDto>($"api/formations/demandes/{id}/annuler", new ReasonRequest { Reason = reason })),
            "La demande a été annulée.");
    }

    [RelayCommand]
    private async Task AcceptProposal()
    {
        if (Selected is null || ProposedSlot is null) return;
        var slot = ProposedSlot;
        if (!await Dialogs.ConfirmAsync("Accepter le créneau proposé",
                $"Confirmer la séance du {slot.StartsAt:dddd dd/MM/yyyy} de {slot.StartsAt:HH\\:mm} à {slot.EndsAt:HH\\:mm}" +
                (slot.ClassroomName is null ? "" : $" en salle {slot.ClassroomName}") + " ?", "Accepter")) return;
        var id = Selected.Id;
        await ExecuteAsync(async () => Replace(await Api.PostAsync<TrainingRequestDto>($"api/formations/demandes/{id}/reponse-proposition",
            new RespondProposalRequest { Accept = true })), "Créneau accepté : la séance est planifiée et les étudiants concernés sont notifiés.");
    }

    [RelayCommand]
    private async Task DeclineProposal()
    {
        if (Selected is null || ProposedSlot is null) return;
        var comment = await Dialogs.PromptAsync("Refuser le créneau proposé",
            "Indiquez pourquoi ce créneau ne vous convient pas (et éventuellement vos disponibilités).", "Commentaire", minLength: 5, confirmText: "Refuser le créneau", danger: true);
        if (comment is null) return;
        var id = Selected.Id;
        await ExecuteAsync(async () => Replace(await Api.PostAsync<TrainingRequestDto>($"api/formations/demandes/{id}/reponse-proposition",
            new RespondProposalRequest { Accept = false, Comment = comment })), "Votre réponse a été transmise à l'administration.");
    }

    [RelayCommand]
    private async Task RequestCancellation()
    {
        if (Selected is null) return;
        var reason = await Dialogs.PromptAsync("Demander l'annulation de la séance",
            "La séance est déjà planifiée : l'administration doit valider son annulation.", "Motif", minLength: 5, confirmText: "Envoyer la demande", danger: true);
        if (reason is null) return;
        var id = Selected.Id;
        await ExecuteAsync(async () => Replace(await Api.PostAsync<TrainingRequestDto>($"api/formations/demandes/{id}/demande-annulation", new ReasonRequest { Reason = reason })),
            "Votre demande d'annulation a été transmise à l'administration.");
    }
}

/// <summary>Création / modification d'une demande de formation (BF-F1, BF-F2).</summary>
public partial class RequestEditorViewModel : PageViewModel
{
    public RequestEditorViewModel()
    {
        Title = "Nouvelle demande de formation";
        for (var minutes = 8 * 60; minutes <= 18 * 60 + 30; minutes += 30)
            Times.Add($"{minutes / 60:00}:{minutes % 60:00}");
    }

    public List<string> Times { get; } = new();
    public List<Option<int>> Durations { get; } = new()
    {
        new(60, "1 h"), new(90, "1 h 30"), new(120, "2 h"), new(150, "2 h 30"), new(180, "3 h"), new(240, "4 h"), new(300, "5 h"), new(360, "6 h")
    };
    public List<Option<ClassroomType?>> RoomTypes { get; } = new()
    {
        new(null, "Indifférent"), new(ClassroomType.Cours, "Salle de cours"), new(ClassroomType.Laboratoire, "Laboratoire"), new(ClassroomType.Amphitheatre, "Amphithéâtre")
    };

    public ObservableCollection<Selectable<GroupDto>> Groups { get; } = new();

    [ObservableProperty] private int? _editingId;
    [ObservableProperty] private string _requestTitle = "";
    [ObservableProperty] private string? _description;
    [ObservableProperty] private DateTime? _date;
    [ObservableProperty] private string? _time = "09:00";
    [ObservableProperty] private int _duration = 120;
    [ObservableProperty] private string _participants = "";
    [ObservableProperty] private bool _needsProjector;
    [ObservableProperty] private bool _needsComputers;
    [ObservableProperty] private bool _needsInternet;
    [ObservableProperty] private ClassroomType? _roomType;
    [ObservableProperty] private string? _otherNeeds;
    [ObservableProperty] private DateTime? _alt1Date;
    [ObservableProperty] private string? _alt1Time;
    [ObservableProperty] private DateTime? _alt2Date;
    [ObservableProperty] private string? _alt2Time;
    [ObservableProperty] private string? _groupFilter;

    public DateTime MinDate => DateTime.Today.AddDays(1);
    public string SelectedGroupsSummary
    {
        get
        {
            var selected = Groups.Where(g => g.IsSelected).ToList();
            return selected.Count == 0 ? "Aucun groupe sélectionné"
                : $"{selected.Count} groupe(s) · {selected.Sum(g => g.Item.StudentCount)} étudiant(s) inscrit(s)";
        }
    }

    protected override async Task OnLoadAsync()
    {
        var groups = await Api.GetAsync<List<GroupDto>>("api/reference/groupes");
        Groups.Clear();
        foreach (var g in groups.Where(g => g.IsActive).OrderBy(g => g.ProgramCode).ThenBy(g => g.Name))
        {
            var s = new Selectable<GroupDto>(g);
            s.PropertyChanged += (_, _) => OnPropertyChanged(nameof(SelectedGroupsSummary));
            Groups.Add(s);
        }

        EditingId = Parameter as int?;
        if (EditingId is { } id)
        {
            var r = await Api.GetAsync<TrainingRequestDto>($"api/formations/demandes/{id}");
            Title = $"Modifier la demande « {r.Title} »";
            RequestTitle = r.Title;
            Description = r.Description;
            Date = r.RequestedStart.Date;
            Time = r.RequestedStart.ToString("HH:mm");
            if (!Times.Contains(Time)) Times.Add(Time);
            Duration = r.DurationMinutes;
            Participants = r.ParticipantCount.ToString();
            NeedsProjector = r.NeedsProjector;
            NeedsComputers = r.NeedsComputers;
            NeedsInternet = r.NeedsInternet;
            RoomType = r.PreferredRoomType;
            OtherNeeds = r.OtherNeeds;
            foreach (var g in Groups) g.IsSelected = r.Groups.Any(x => x.Id == g.Item.Id);
            var alternatives = r.Slots.Where(s => s.Origin == SlotOrigin.Enseignant).OrderBy(s => s.StartsAt)
                .Where(s => s.StartsAt != r.RequestedStart).Take(2).ToList();
            if (alternatives.Count > 0) { Alt1Date = alternatives[0].StartsAt.Date; Alt1Time = alternatives[0].StartsAt.ToString("HH:mm"); }
            if (alternatives.Count > 1) { Alt2Date = alternatives[1].StartsAt.Date; Alt2Time = alternatives[1].StartsAt.ToString("HH:mm"); }
        }
        OnPropertyChanged(nameof(SelectedGroupsSummary));
    }

    [RelayCommand]
    private void UseGroupHeadcount()
    {
        var total = Groups.Where(g => g.IsSelected).Sum(g => g.Item.StudentCount);
        if (total > 0) Participants = total.ToString();
    }

    private static DateTime? Combine(DateTime? date, string? time)
    {
        if (date is null || string.IsNullOrWhiteSpace(time)) return null;
        return TimeSpan.TryParseExact(time, @"hh\:mm", CultureInfo.InvariantCulture, out var t) ? date.Value.Date + t : null;
    }

    private List<string> Validate(out TrainingRequestSaveRequest? request)
    {
        request = null;
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(RequestTitle) || RequestTitle.Trim().Length < 3) errors.Add("Le titre de la formation est obligatoire (3 caractères minimum).");
        var start = Combine(Date, Time);
        if (start is null) errors.Add("Indiquez la date et l'heure souhaitées.");
        if (!int.TryParse(Participants, out var count) || count <= 0) errors.Add("Le nombre de participants doit être un entier positif.");
        var groupIds = Groups.Where(g => g.IsSelected).Select(g => g.Item.Id).ToList();
        if (groupIds.Count == 0) errors.Add("Sélectionnez au moins un groupe concerné.");

        var alternatives = new List<AlternativeSlotInput>();
        foreach (var (d, t, label) in new[] { (Alt1Date, Alt1Time, "1"), (Alt2Date, Alt2Time, "2") })
        {
            if (d is null && string.IsNullOrWhiteSpace(t)) continue;
            var alt = Combine(d, t);
            if (alt is null) errors.Add($"Le créneau de remplacement {label} est incomplet (date et heure).");
            else if (alt == start) errors.Add($"Le créneau de remplacement {label} est identique au créneau principal.");
            else alternatives.Add(new AlternativeSlotInput { StartsAt = alt.Value });
        }
        if (errors.Count > 0) return errors;

        request = new TrainingRequestSaveRequest
        {
            Title = RequestTitle.Trim(), Description = Description, RequestedStart = start!.Value, DurationMinutes = Duration,
            ParticipantCount = count, GroupIds = groupIds, NeedsProjector = NeedsProjector, NeedsComputers = NeedsComputers,
            NeedsInternet = NeedsInternet, PreferredRoomType = RoomType, OtherNeeds = OtherNeeds, AlternativeSlots = alternatives
        };
        return errors;
    }

    [RelayCommand]
    private async Task Save()
    {
        var errors = Validate(out var request);
        if (errors.Count > 0)
        {
            await Dialogs.ShowErrorAsync("Formulaire incomplet", string.Join("\n", errors.Select(e => "• " + e)));
            return;
        }
        TrainingRequestDto? saved = null;
        var ok = await ExecuteAsync(async () =>
        {
            saved = EditingId is { } id
                ? await Api.PutAsync<TrainingRequestDto>($"api/formations/demandes/{id}", request!)
                : await Api.PostAsync<TrainingRequestDto>("api/formations/demandes", request!);
        }, EditingId is null
            ? "Votre demande a été envoyée à l'administration. Vous serez notifié de sa prise en charge."
            : "Votre demande a été mise à jour.");
        if (ok && saved is not null) await Nav.NavigateRootAsync<MyRequestsViewModel>(saved.Id);
    }

    [RelayCommand]
    private async Task Discard()
    {
        if (!string.IsNullOrWhiteSpace(RequestTitle) &&
            !await Dialogs.ConfirmAsync("Abandonner la saisie", "Les informations saisies ne seront pas enregistrées.", "Abandonner", danger: true)) return;
        if (Nav.CanGoBack) await Nav.GoBackAsync();
        else await Nav.NavigateRootAsync<MyRequestsViewModel>();
    }
}
