using ITBS.Contracts;

namespace ITBS.Domain.Entities;

public class Classroom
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
    public ICollection<ClassroomUnavailablePeriod> UnavailablePeriods { get; set; } = new List<ClassroomUnavailablePeriod>();
    public ICollection<TrainingSession> Sessions { get; set; } = new List<TrainingSession>();
}

public class ClassroomUnavailablePeriod
{
    public int Id { get; set; }
    public int ClassroomId { get; set; }
    public Classroom Classroom { get; set; } = null!;
    public DateTime StartsAt { get; set; }
    public DateTime EndsAt { get; set; }
    public string Reason { get; set; } = "";
}

public class TrainingRequest
{
    public int Id { get; set; }
    public int TeacherId { get; set; }
    public Teacher Teacher { get; set; } = null!;
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public DateTime RequestedStart { get; set; }
    public int DurationMinutes { get; set; }
    public int ParticipantCount { get; set; }
    public bool NeedsProjector { get; set; }
    public bool NeedsComputers { get; set; }
    public bool NeedsInternet { get; set; }
    public ClassroomType? PreferredRoomType { get; set; }
    public string? OtherNeeds { get; set; }
    public TrainingRequestStatus Status { get; set; } = TrainingRequestStatus.EnAttente;
    /// <summary>Motif de refus ou commentaire de l'administration.</summary>
    public string? AdminComment { get; set; }
    public bool CancellationRequested { get; set; }
    public string? CancellationReason { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public DateTime? ProcessedAtUtc { get; set; }
    public byte[]? RowVersion { get; set; }

    public ICollection<TrainingRequestGroup> Groups { get; set; } = new List<TrainingRequestGroup>();
    public ICollection<ProposedTimeSlot> Slots { get; set; } = new List<ProposedTimeSlot>();
    public TrainingSession? Session { get; set; }

    public DateTime RequestedEnd => RequestedStart.AddMinutes(DurationMinutes);
}

/// <summary>Groupe ciblé par une demande (et donc par la séance qui en découle).</summary>
public class TrainingRequestGroup
{
    public int TrainingRequestId { get; set; }
    public TrainingRequest TrainingRequest { get; set; } = null!;
    public int GroupId { get; set; }
    public AcademicGroup Group { get; set; } = null!;
}

public class ProposedTimeSlot
{
    public int Id { get; set; }
    public int TrainingRequestId { get; set; }
    public TrainingRequest TrainingRequest { get; set; } = null!;
    public DateTime StartsAt { get; set; }
    public DateTime EndsAt { get; set; }
    public SlotOrigin Origin { get; set; }
    public SlotStatus Status { get; set; } = SlotStatus.Propose;
    public int? ClassroomId { get; set; }
    public Classroom? Classroom { get; set; }
    public string? Comment { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

/// <summary>
/// Séance planifiée. Le calendrier des étudiants n'est pas dupliqué : il est calculé
/// à partir des séances des groupes ciblés (via la demande d'origine).
/// </summary>
public class TrainingSession
{
    public int Id { get; set; }
    public int TrainingRequestId { get; set; }
    public TrainingRequest TrainingRequest { get; set; } = null!;
    public int ClassroomId { get; set; }
    public Classroom Classroom { get; set; } = null!;
    public int TeacherId { get; set; }
    public Teacher Teacher { get; set; } = null!;
    public DateTime StartsAt { get; set; }
    public DateTime EndsAt { get; set; }
    public TrainingSessionStatus Status { get; set; } = TrainingSessionStatus.Planifiee;
    public string? CancelReason { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public byte[]? RowVersion { get; set; }
}
