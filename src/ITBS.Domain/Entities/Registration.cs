using ITBS.Contracts;

namespace ITBS.Domain.Entities;

/// <summary>Filière.</summary>
public class AcademicProgram
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public string? Department { get; set; }
    public bool IsActive { get; set; } = true;
    public ICollection<ProgramLevel> Levels { get; set; } = new List<ProgramLevel>();
    public ICollection<ProgramDocumentRequirement> Requirements { get; set; } = new List<ProgramDocumentRequirement>();
    public ICollection<AcademicGroup> Groups { get; set; } = new List<AcademicGroup>();
}

public class AcademicLevel
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public int Order { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>Niveaux proposés par une filière.</summary>
public class ProgramLevel
{
    public int ProgramId { get; set; }
    public AcademicProgram Program { get; set; } = null!;
    public int LevelId { get; set; }
    public AcademicLevel Level { get; set; } = null!;
}

public class AcademicGroup
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int ProgramId { get; set; }
    public AcademicProgram Program { get; set; } = null!;
    public int LevelId { get; set; }
    public AcademicLevel Level { get; set; } = null!;
    public string AcademicYear { get; set; } = "";
    public int Capacity { get; set; } = 30;
    public bool IsActive { get; set; } = true;
    /// <summary>Étudiants du groupe = dossiers validés qui y sont affectés (RG5).</summary>
    public ICollection<RegistrationApplication> Applications { get; set; } = new List<RegistrationApplication>();
}

public class RegistrationPeriod
{
    public int Id { get; set; }
    public string AcademicYear { get; set; } = "";
    public string Name { get; set; } = "";
    public DateTime OpensAt { get; set; }
    public DateTime ClosesAt { get; set; }
    public bool IsActive { get; set; } = true;
    public ICollection<RegistrationApplication> Applications { get; set; } = new List<RegistrationApplication>();

    public bool IsOpenAt(DateTime localNow) => IsActive && localNow >= OpensAt && localNow <= ClosesAt;
}

public class DocumentType
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public string AcceptedFormats { get; set; } = "pdf,jpg,png";
    public int MaxSizeMb { get; set; } = 5;
    public bool IsActive { get; set; } = true;

    public IEnumerable<string> AcceptedExtensions =>
        AcceptedFormats.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(e => e.TrimStart('.').ToLowerInvariant());
}

/// <summary>Pièce exigée par filière (BF-E6, BF-A9).</summary>
public class ProgramDocumentRequirement
{
    public int ProgramId { get; set; }
    public AcademicProgram Program { get; set; } = null!;
    public int DocumentTypeId { get; set; }
    public DocumentType DocumentType { get; set; } = null!;
    public bool IsMandatory { get; set; } = true;
    /// <summary>null : nouvelle inscription et réinscription.</summary>
    public ApplicationType? AppliesTo { get; set; }

    public bool AppliesToType(ApplicationType type) => AppliesTo is null || AppliesTo == type;
}

public class RegistrationApplication
{
    public int Id { get; set; }
    public int StudentId { get; set; }
    public Student Student { get; set; } = null!;
    public int PeriodId { get; set; }
    public RegistrationPeriod Period { get; set; } = null!;
    public int? ProgramId { get; set; }
    public AcademicProgram? Program { get; set; }
    public int? LevelId { get; set; }
    public AcademicLevel? Level { get; set; }
    public int? GroupId { get; set; }
    public AcademicGroup? Group { get; set; }
    public ApplicationType Type { get; set; }
    public ApplicationStatus Status { get; set; } = ApplicationStatus.Brouillon;

    // Parcours scolaire
    public string? BacSection { get; set; }
    public int? BacYear { get; set; }
    public decimal? BacAverage { get; set; }
    public string? BacMention { get; set; }
    public string? BacInstitution { get; set; }
    public string? LastInstitution { get; set; }
    public string? LastLevelCompleted { get; set; }

    public int CurrentStep { get; set; }
    public bool DeclarationAccepted { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public DateTime? SubmittedAtUtc { get; set; }
    /// <summary>Première soumission (pour le délai moyen de traitement).</summary>
    public DateTime? FirstSubmittedAtUtc { get; set; }
    public DateTime? ReviewStartedAtUtc { get; set; }
    public DateTime? DecisionAtUtc { get; set; }
    public string? RegistrationNumber { get; set; }
    /// <summary>Code aléatoire imprimé dans le QR code de l'attestation.</summary>
    public string? CertificateCode { get; set; }
    public byte[]? RowVersion { get; set; }

    public ICollection<PreviousDiploma> Diplomas { get; set; } = new List<PreviousDiploma>();
    public ICollection<ApplicationDocument> Documents { get; set; } = new List<ApplicationDocument>();
    public ICollection<ApplicationDecision> Decisions { get; set; } = new List<ApplicationDecision>();
}

public class PreviousDiploma
{
    public int Id { get; set; }
    public int ApplicationId { get; set; }
    public RegistrationApplication Application { get; set; } = null!;
    public string Title { get; set; } = "";
    public string Institution { get; set; } = "";
    public int Year { get; set; }
    public string? Mention { get; set; }
}

/// <summary>Pièce envoyée. Un remplacement crée une nouvelle version, l'ancienne est conservée (IsCurrent = false).</summary>
public class ApplicationDocument
{
    public int Id { get; set; }
    public int ApplicationId { get; set; }
    public RegistrationApplication Application { get; set; } = null!;
    public int DocumentTypeId { get; set; }
    public DocumentType DocumentType { get; set; } = null!;
    /// <summary>Clé de stockage privée (jamais exposée comme URL).</summary>
    public string StorageKey { get; set; } = "";
    public string OriginalFileName { get; set; } = "";
    public string ContentType { get; set; } = "";
    public string Format { get; set; } = "";
    public long SizeBytes { get; set; }
    public string Sha256 { get; set; } = "";
    public DocumentStatus Status { get; set; } = DocumentStatus.Envoye;
    public string? RejectionReason { get; set; }
    public DateTime UploadedAtUtc { get; set; }
    public DateTime? ReviewedAtUtc { get; set; }
    public int? ReviewedByUserId { get; set; }
    public User? ReviewedBy { get; set; }
    public int Version { get; set; } = 1;
    public bool IsCurrent { get; set; } = true;
}

public class ApplicationDecision
{
    public int Id { get; set; }
    public int ApplicationId { get; set; }
    public RegistrationApplication Application { get; set; } = null!;
    public int AdminUserId { get; set; }
    public User AdminUser { get; set; } = null!;
    public DecisionAction Action { get; set; }
    public string? Comment { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}
