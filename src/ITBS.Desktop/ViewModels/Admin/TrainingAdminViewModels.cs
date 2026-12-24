using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ITBS.Contracts;
using ITBS.Desktop.Services;

namespace ITBS.Desktop.ViewModels.Admin;

/// <summary>Outils communs de saisie date + heure.</summary>
public static class TimeInput
{
    public static List<string> HalfHours { get; } = Enumerable.Range(0, 24).Select(i => 8 * 60 + i * 30)
        .Where(m => m <= 20 * 60).Select(m => $"{m / 60:00}:{m % 60:00}").ToList();

    public static DateTime? Combine(DateTime? date, string? time)
    {
        if (date is null || string.IsNullOrWhiteSpace(time)) return null;
        return TimeSpan.TryParseExact(time, @"hh\:mm", CultureInfo.InvariantCulture, out var t) ? date.Value.Date + t : null;
    }
}

/// <summary>Un créneau candidat d'une demande, avec la salle choisie par l'administrateur.</summary>
public partial class SlotChoice : ObservableObject
{
    public SlotChoice(SlotAnalysisDto analysis)
    {
        Analysis = analysis;
        _selectedRoom = analysis.AvailableRooms.FirstOrDefault();
    }

    public SlotAnalysisDto Analysis { get; }
    [ObservableProperty] private ClassroomDto? _selectedRoom;
    public bool HasConflicts => Analysis.Conflicts.Count > 0;
    public bool HasNoRoom => Analysis.AvailableRooms.Count == 0;
}

/// <summary>Traitement des demandes de formation : disponibilités, acceptation, proposition, refus (BF-A9 à BF-A12, RG1 à RG6).</summary>
public partial class TrainingRequestsAdminViewModel : PageViewModel
{
    public TrainingRequestsAdminViewModel()
    {
        Title = "Demandes de formation";
    }

    public ObservableCollection<TrainingRequestDto> Requests { get; } = new();
    public ObservableCollection<SlotChoice> SlotChoices { get; } = new();
    public ObservableCollection<ClassroomDto> ProposeRooms { get; } = new();
    public List<string> Times => TimeInput.HalfHours;

    public List<Option<TrainingRequestStatus?>> StatusOptions { get; } =
        new[] { new Option<TrainingRequestStatus?>(null, "Tous les états") }
            .Concat(Enum.GetValues<TrainingRequestStatus>().Select(s => new Option<TrainingRequestStatus?>(s, s.ToLabel())))
            .ToList();

