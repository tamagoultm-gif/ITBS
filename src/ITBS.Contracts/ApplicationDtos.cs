namespace ITBS.Contracts;

public class StudentProfileDto
{
    public string Cin { get; set; } = "";
    public string FirstName { get; set; } = "";
    public string LastName { get; set; } = "";
    public DateTime? BirthDate { get; set; }
    public string? BirthPlace { get; set; }
    public Gender? Gender { get; set; }
    public string? Nationality { get; set; } = "Tunisienne";
    // Coordonnées
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public string? Address { get; set; }
    public string? City { get; set; }
    public string? Governorate { get; set; }
    public string? PostalCode { get; set; }
    public string? EmergencyContactName { get; set; }
    public string? EmergencyContactPhone { get; set; }
    public string? RegistrationNumber { get; set; }
}

public class AcademicBackgroundDto
{
    public string? BacSection { get; set; }
    public int? BacYear { get; set; }
    public decimal? BacAverage { get; set; }
    public string? BacMention { get; set; }
    public string? BacInstitution { get; set; }
    public string? LastInstitution { get; set; }
    public string? LastLevelCompleted { get; set; }
}

public class DiplomaDto
{
    public int? Id { get; set; }
    public string Title { get; set; } = "";
    public string Institution { get; set; } = "";
    public int Year { get; set; }
    public string? Mention { get; set; }
}

public class RequiredDocumentDto
{
    public int DocumentTypeId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public bool IsMandatory { get; set; }
    public string AcceptedFormats { get; set; } = "";
    public int MaxSizeMb { get; set; }
    public DocumentStatus Status { get; set; }
    public int? DocumentId { get; set; }
    public string? FileName { get; set; }
    public string? ContentType { get; set; }
    public long? SizeBytes { get; set; }
    public DateTime? UploadedAtUtc { get; set; }
    public string? RejectionReason { get; set; }
    public DateTime? ReviewedAtUtc { get; set; }
    public int Version { get; set; }
    public string StatusLabel => Status.ToLabel();
}

public class DecisionDto
{
    public int Id { get; set; }
    public DecisionAction Action { get; set; }
    public string? Comment { get; set; }
    public string AdminName { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; }
    public string ActionLabel => Action.ToLabel();
}

