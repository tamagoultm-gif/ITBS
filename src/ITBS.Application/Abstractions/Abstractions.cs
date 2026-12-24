using ITBS.Contracts;
using ITBS.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace ITBS.Application.Abstractions;

/// <summary>Accès aux données exposé à la couche Application (implémenté par EF Core dans Infrastructure).</summary>
public interface IAppDbContext
{
    DbSet<User> Users { get; }
    DbSet<OtpCode> OtpCodes { get; }
    DbSet<Student> Students { get; }
    DbSet<Teacher> Teachers { get; }
    DbSet<Administrator> Administrators { get; }
    DbSet<AcademicProgram> Programs { get; }
    DbSet<AcademicLevel> Levels { get; }
    DbSet<ProgramLevel> ProgramLevels { get; }
    DbSet<AcademicGroup> Groups { get; }
    DbSet<RegistrationPeriod> Periods { get; }
    DbSet<DocumentType> DocumentTypes { get; }
    DbSet<ProgramDocumentRequirement> Requirements { get; }
    DbSet<RegistrationApplication> Applications { get; }
    DbSet<PreviousDiploma> Diplomas { get; }
    DbSet<ApplicationDocument> Documents { get; }
    DbSet<ApplicationDecision> Decisions { get; }
    DbSet<Notification> Notifications { get; }
    DbSet<AuditLog> AuditLogs { get; }
    DbSet<SystemSetting> Settings { get; }
    DbSet<RegistrationSequence> RegistrationSequences { get; }
    DbSet<Classroom> Classrooms { get; }
    DbSet<ClassroomUnavailablePeriod> UnavailablePeriods { get; }
    DbSet<TrainingRequest> TrainingRequests { get; }
    DbSet<TrainingRequestGroup> TrainingRequestGroups { get; }
    DbSet<ProposedTimeSlot> TimeSlots { get; }
    DbSet<TrainingSession> Sessions { get; }

    DatabaseFacade Database { get; }
    Microsoft.EntityFrameworkCore.ChangeTracking.ChangeTracker ChangeTracker { get; }
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}

public interface ICurrentUser
{
    int? UserId { get; }
    UserRole? Role { get; }
    bool IsAuthenticated => UserId is not null;
    bool IsAdmin => Role is UserRole.Admin or UserRole.SuperAdmin;
    int RequireUserId() => UserId ?? throw new UnauthorizedAccessException("Authentification requise.");
}

/// <summary>Horloge : UTC pour l'horodatage, heure locale de l'établissement pour la planification.</summary>
public interface IClock
{
    DateTime UtcNow { get; }
    DateTime LocalNow { get; }
}

public interface IPasswordHasher
{
    string Hash(string secret);
    bool Verify(string secret, string hash);
}

public interface ITokenService
{
    (string Token, DateTime ExpiresAtUtc) CreateToken(User user);
}

public interface IEmailSender
{
    /// <summary>True si un vrai serveur SMTP est configuré (sinon mode développement : fichiers .eml locaux).</summary>
    bool IsConfigured { get; }
    Task SendAsync(string to, string subject, string htmlBody, CancellationToken ct = default);
}

public interface ISmsSender
{
    bool IsConfigured { get; }
    Task SendAsync(string phone, string message, CancellationToken ct = default);
}

public interface IFileStorage
{
    /// <summary>Stocke le contenu (chiffré) et renvoie une clé opaque.</summary>
    Task<string> SaveAsync(byte[] content, string extension, CancellationToken ct = default);
    Task<byte[]> ReadAsync(string key, CancellationToken ct = default);
    Task DeleteAsync(string key, CancellationToken ct = default);
}

public class CertificateModel
{
    public string InstitutionName { get; set; } = "";
    public string StudentName { get; set; } = "";
    public string Cin { get; set; } = "";
    public DateTime? BirthDate { get; set; }
    public string? BirthPlace { get; set; }
    public string RegistrationNumber { get; set; } = "";
    public string ProgramName { get; set; } = "";
    public string LevelName { get; set; } = "";
    public string? GroupName { get; set; }
    public string AcademicYear { get; set; } = "";
    public string ApplicationType { get; set; } = "";
    public DateTime ValidatedAt { get; set; }
    public string VerificationCode { get; set; } = "";
    public string VerificationUrl { get; set; } = "";
}

public interface ICertificateGenerator
{
    byte[] Generate(CertificateModel model);
}

/// <summary>
/// Verrou de réservation (RG6) : sérialise les acceptations concurrentes à l'intérieur de la
/// transaction (sp_getapplock sous SQL Server, verrou de processus sous SQLite).
/// </summary>
public interface IBookingLock
{
    Task<IAsyncDisposable> AcquireAsync(CancellationToken ct = default);
}

public class AppOptions
{
    /// <summary>URL publique de l'API (utilisée dans le QR code de l'attestation).</summary>
    public string PublicBaseUrl { get; set; } = "https://localhost:7180";
    public string TimeZoneId { get; set; } = "W. Central Africa Standard Time";
    /// <summary>Si vrai et qu'aucun fournisseur n'est configuré, le code OTP est renvoyé au client (développement uniquement).</summary>
    public bool ExposeOtpInDevelopment { get; set; }
    public int OtpLifetimeMinutes { get; set; } = 10;
    public int OtpMaxAttempts { get; set; } = 5;
    public int MaxFailedLogins { get; set; } = 5;
    public int LockoutMinutes { get; set; } = 15;
}