    [ObservableProperty] private TrainingRequestStatus? _statusFilter;
    [ObservableProperty] private string? _search;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection), nameof(IsActionable), nameof(CanCancelSession))]
    private TrainingRequestDto? _selected;

    [ObservableProperty] private bool _isAvailabilityLoading;
    [ObservableProperty] private string? _availabilityError;
    [ObservableProperty] private string? _decisionComment;

    // Proposition d'un autre créneau
    [ObservableProperty] private DateTime? _proposeDate;
    [ObservableProperty] private string? _proposeStart;
    [ObservableProperty] private string? _proposeEnd;
    [ObservableProperty] private ClassroomDto? _proposeRoom;
    [ObservableProperty] private string? _proposeComment;
    [ObservableProperty] private bool _roomsSearched;

    public bool HasSelection => Selected is not null;
    public bool IsActionable => Selected?.Status is TrainingRequestStatus.EnAttente or TrainingRequestStatus.CreneauPropose;
    public bool CanCancelSession => Selected?.Session is { Status: TrainingSessionStatus.Planifiee };

    protected override async Task OnLoadAsync()
    {
        var keep = Selected?.Id ?? Parameter as int?;
        var list = await Api.GetAsync<List<TrainingRequestDto>>(Query.Build("api/formations/demandes", ("status", StatusFilter), ("search", Search)));
        Requests.Clear();
        foreach (var r in list
                     .OrderBy(r => r.Status is TrainingRequestStatus.EnAttente ? 0 : r.CancellationRequested ? 1 : r.Status == TrainingRequestStatus.CreneauPropose ? 2 : 3)
                     .ThenBy(r => r.RequestedStart))
            Requests.Add(r);
        IsEmpty = Requests.Count == 0;
        Selected = Requests.FirstOrDefault(r => r.Id == keep) ?? Requests.FirstOrDefault();
    }

    partial void OnStatusFilterChanged(TrainingRequestStatus? value) => _ = LoadAsync(true);
    [RelayCommand] private Task ApplySearch() => LoadAsync(true);

    partial void OnSelectedChanged(TrainingRequestDto? value)
    {
        SlotChoices.Clear();
        ProposeRooms.Clear();
        RoomsSearched = false;
        DecisionComment = null;
        ProposeComment = null;
        ProposeRoom = null;
        AvailabilityError = null;
        if (value is null) return;
        ProposeDate = value.RequestedStart.Date;
        ProposeStart = value.RequestedStart.ToString("HH:mm");
        ProposeEnd = value.RequestedEnd.ToString("HH:mm");
        if (IsActionable) _ = LoadAvailabilityAsync(value.Id);
    }

    private async Task LoadAvailabilityAsync(int id)
    {
        IsAvailabilityLoading = true;
        try
        {
            var availability = await Api.GetAsync<RequestAvailabilityDto>($"api/admin/formations/demandes/{id}/disponibilites");
            if (Selected?.Id != id) return;
            SlotChoices.Clear();
            foreach (var s in availability.Slots) SlotChoices.Add(new SlotChoice(s));
        }
        catch (ApiException ex)
        {
            AvailabilityError = ex.FullMessage;
        }
        catch (Exception ex)
        {
            AppLog.Error(ex, "TrainingAdmin.Availability");
            AvailabilityError = "Impossible de calculer les disponibilités : " + ex.Message;
        }
        finally
        {
            IsAvailabilityLoading = false;
        }
    }

    [RelayCommand]
    private Task RefreshAvailability() => Selected is null ? Task.CompletedTask : LoadAvailabilityAsync(Selected.Id);

    private void Replace(TrainingRequestDto updated)
    {
        var existing = Requests.FirstOrDefault(r => r.Id == updated.Id);
        if (existing is not null) Requests[Requests.IndexOf(existing)] = updated;
        Selected = updated;
    }

    [RelayCommand]
    private async Task Accept(SlotChoice choice)
    {
        if (Selected is null) return;
        if (choice.SelectedRoom is null)
        {
            await Dialogs.ShowErrorAsync("Salle requise", "Aucune salle disponible n'est sélectionnée pour ce créneau.");
            return;
        }
        var a = choice.Analysis;
        if (!await Dialogs.ConfirmAsync("Planifier la formation",
                $"Planifier « {Selected.Title} » le {a.StartsAt:dddd dd/MM/yyyy} de {a.StartsAt:HH\\:mm} à {a.EndsAt:HH\\:mm} en salle {choice.SelectedRoom.Name} ?\n" +
                "La disponibilité est revérifiée au moment de la réservation ; l'enseignant et les étudiants concernés seront notifiés.", "Planifier")) return;
        var id = Selected.Id;
        var ok = await ExecuteAsync(async () => Replace(await Api.PostAsync<TrainingRequestDto>($"api/admin/formations/demandes/{id}/accepter",
            new AcceptTrainingRequest { ClassroomId = choice.SelectedRoom.Id, SlotId = a.SlotId, Comment = DecisionComment })),
            "Formation planifiée : la salle est réservée et les notifications ont été envoyées.");
        if (!ok && Selected?.Id == id) await LoadAvailabilityAsync(id);
    }

    [RelayCommand]
    private async Task SearchRooms()
    {
        if (Selected is null) return;
        var start = TimeInput.Combine(ProposeDate, ProposeStart);
        var end = TimeInput.Combine(ProposeDate, ProposeEnd);
        if (start is null || end is null || end <= start)
        {
            await Dialogs.ShowErrorAsync("Créneau invalide", "Indiquez une date, une heure de début et une heure de fin postérieure au début.");
            return;
        }
        var r = Selected;
        await ExecuteAsync(async () =>
        {
            var rooms = await Api.GetAsync<List<ClassroomDto>>(Query.Build("api/admin/salles/disponibles",
                ("debut", start), ("fin", end), ("capacite", r.ParticipantCount), ("projecteur", r.NeedsProjector),
                ("ordinateurs", r.NeedsComputers), ("internet", r.NeedsInternet), ("type", r.PreferredRoomType)));
            ProposeRooms.Clear();
            foreach (var room in rooms) ProposeRooms.Add(room);
            ProposeRoom = ProposeRooms.FirstOrDefault();
            RoomsSearched = true;
        });
    }

    [RelayCommand]
    private async Task Propose()
    {
        if (Selected is null) return;
        var start = TimeInput.Combine(ProposeDate, ProposeStart);
        var end = TimeInput.Combine(ProposeDate, ProposeEnd);
        if (start is null || end is null || end <= start)
        {
            await Dialogs.ShowErrorAsync("Créneau invalide", "Indiquez une date, une heure de début et une heure de fin postérieure au début.");
            return;
        }
        var id = Selected.Id;
        await ExecuteAsync(async () => Replace(await Api.PostAsync<TrainingRequestDto>($"api/admin/formations/demandes/{id}/proposer-creneau",
            new ProposeSlotRequest { StartsAt = start.Value, EndsAt = end.Value, ClassroomId = ProposeRoom?.Id, Comment = ProposeComment })),
            "Créneau proposé à l'enseignant, qui doit l'accepter ou le refuser.");
    }

    [RelayCommand]
    private async Task Refuse()
    {
        if (Selected is null) return;
        var reason = await Dialogs.PromptAsync("Refuser la demande", $"Refuser la demande « {Selected.Title} » de {Selected.TeacherName} ?",
            "Motif du refus", minLength: 5, confirmText: "Refuser la demande", danger: true);
        if (reason is null) return;
        var id = Selected.Id;
        await ExecuteAsync(async () => Replace(await Api.PostAsync<TrainingRequestDto>($"api/admin/formations/demandes/{id}/refuser", new ReasonRequest { Reason = reason })),
            "La demande a été refusée et l'enseignant a été notifié.");
    }

    [RelayCommand]
    private async Task CancelSession()
    {
        if (Selected?.Session is not { } session) return;
        var reason = await Dialogs.PromptAsync("Annuler la séance",
            $"Annuler la séance « {session.Title} » du {session.StartsAt:dd/MM/yyyy HH\\:mm} ? La salle sera libérée et les participants notifiés.",
            "Motif de l'annulation", minLength: 5, confirmText: "Annuler la séance", danger: true, initial: Selected.CancellationReason);
        if (reason is null) return;
        var ok = await ExecuteAsync(() => Api.PostAsync<TrainingSessionDto>($"api/admin/formations/seances/{session.Id}/annuler", new ReasonRequest { Reason = reason }),
            "Séance annulée : la salle est libérée et les participants ont été notifiés.");
        if (ok) await LoadAsync(true);
    }
}