public class HistoryEntryDto
{
    public long Id { get; set; }
    public string Action { get; set; } = "";
    public string? Details { get; set; }
    public string UserName { get; set; } = "";
    public string? EntityType { get; set; }
    public int? EntityId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

public class ApplicationDto
{
    public int Id { get; set; }
    public int StudentId { get; set; }
    public ApplicationType Type { get; set; }
    public ApplicationStatus Status { get; set; }
    public PeriodDto Period { get; set; } = new();
    public int? ProgramId { get; set; }
    public string? ProgramCode { get; set; }
    public string? ProgramName { get; set; }
    public int? LevelId { get; set; }
    public string? LevelCode { get; set; }
    public string? LevelName { get; set; }
    public StudentProfileDto Personal { get; set; } = new();
    public AcademicBackgroundDto Academic { get; set; } = new();
    public List<DiplomaDto> Diplomas { get; set; } = new();
    public List<RequiredDocumentDto> Documents { get; set; } = new();
    public List<DecisionDto> Decisions { get; set; } = new();
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public DateTime? SubmittedAtUtc { get; set; }
    public DateTime? DecisionAtUtc { get; set; }
    public string? RegistrationNumber { get; set; }
    public int? GroupId { get; set; }
    public string? GroupName { get; set; }
    public int CurrentStep { get; set; }
    public bool DeclarationAccepted { get; set; }
    public bool CanEdit { get; set; }
    public bool CanSubmit { get; set; }
    public bool CanUploadDocuments { get; set; }
    public bool CanDownloadCertificate { get; set; }
    /// <summary>Avancement global du dossier (0 à 100).</summary>
    public int Progress { get; set; }
    public List<string> MissingFields { get; set; } = new();
    public string StatusLabel => Status.ToLabel();
    public string TypeLabel => Type.ToLabel();
}

public class CreateApplicationRequest
{
    public ApplicationType Type { get; set; } = ApplicationType.NouvelleInscription;
    public int? ProgramId { get; set; }
    public int? LevelId { get; set; }
}

/// <summary>Mise à jour (brouillon) du formulaire en plusieurs étapes.</summary>
public class UpdateApplicationRequest
{
    public ApplicationType Type { get; set; }
    public int? ProgramId { get; set; }
    public int? LevelId { get; set; }
    public StudentProfileDto Personal { get; set; } = new();
    public AcademicBackgroundDto Academic { get; set; } = new();
    public List<DiplomaDto> Diplomas { get; set; } = new();
    public int CurrentStep { get; set; }
}

public class SubmitApplicationRequest
{
    /// <summary>Engagement sur l'exactitude des informations (BF-E8).</summary>
    public bool DeclarationAccepted { get; set; }
}

// ---- Administration ----

public class ApplicationQuery
{
    public string? Search { get; set; }
    public ApplicationStatus? Status { get; set; }
    public int? ProgramId { get; set; }
    public int? LevelId { get; set; }
    public int? PeriodId { get; set; }
    public DateTime? SubmittedFrom { get; set; }
    public DateTime? SubmittedTo { get; set; }
    public bool IncludeDrafts { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 25;
}

public class PagedResult<T>
{
    public List<T> Items { get; set; } = new();
    public int TotalCount { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
    public int TotalPages => PageSize <= 0 ? 1 : Math.Max(1, (int)Math.Ceiling(TotalCount / (double)PageSize));
}

public class ApplicationListItemDto
{
    public int Id { get; set; }
    public string StudentName { get; set; } = "";
    public string Cin { get; set; } = "";
    public string? ProgramCode { get; set; }
    public string? ProgramName { get; set; }
    public string? LevelCode { get; set; }
    public ApplicationType Type { get; set; }
    public ApplicationStatus Status { get; set; }
    public DateTime? SubmittedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public int DocumentsTotal { get; set; }
    public int DocumentsAccepted { get; set; }
    public int DocumentsRejected { get; set; }
    public int DocumentsPending { get; set; }
    public string? RegistrationNumber { get; set; }
    public string StatusLabel => Status.ToLabel();
    public string TypeLabel => Type.ToLabel();
}

public class ReviewDocumentRequest
{
    public bool Accept { get; set; }
    /// <summary>Motif obligatoire en cas de refus.</summary>
    public string? Reason { get; set; }
}

public class DecisionRequest
{
    public DecisionAction Action { get; set; }
    public string? Comment { get; set; }
    /// <summary>Groupe affecté lors de la validation (facultatif : affectation automatique sinon).</summary>
    public int? GroupId { get; set; }
}

public class ProgramStatDto
{
    public string ProgramCode { get; set; } = "";
    public string ProgramName { get; set; } = "";
    public int Total { get; set; }
    public int Approved { get; set; }
    public int Pending { get; set; }
    public int Rejected { get; set; }
}

public class DailyCountDto
{
    public DateTime Date { get; set; }
    public int Count { get; set; }
}

public class AdminDashboardDto
{
    public int TotalStudents { get; set; }
    public int TotalApplications { get; set; }
    public int Drafts { get; set; }
    public int Submitted { get; set; }
    public int UnderReview { get; set; }
    public int ComplementRequested { get; set; }
    public int Approved { get; set; }
    public int Rejected { get; set; }
    /// <summary>Délai moyen de traitement (jours) entre soumission et décision.</summary>
    public double AverageProcessingDays { get; set; }
    public int PendingTrainingRequests { get; set; }
    public int ScheduledSessionsThisWeek { get; set; }
    public int ActiveClassrooms { get; set; }
    public PeriodDto? ActivePeriod { get; set; }
    public List<ProgramStatDto> ByProgram { get; set; } = new();
    public List<DailyCountDto> SubmissionsLast14Days { get; set; } = new();
    public List<HistoryEntryDto> RecentActivity { get; set; } = new();
}

public class StudentDashboardDto
{
    public string FirstName { get; set; } = "";
    public string LastName { get; set; } = "";
    public PeriodDto? ActivePeriod { get; set; }
    public ApplicationDto? Application { get; set; }
    public List<ApplicationListItemDto> PreviousApplications { get; set; } = new();
    public List<CalendarEventDto> UpcomingSessions { get; set; } = new();
    public List<NotificationDto> RecentNotifications { get; set; } = new();
    public int UnreadNotifications { get; set; }
}

public class CertificateVerificationDto
{
    public bool IsValid { get; set; }
    public string? RegistrationNumber { get; set; }
    public string? StudentName { get; set; }
    public string? Program { get; set; }
    public string? Level { get; set; }
    public string? AcademicYear { get; set; }
    public DateTime? ValidatedAtUtc { get; set; }
}
