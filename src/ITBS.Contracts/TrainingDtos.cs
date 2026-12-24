namespace ITBS.Contracts;

public class GroupRefDto
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string ProgramCode { get; set; } = "";
    public string LevelCode { get; set; } = "";
    public string Display => $"{Name} ({ProgramCode} {LevelCode})";
}

public class TimeSlotDto
{
    public int Id { get; set; }
    public DateTime StartsAt { get; set; }
    public DateTime EndsAt { get; set; }
    public SlotOrigin Origin { get; set; }
    public SlotStatus Status { get; set; }
    public int? ClassroomId { get; set; }
    public string? ClassroomName { get; set; }
    public string? Comment { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public string OriginLabel => Origin.ToLabel();
    public string StatusLabel => Status.ToLabel();
}

public class TrainingRequestDto
{
    public int Id { get; set; }
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public int TeacherId { get; set; }
    public string TeacherName { get; set; } = "";
    public string? TeacherDepartment { get; set; }
    public DateTime RequestedStart { get; set; }
    public int DurationMinutes { get; set; }
    public DateTime RequestedEnd => RequestedStart.AddMinutes(DurationMinutes);
    public int ParticipantCount { get; set; }
    public bool NeedsProjector { get; set; }
    public bool NeedsComputers { get; set; }
    public bool NeedsInternet { get; set; }
    public ClassroomType? PreferredRoomType { get; set; }
    public string? OtherNeeds { get; set; }
    public TrainingRequestStatus Status { get; set; }
    public string? AdminComment { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public DateTime? ProcessedAtUtc { get; set; }
    public List<GroupRefDto> Groups { get; set; } = new();
    public List<TimeSlotDto> Slots { get; set; } = new();
    public TrainingSessionDto? Session { get; set; }
    public bool CancellationRequested { get; set; }
    public string? CancellationReason { get; set; }
    public bool CanEdit { get; set; }
    public bool CanCancel { get; set; }
    public bool CanRespondToProposal { get; set; }
    public bool CanRequestCancellation { get; set; }
    public string StatusLabel => Status.ToLabel();
    public string GroupsDisplay => string.Join(", ", Groups.Select(g => g.Name));
    public string NeedsDisplay
    {
        get
        {
            var parts = new List<string>();
            if (NeedsProjector) parts.Add("Vidéoprojecteur");
            if (NeedsComputers) parts.Add("Ordinateurs");
            if (NeedsInternet) parts.Add("Internet");
            if (PreferredRoomType is { } t) parts.Add(t.ToLabel());
            if (!string.IsNullOrWhiteSpace(OtherNeeds)) parts.Add(OtherNeeds!);
            return parts.Count == 0 ? "Aucun besoin particulier" : string.Join(" · ", parts);
        }
    }
}

public class AlternativeSlotInput
{
    public DateTime StartsAt { get; set; }
}

public class TrainingRequestSaveRequest
{
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public DateTime RequestedStart { get; set; }
    public int DurationMinutes { get; set; } = 120;
    public int ParticipantCount { get; set; }
    public List<int> GroupIds { get; set; } = new();
    public bool NeedsProjector { get; set; }
    public bool NeedsComputers { get; set; }
    public bool NeedsInternet { get; set; }
    public ClassroomType? PreferredRoomType { get; set; }
    public string? OtherNeeds { get; set; }
    /// <summary>Un ou deux créneaux de remplacement (BF-F2).</summary>
    public List<AlternativeSlotInput> AlternativeSlots { get; set; } = new();
}

public class TrainingRequestQuery
{
    public string? Search { get; set; }
    public TrainingRequestStatus? Status { get; set; }
    public int? TeacherId { get; set; }
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
}

public class AvailableRoomsQuery
{
    public DateTime Start { get; set; }
    public DateTime End { get; set; }
    public int Capacity { get; set; }
    public bool NeedsProjector { get; set; }
    public bool NeedsComputers { get; set; }
    public bool NeedsInternet { get; set; }
    public ClassroomType? Type { get; set; }
    /// <summary>Séance à ignorer (cas d'un report de la même séance).</summary>
    public int? ExcludeSessionId { get; set; }
}

public class ConflictDto
{
    public ConflictKind Kind { get; set; }
    public string Description { get; set; } = "";
    public DateTime? StartsAt { get; set; }
    public DateTime? EndsAt { get; set; }
    public string KindLabel => Kind.ToLabel();
}

/// <summary>Analyse d'un créneau candidat : salles libres + conflits enseignant/groupes.</summary>
public class SlotAnalysisDto
{
    public int? SlotId { get; set; }
    public string Label { get; set; } = "";
    public DateTime StartsAt { get; set; }
    public DateTime EndsAt { get; set; }
    public List<ClassroomDto> AvailableRooms { get; set; } = new();
    public List<ConflictDto> Conflicts { get; set; } = new();
    public bool IsBookable => AvailableRooms.Count > 0 && Conflicts.Count == 0;
}

public class RequestAvailabilityDto
{
    public int RequestId { get; set; }
    public List<SlotAnalysisDto> Slots { get; set; } = new();
}

public class AcceptTrainingRequest
{
    public int ClassroomId { get; set; }
    /// <summary>Créneau retenu (null = créneau principal demandé).</summary>
    public int? SlotId { get; set; }
    public string? Comment { get; set; }
}

public class ProposeSlotRequest
{
    public DateTime StartsAt { get; set; }
    public DateTime EndsAt { get; set; }
    public int? ClassroomId { get; set; }
    public string? Comment { get; set; }
}

public class ReasonRequest
{
    public string Reason { get; set; } = "";
}

public class RespondProposalRequest
{
    public bool Accept { get; set; }
    public string? Comment { get; set; }
}

public class TrainingSessionDto
{
    public int Id { get; set; }
    public int RequestId { get; set; }
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public int TeacherId { get; set; }
    public string TeacherName { get; set; } = "";
    public int ClassroomId { get; set; }
    public string ClassroomName { get; set; } = "";
    public string? Building { get; set; }
    public DateTime StartsAt { get; set; }
    public DateTime EndsAt { get; set; }
    public TrainingSessionStatus Status { get; set; }
    public int ParticipantCount { get; set; }
    public List<GroupRefDto> Groups { get; set; } = new();
    public bool CancellationRequested { get; set; }
    public string? CancellationReason { get; set; }
    public string StatusLabel => Status.ToLabel();
    public string GroupsDisplay => string.Join(", ", Groups.Select(g => g.Name));
}

public class RescheduleSessionRequest
{
    public DateTime StartsAt { get; set; }
    public DateTime EndsAt { get; set; }
    public int ClassroomId { get; set; }
    public string Reason { get; set; } = "";
}

public class TeacherDashboardDto
{
    public string FirstName { get; set; } = "";
    public string LastName { get; set; } = "";
    public int TotalRequests { get; set; }
    public int Pending { get; set; }
    public int SlotProposed { get; set; }
    public int Scheduled { get; set; }
    public int Rejected { get; set; }
    public int Cancelled { get; set; }
    public int Completed { get; set; }
    public List<CalendarEventDto> UpcomingSessions { get; set; } = new();
    public List<TrainingRequestDto> ActionRequired { get; set; } = new();
    public List<NotificationDto> RecentNotifications { get; set; } = new();
    public int UnreadNotifications { get; set; }
}

// ---- Salles ----

public class UnavailablePeriodDto
{
    public int Id { get; set; }
    public int ClassroomId { get; set; }
    public DateTime StartsAt { get; set; }
    public DateTime EndsAt { get; set; }
    public string Reason { get; set; } = "";
}

public class UnavailablePeriodSaveRequest
{
    public DateTime StartsAt { get; set; }
    public DateTime EndsAt { get; set; }
    public string Reason { get; set; } = "";
}

public class ClassroomDto
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Building { get; set; } = "";
    public int Capacity { get; set; }
    public ClassroomType Type { get; set; }
    public bool HasProjector { get; set; }
    public bool HasComputers { get; set; }
    public int ComputerCount { get; set; }
    public bool HasInternet { get; set; }
    public string? OtherEquipment { get; set; }
    public bool IsActive { get; set; } = true;
    public List<UnavailablePeriodDto> UnavailablePeriods { get; set; } = new();
    public string TypeLabel => Type.ToLabel();
    public string Display => $"{Name} · Bloc {Building} · {Capacity} places";
    public string EquipmentDisplay
    {
        get
        {
            var parts = new List<string>();
            if (HasProjector) parts.Add("Vidéoprojecteur");
            if (HasComputers) parts.Add(ComputerCount > 0 ? $"{ComputerCount} PC" : "Ordinateurs");
            if (HasInternet) parts.Add("Internet");
            if (!string.IsNullOrWhiteSpace(OtherEquipment)) parts.Add(OtherEquipment!);
            return parts.Count == 0 ? "—" : string.Join(" · ", parts);
        }
    }
}

public class ClassroomSaveRequest
{
    public string Name { get; set; } = "";
    public string Building { get; set; } = "";
    public int Capacity { get; set; } = 30;
    public ClassroomType Type { get; set; } = ClassroomType.Cours;
    public bool HasProjector { get; set; }
    public bool HasComputers { get; set; }
    public int ComputerCount { get; set; }
    public bool HasInternet { get; set; }
    public string? OtherEquipment { get; set; }
    public bool IsActive { get; set; } = true;
}

public class RoomOccupancyDto
{
    public ClassroomDto Classroom { get; set; } = new();
    public List<CalendarEventDto> Events { get; set; } = new();
}

// ---- Calendrier ----

public class CalendarEventDto
{
    public int Id { get; set; }
    public int? SessionId { get; set; }
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public DateTime StartsAt { get; set; }
    public DateTime EndsAt { get; set; }
    public string? ClassroomName { get; set; }
    public string? Building { get; set; }
    public int? ClassroomId { get; set; }
    public string? TeacherName { get; set; }
    public string Groups { get; set; } = "";
    public TrainingSessionStatus Status { get; set; }
    /// <summary>« Formation » ou « Indisponibilité ».</summary>
    public string Kind { get; set; } = "Formation";
    public string TimeRange => $"{StartsAt:HH\\:mm} – {EndsAt:HH\\:mm}";
    public string StatusLabel => Status.ToLabel();
}

// ---- Notifications ----

public class NotificationDto
{
    public int Id { get; set; }
    public string Title { get; set; } = "";
    public string Message { get; set; } = "";
    public NotificationKind Kind { get; set; }
    public string Category { get; set; } = "";
    public bool IsRead { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public string? RelatedEntityType { get; set; }
    public int? RelatedEntityId { get; set; }
}

public class NotificationSummaryDto
{
    public int UnreadCount { get; set; }
    public int TotalCount { get; set; }
    public List<NotificationDto> Items { get; set; } = new();
}

// ---- Utilisateurs (super-administrateur) ----

public class UserListItemDto
{
    public int Id { get; set; }
    public UserRole Role { get; set; }
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public string FirstName { get; set; } = "";
    public string LastName { get; set; } = "";
    public string FullName => $"{FirstName} {LastName}".Trim();
    public bool IsActive { get; set; }
    public bool IsVerified { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? LastLoginAtUtc { get; set; }
    public string? Department { get; set; }
    public string? Matricule { get; set; }
    public string? Position { get; set; }
    public string? Cin { get; set; }
    public string RoleLabel => Role.ToLabel();
}

public class UserQuery
{
    public string? Search { get; set; }
    public UserRole? Role { get; set; }
    public bool? IsActive { get; set; }
}

public class StaffUserSaveRequest
{
    public UserRole Role { get; set; } = UserRole.Teacher;
    public string Email { get; set; } = "";
    public string? Phone { get; set; }
    public string FirstName { get; set; } = "";
    public string LastName { get; set; } = "";
    /// <summary>Obligatoire à la création, facultatif en modification (réinitialisation).</summary>
    public string? Password { get; set; }
    public string? Department { get; set; }
    public string? Matricule { get; set; }
    public string? Position { get; set; }
    public bool IsActive { get; set; } = true;
}

public class ActivationRequest
{
    public bool IsActive { get; set; }
}