/// <summary>Séances planifiées : consultation, report (avec revérification), annulation.</summary>
public partial class SessionsViewModel : PageViewModel
{
    public SessionsViewModel()
    {
        Title = "Séances planifiées";
    }

    public ObservableCollection<TrainingSessionDto> Sessions { get; } = new();
    public ObservableCollection<ClassroomDto> Rooms { get; } = new();
    public List<string> Times => TimeInput.HalfHours;

    public List<Option<TrainingSessionStatus?>> StatusOptions { get; } =
        new[] { new Option<TrainingSessionStatus?>(null, "Tous les états") }
            .Concat(Enum.GetValues<TrainingSessionStatus>().Select(s => new Option<TrainingSessionStatus?>(s, s.ToLabel())))
            .ToList();

    [ObservableProperty] private DateTime? _from = DateTime.Today;
    [ObservableProperty] private DateTime? _to = DateTime.Today.AddDays(60);
    [ObservableProperty] private TrainingSessionStatus? _statusFilter = TrainingSessionStatus.Planifiee;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection), nameof(CanModify))]
    private TrainingSessionDto? _selected;

    [ObservableProperty] private DateTime? _newDate;
    [ObservableProperty] private string? _newStart;
    [ObservableProperty] private string? _newEnd;
    [ObservableProperty] private ClassroomDto? _newRoom;
    [ObservableProperty] private string? _rescheduleReason;
    [ObservableProperty] private bool _roomsSearched;

    public bool HasSelection => Selected is not null;
    public bool CanModify => Selected?.Status == TrainingSessionStatus.Planifiee;

    protected override async Task OnLoadAsync()
    {
        var keep = Selected?.Id;
        var list = await Api.GetAsync<List<TrainingSessionDto>>(Query.Build("api/admin/formations/seances",
            ("du", From), ("au", To?.Date.AddDays(1).AddSeconds(-1)), ("etat", StatusFilter)));
        Sessions.Clear();
        foreach (var s in list.OrderBy(s => s.StartsAt)) Sessions.Add(s);
        IsEmpty = Sessions.Count == 0;
        Selected = Sessions.FirstOrDefault(s => s.Id == keep) ?? Sessions.FirstOrDefault();
    }

    partial void OnStatusFilterChanged(TrainingSessionStatus? value) => _ = LoadAsync(true);
    [RelayCommand] private Task ApplyFilters() => LoadAsync(true);

    partial void OnSelectedChanged(TrainingSessionDto? value)
    {
        Rooms.Clear();
        RoomsSearched = false;
        NewRoom = null;
        RescheduleReason = null;
        if (value is null) return;
        NewDate = value.StartsAt.Date;
        NewStart = value.StartsAt.ToString("HH:mm");
        NewEnd = value.EndsAt.ToString("HH:mm");
    }

    [RelayCommand]
    private async Task SearchRooms()
    {
        if (Selected is null) return;
        var start = TimeInput.Combine(NewDate, NewStart);
        var end = TimeInput.Combine(NewDate, NewEnd);
        if (start is null || end is null || end <= start)
        {
            await Dialogs.ShowErrorAsync("Créneau invalide", "Indiquez une date, une heure de début et une heure de fin postérieure au début.");
            return;
        }
        var s = Selected;
        await ExecuteAsync(async () =>
        {
            var rooms = await Api.GetAsync<List<ClassroomDto>>(Query.Build("api/admin/salles/disponibles",
                ("debut", start), ("fin", end), ("capacite", s.ParticipantCount), ("exclureSeanceId", s.Id)));
            Rooms.Clear();
            foreach (var r in rooms) Rooms.Add(r);
            NewRoom = Rooms.FirstOrDefault(r => r.Id == s.ClassroomId) ?? Rooms.FirstOrDefault();
            RoomsSearched = true;
        });
    }

    [RelayCommand]
    private async Task Reschedule()
    {
        if (Selected is null) return;
        var start = TimeInput.Combine(NewDate, NewStart);
        var end = TimeInput.Combine(NewDate, NewEnd);
        var errors = new List<string>();
        if (start is null || end is null || end <= start) errors.Add("Le nouveau créneau est invalide.");
        if (NewRoom is null) errors.Add("Recherchez puis choisissez une salle disponible.");
        if (string.IsNullOrWhiteSpace(RescheduleReason) || RescheduleReason.Trim().Length < 5) errors.Add("Le motif du report est obligatoire (5 caractères minimum).");
        if (errors.Count > 0)
        {
            await Dialogs.ShowErrorAsync("Report impossible", string.Join("\n", errors.Select(e => "• " + e)));
            return;
        }
        if (!await Dialogs.ConfirmAsync("Reporter la séance",
                $"Déplacer « {Selected.Title} » au {start:dddd dd/MM/yyyy} de {start:HH\\:mm} à {end:HH\\:mm} en salle {NewRoom!.Name} ? Les participants seront notifiés.",
                "Reporter")) return;
        var id = Selected.Id;
        var ok = await ExecuteAsync(() => Api.PostAsync<TrainingSessionDto>($"api/admin/formations/seances/{id}/reporter",
            new RescheduleSessionRequest { StartsAt = start!.Value, EndsAt = end!.Value, ClassroomId = NewRoom.Id, Reason = RescheduleReason!.Trim() }),
            "Séance reportée et participants notifiés.");
        if (ok) await LoadAsync(true);
    }

    [RelayCommand]
    private async Task Cancel()
    {
        if (Selected is null) return;
        var reason = await Dialogs.PromptAsync("Annuler la séance",
            $"Annuler « {Selected.Title} » du {Selected.StartsAt:dd/MM/yyyy HH\\:mm} ? La salle sera libérée et les participants notifiés.",
            "Motif de l'annulation", minLength: 5, confirmText: "Annuler la séance", danger: true, initial: Selected.CancellationReason);
        if (reason is null) return;
        var id = Selected.Id;
        var ok = await ExecuteAsync(() => Api.PostAsync<TrainingSessionDto>($"api/admin/formations/seances/{id}/annuler", new ReasonRequest { Reason = reason }),
            "Séance annulée et participants notifiés.");
        if (ok) await LoadAsync(true);
    }
}

/// <summary>Gestion des salles : équipements, capacité, indisponibilités (BF-A13).</summary>
public partial class ClassroomsViewModel : PageViewModel
{
    public ClassroomsViewModel()
    {
        Title = "Salles";
    }

    public ObservableCollection<ClassroomDto> Rooms { get; } = new();
    public List<string> Times => TimeInput.HalfHours;
    public List<Option<ClassroomType>> TypeOptions { get; } =
        Enum.GetValues<ClassroomType>().Select(t => new Option<ClassroomType>(t, t.ToLabel())).ToList();

    [ObservableProperty] private string? _search;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection), nameof(ShowDetail))]
    private ClassroomDto? _selected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditing), nameof(EditorTitle), nameof(ShowDetail))]
    private ClassroomSaveRequest? _editor;

    [ObservableProperty] private int? _editingId;
    [ObservableProperty] private string _capacityText = "";
    [ObservableProperty] private string _computerCountText = "0";

    [ObservableProperty] private DateTime? _unavailableFrom = DateTime.Today.AddDays(1);
    [ObservableProperty] private string? _unavailableFromTime = "08:00";
    [ObservableProperty] private DateTime? _unavailableTo = DateTime.Today.AddDays(1);
    [ObservableProperty] private string? _unavailableToTime = "18:00";
    [ObservableProperty] private string? _unavailableReason;

    public bool HasSelection => Selected is not null;
    public bool IsEditing => Editor is not null;
    public bool ShowDetail => Selected is not null && Editor is null;
    public string EditorTitle => EditingId is null ? "Nouvelle salle" : "Modifier la salle";

    protected override async Task OnLoadAsync()
    {
        var keep = Selected?.Id;
        var list = await Api.GetAsync<List<ClassroomDto>>(Query.Build("api/admin/salles", ("inactives", true), ("recherche", Search)));
        Rooms.Clear();
        foreach (var r in list) Rooms.Add(r);
        IsEmpty = Rooms.Count == 0;
        Selected = Rooms.FirstOrDefault(r => r.Id == keep) ?? Rooms.FirstOrDefault();
    }

    [RelayCommand] private Task ApplySearch() => LoadAsync(true);

    [RelayCommand]
    private void New()
    {
        EditingId = null;
        Editor = new ClassroomSaveRequest();
        CapacityText = "30";
        ComputerCountText = "0";
        OnPropertyChanged(nameof(EditorTitle));
    }

    [RelayCommand]
    private void Edit()
    {
        if (Selected is null) return;
        var r = Selected;
        EditingId = r.Id;
        Editor = new ClassroomSaveRequest
        {
            Name = r.Name, Building = r.Building, Capacity = r.Capacity, Type = r.Type, HasProjector = r.HasProjector, HasComputers = r.HasComputers,
            ComputerCount = r.ComputerCount, HasInternet = r.HasInternet, OtherEquipment = r.OtherEquipment, IsActive = r.IsActive
        };
        CapacityText = r.Capacity.ToString();
        ComputerCountText = r.ComputerCount.ToString();
        OnPropertyChanged(nameof(EditorTitle));
    }

    [RelayCommand] private void CloseEditor() => Editor = null;

    [RelayCommand]
    private async Task Save()
    {
        if (Editor is null) return;
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(Editor.Name)) errors.Add("Le nom de la salle est obligatoire.");
        if (string.IsNullOrWhiteSpace(Editor.Building)) errors.Add("Le bloc est obligatoire.");
        if (!int.TryParse(CapacityText, out var capacity) || capacity <= 0) errors.Add("La capacité doit être un entier positif.");
        if (!int.TryParse(ComputerCountText, out var computers) || computers < 0) errors.Add("Le nombre d'ordinateurs doit être un entier positif ou nul.");
        if (errors.Count > 0)
        {
            await Dialogs.ShowErrorAsync("Formulaire incomplet", string.Join("\n", errors.Select(e => "• " + e)));
            return;
        }
        Editor.Capacity = capacity;
        Editor.ComputerCount = Editor.HasComputers ? computers : 0;
        var id = EditingId;
        ClassroomDto? saved = null;
        var ok = await ExecuteAsync(async () =>
        {
            saved = id is { } existing
                ? await Api.PutAsync<ClassroomDto>($"api/admin/salles/{existing}", Editor)
                : await Api.PostAsync<ClassroomDto>("api/admin/salles", Editor);
        }, id is null ? "Salle créée." : "Salle mise à jour.");
        if (!ok || saved is null) return;
        Editor = null;
        await LoadAsync(true);
        Selected = Rooms.FirstOrDefault(r => r.Id == saved.Id) ?? Selected;
    }

    [RelayCommand]
    private async Task Delete()
    {
        if (Selected is null) return;
        if (!await Dialogs.ConfirmAsync("Supprimer la salle",
                $"Supprimer la salle « {Selected.Name} » ? Une salle ayant des séances planifiées ne peut pas être supprimée : désactivez-la plutôt.",
                "Supprimer", danger: true)) return;
        var id = Selected.Id;
        var ok = await ExecuteAsync(() => Api.DeleteAsync($"api/admin/salles/{id}"), "Salle supprimée.");
        if (ok)
        {
            Selected = null;
            await LoadAsync(true);
        }
    }

    private void ReplaceRoom(ClassroomDto updated)
    {
        var existing = Rooms.FirstOrDefault(r => r.Id == updated.Id);
        if (existing is not null) Rooms[Rooms.IndexOf(existing)] = updated;
        Selected = updated;
    }

    [RelayCommand]
    private async Task AddUnavailability()
    {
        if (Selected is null) return;
        var start = TimeInput.Combine(UnavailableFrom, UnavailableFromTime);
        var end = TimeInput.Combine(UnavailableTo, UnavailableToTime);
        var errors = new List<string>();
        if (start is null || end is null || end <= start) errors.Add("La période est invalide (la fin doit être postérieure au début).");
        if (string.IsNullOrWhiteSpace(UnavailableReason)) errors.Add("Le motif est obligatoire (maintenance, examen…).");
        if (errors.Count > 0)
        {
            await Dialogs.ShowErrorAsync("Indisponibilité invalide", string.Join("\n", errors.Select(e => "• " + e)));
            return;
        }
        var id = Selected.Id;
        var ok = await ExecuteAsync(async () => ReplaceRoom(await Api.PostAsync<ClassroomDto>($"api/admin/salles/{id}/indisponibilites",
            new UnavailablePeriodSaveRequest { StartsAt = start!.Value, EndsAt = end!.Value, Reason = UnavailableReason!.Trim() })),
            "Indisponibilité enregistrée.");
        if (ok) UnavailableReason = null;
    }

    [RelayCommand]
    private async Task RemoveUnavailability(UnavailablePeriodDto period)
    {
        if (Selected is null) return;
        if (!await Dialogs.ConfirmAsync("Supprimer l'indisponibilité", $"Rendre la salle de nouveau disponible du {period.StartsAt:dd/MM/yyyy HH\\:mm} au {period.EndsAt:dd/MM/yyyy HH\\:mm} ?", "Supprimer", danger: true)) return;
        var id = Selected.Id;
        await ExecuteAsync(async () => ReplaceRoom(await Api.DeleteAsync<ClassroomDto>($"api/admin/salles/{id}/indisponibilites/{period.Id}")),
            "Indisponibilité supprimée.");
    }
}
