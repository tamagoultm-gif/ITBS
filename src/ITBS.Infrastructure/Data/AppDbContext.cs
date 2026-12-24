using ITBS.Application.Abstractions;
using ITBS.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace ITBS.Infrastructure.Data;

/// <summary>Contexte EF Core (Code First). SQL Server en production, SQLite en repli de développement.</summary>
public class AppDbContext : DbContext, IAppDbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<User> Users => Set<User>();
    public DbSet<OtpCode> OtpCodes => Set<OtpCode>();
    public DbSet<Student> Students => Set<Student>();
    public DbSet<Teacher> Teachers => Set<Teacher>();
    public DbSet<Administrator> Administrators => Set<Administrator>();
    public DbSet<AcademicProgram> Programs => Set<AcademicProgram>();
    public DbSet<AcademicLevel> Levels => Set<AcademicLevel>();
    public DbSet<ProgramLevel> ProgramLevels => Set<ProgramLevel>();
    public DbSet<AcademicGroup> Groups => Set<AcademicGroup>();
    public DbSet<RegistrationPeriod> Periods => Set<RegistrationPeriod>();
    public DbSet<DocumentType> DocumentTypes => Set<DocumentType>();
    public DbSet<ProgramDocumentRequirement> Requirements => Set<ProgramDocumentRequirement>();
    public DbSet<RegistrationApplication> Applications => Set<RegistrationApplication>();
    public DbSet<PreviousDiploma> Diplomas => Set<PreviousDiploma>();
    public DbSet<ApplicationDocument> Documents => Set<ApplicationDocument>();
    public DbSet<ApplicationDecision> Decisions => Set<ApplicationDecision>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<SystemSetting> Settings => Set<SystemSetting>();
    public DbSet<RegistrationSequence> RegistrationSequences => Set<RegistrationSequence>();
    public DbSet<Classroom> Classrooms => Set<Classroom>();
    public DbSet<ClassroomUnavailablePeriod> UnavailablePeriods => Set<ClassroomUnavailablePeriod>();
    public DbSet<TrainingRequest> TrainingRequests => Set<TrainingRequest>();
    public DbSet<TrainingRequestGroup> TrainingRequestGroups => Set<TrainingRequestGroup>();
    public DbSet<ProposedTimeSlot> TimeSlots => Set<ProposedTimeSlot>();
    public DbSet<TrainingSession> Sessions => Set<TrainingSession>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        var isSqlServer = Database.IsSqlServer();

        // ---------------------------------------------------------------- Identité
        b.Entity<User>(e =>
        {
            e.Property(x => x.Email).HasMaxLength(200);
            e.Property(x => x.Phone).HasMaxLength(20);
            e.Property(x => x.PasswordHash).HasMaxLength(100).IsRequired();
            e.HasIndex(x => x.Email).IsUnique().HasFilter(isSqlServer ? "[Email] IS NOT NULL" : "Email IS NOT NULL");
            e.HasIndex(x => x.Phone).IsUnique().HasFilter(isSqlServer ? "[Phone] IS NOT NULL" : "Phone IS NOT NULL");
            e.HasIndex(x => x.Role);
            e.HasOne(x => x.Student).WithOne(s => s.User).HasForeignKey<Student>(s => s.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Teacher).WithOne(t => t.User).HasForeignKey<Teacher>(t => t.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Administrator).WithOne(a => a.User).HasForeignKey<Administrator>(a => a.UserId).OnDelete(DeleteBehavior.Cascade);
            e.Ignore(x => x.IsStaff);
        });
        b.Entity<OtpCode>(e =>
        {
            e.Property(x => x.CodeHash).HasMaxLength(100).IsRequired();
            e.HasIndex(x => new { x.UserId, x.Purpose, x.ConsumedAtUtc });
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<Student>(e =>
        {
            e.Property(x => x.Cin).HasMaxLength(8).IsFixedLength().IsRequired();
            e.HasIndex(x => x.Cin).IsUnique();
            e.HasIndex(x => x.RegistrationNumber).IsUnique().HasFilter(isSqlServer ? "[RegistrationNumber] IS NOT NULL" : "RegistrationNumber IS NOT NULL");
            e.Property(x => x.FirstName).HasMaxLength(80).IsRequired();
            e.Property(x => x.LastName).HasMaxLength(80).IsRequired();
            e.HasIndex(x => new { x.LastName, x.FirstName });
            e.Property(x => x.BirthPlace).HasMaxLength(100);
            e.Property(x => x.Nationality).HasMaxLength(60);
            e.Property(x => x.ContactEmail).HasMaxLength(200);
            e.Property(x => x.Phone).HasMaxLength(20);
            e.Property(x => x.Address).HasMaxLength(250);
            e.Property(x => x.City).HasMaxLength(80);
            e.Property(x => x.Governorate).HasMaxLength(80);
            e.Property(x => x.PostalCode).HasMaxLength(10);
            e.Property(x => x.EmergencyContactName).HasMaxLength(120);
            e.Property(x => x.EmergencyContactPhone).HasMaxLength(20);
            e.Property(x => x.RegistrationNumber).HasMaxLength(30);
            e.Property(x => x.PhotoPath).HasMaxLength(200);
            e.Ignore(x => x.FullName);
        });
        b.Entity<Teacher>(e =>
        {
            e.Property(x => x.Matricule).HasMaxLength(30).IsRequired();
            e.HasIndex(x => x.Matricule).IsUnique();
            e.Property(x => x.FirstName).HasMaxLength(80).IsRequired();
            e.Property(x => x.LastName).HasMaxLength(80).IsRequired();
            e.Property(x => x.Department).HasMaxLength(120);
            e.Ignore(x => x.FullName);
        });
        b.Entity<Administrator>(e =>
        {
            e.Property(x => x.FirstName).HasMaxLength(80).IsRequired();
            e.Property(x => x.LastName).HasMaxLength(80).IsRequired();
            e.Property(x => x.Position).HasMaxLength(120);
            e.Ignore(x => x.FullName);
        });

        // ---------------------------------------------------------------- Inscription
        b.Entity<AcademicProgram>(e =>
        {
            e.Property(x => x.Code).HasMaxLength(20).IsRequired();
            e.HasIndex(x => x.Code).IsUnique();
            e.Property(x => x.Name).HasMaxLength(150).IsRequired();
            e.Property(x => x.Description).HasMaxLength(1000);
            e.Property(x => x.Department).HasMaxLength(120);
        });
        b.Entity<AcademicLevel>(e =>
        {
            e.Property(x => x.Code).HasMaxLength(10).IsRequired();
            e.HasIndex(x => x.Code).IsUnique();
            e.Property(x => x.Name).HasMaxLength(80).IsRequired();
        });
        b.Entity<ProgramLevel>(e =>
        {
            e.HasKey(x => new { x.ProgramId, x.LevelId });
            e.HasOne(x => x.Program).WithMany(p => p.Levels).HasForeignKey(x => x.ProgramId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Level).WithMany().HasForeignKey(x => x.LevelId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<AcademicGroup>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(60).IsRequired();
            e.Property(x => x.AcademicYear).HasMaxLength(9).IsRequired();
            e.HasIndex(x => new { x.Name, x.AcademicYear }).IsUnique();
            e.HasIndex(x => new { x.ProgramId, x.LevelId, x.AcademicYear });
            e.HasOne(x => x.Program).WithMany(p => p.Groups).HasForeignKey(x => x.ProgramId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Level).WithMany().HasForeignKey(x => x.LevelId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<RegistrationPeriod>(e =>
        {
            e.Property(x => x.AcademicYear).HasMaxLength(9).IsRequired();
            e.Property(x => x.Name).HasMaxLength(120).IsRequired();
            e.HasIndex(x => new { x.OpensAt, x.ClosesAt });
        });
        b.Entity<DocumentType>(e =>
        {
            e.Property(x => x.Code).HasMaxLength(30).IsRequired();
            e.HasIndex(x => x.Code).IsUnique();
            e.Property(x => x.Name).HasMaxLength(120).IsRequired();
            e.Property(x => x.Description).HasMaxLength(500);
            e.Property(x => x.AcceptedFormats).HasMaxLength(50).IsRequired();
            e.Ignore(x => x.AcceptedExtensions);
        });
        b.Entity<ProgramDocumentRequirement>(e =>
        {
            e.HasKey(x => new { x.ProgramId, x.DocumentTypeId });
            e.HasOne(x => x.Program).WithMany(p => p.Requirements).HasForeignKey(x => x.ProgramId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.DocumentType).WithMany().HasForeignKey(x => x.DocumentTypeId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<RegistrationApplication>(e =>
        {
            e.HasIndex(x => new { x.StudentId, x.PeriodId }).IsUnique();   // un dossier par étudiant et par période
            e.HasIndex(x => x.Status);
            e.HasIndex(x => x.SubmittedAtUtc);
            e.HasIndex(x => x.GroupId);
            e.HasIndex(x => x.CertificateCode).IsUnique().HasFilter(isSqlServer ? "[CertificateCode] IS NOT NULL" : "CertificateCode IS NOT NULL");
            e.Property(x => x.BacSection).HasMaxLength(80);
            e.Property(x => x.BacMention).HasMaxLength(40);
            e.Property(x => x.BacInstitution).HasMaxLength(150);
            e.Property(x => x.LastInstitution).HasMaxLength(150);
            e.Property(x => x.LastLevelCompleted).HasMaxLength(80);
            e.Property(x => x.BacAverage).HasPrecision(5, 2);
            e.Property(x => x.RegistrationNumber).HasMaxLength(30);
            e.Property(x => x.CertificateCode).HasMaxLength(40);
            e.HasOne(x => x.Student).WithMany(s => s.Applications).HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Period).WithMany(p => p.Applications).HasForeignKey(x => x.PeriodId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Program).WithMany().HasForeignKey(x => x.ProgramId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Level).WithMany().HasForeignKey(x => x.LevelId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Group).WithMany(g => g.Applications).HasForeignKey(x => x.GroupId).OnDelete(DeleteBehavior.Restrict);
            ConfigureRowVersion(e.Property(x => x.RowVersion), isSqlServer);
        });
        b.Entity<PreviousDiploma>(e =>
        {
            e.Property(x => x.Title).HasMaxLength(150).IsRequired();
            e.Property(x => x.Institution).HasMaxLength(150).IsRequired();
            e.Property(x => x.Mention).HasMaxLength(40);
            e.HasOne(x => x.Application).WithMany(a => a.Diplomas).HasForeignKey(x => x.ApplicationId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<ApplicationDocument>(e =>
        {
            e.Property(x => x.StorageKey).HasMaxLength(100).IsRequired();
            e.Property(x => x.OriginalFileName).HasMaxLength(160).IsRequired();
            e.Property(x => x.ContentType).HasMaxLength(60).IsRequired();
            e.Property(x => x.Format).HasMaxLength(10).IsRequired();
            e.Property(x => x.Sha256).HasMaxLength(64).IsRequired();
            e.Property(x => x.RejectionReason).HasMaxLength(500);
            // Une seule version courante par pièce et par dossier.
            e.HasIndex(x => new { x.ApplicationId, x.DocumentTypeId }).IsUnique()
                .HasFilter(isSqlServer ? "[IsCurrent] = 1" : "IsCurrent = 1");
            e.HasOne(x => x.Application).WithMany(a => a.Documents).HasForeignKey(x => x.ApplicationId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.DocumentType).WithMany().HasForeignKey(x => x.DocumentTypeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.ReviewedBy).WithMany().HasForeignKey(x => x.ReviewedByUserId).OnDelete(DeleteBehavior.NoAction);
        });
        b.Entity<ApplicationDecision>(e =>
        {
            e.Property(x => x.Comment).HasMaxLength(1000);
            e.HasOne(x => x.Application).WithMany(a => a.Decisions).HasForeignKey(x => x.ApplicationId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.AdminUser).WithMany().HasForeignKey(x => x.AdminUserId).OnDelete(DeleteBehavior.NoAction);
        });

        // ---------------------------------------------------------------- Système
        b.Entity<Notification>(e =>
        {
            e.Property(x => x.Title).HasMaxLength(150).IsRequired();
            e.Property(x => x.Message).HasMaxLength(2000).IsRequired();
            e.Property(x => x.Category).HasMaxLength(40);
            e.Property(x => x.RelatedEntityType).HasMaxLength(40);
            e.HasIndex(x => new { x.UserId, x.IsRead, x.CreatedAtUtc });
            e.HasOne(x => x.User).WithMany(u => u.Notifications).HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<AuditLog>(e =>
        {
            e.Property(x => x.Action).HasMaxLength(150).IsRequired();
            e.Property(x => x.EntityType).HasMaxLength(40);
            e.Property(x => x.Details).HasMaxLength(1000);
            e.HasIndex(x => new { x.EntityType, x.EntityId });
            e.HasIndex(x => x.CreatedAtUtc);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.SetNull);
        });
        b.Entity<SystemSetting>(e =>
        {
            e.HasKey(x => x.Key);
            e.Property(x => x.Key).HasMaxLength(60);
            e.Property(x => x.Value).HasMaxLength(500).IsRequired();
        });
        b.Entity<RegistrationSequence>(e =>
        {
            e.HasKey(x => x.Year);
            e.Property(x => x.Year).ValueGeneratedNever();
            e.Property(x => x.LastValue).IsConcurrencyToken();
        });

        // ---------------------------------------------------------------- Formations
        b.Entity<Classroom>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(60).IsRequired();
            e.HasIndex(x => x.Name).IsUnique();
            e.Property(x => x.Building).HasMaxLength(30).IsRequired();
            e.Property(x => x.OtherEquipment).HasMaxLength(300);
            e.ToTable(t => t.HasCheckConstraint("CK_Classroom_Capacity", isSqlServer ? "[Capacity] > 0" : "Capacity > 0"));
        });
        b.Entity<ClassroomUnavailablePeriod>(e =>
        {
            e.Property(x => x.Reason).HasMaxLength(200).IsRequired();
            e.HasIndex(x => new { x.ClassroomId, x.StartsAt, x.EndsAt });
            e.HasOne(x => x.Classroom).WithMany(c => c.UnavailablePeriods).HasForeignKey(x => x.ClassroomId).OnDelete(DeleteBehavior.Cascade);
            e.ToTable(t => t.HasCheckConstraint("CK_Unavailable_Range", isSqlServer ? "[EndsAt] > [StartsAt]" : "EndsAt > StartsAt"));
        });
        b.Entity<TrainingRequest>(e =>
        {
            e.Property(x => x.Title).HasMaxLength(150).IsRequired();
            e.Property(x => x.Description).HasMaxLength(2000);
            e.Property(x => x.OtherNeeds).HasMaxLength(500);
            e.Property(x => x.AdminComment).HasMaxLength(1000);
            e.Property(x => x.CancellationReason).HasMaxLength(500);
            e.HasIndex(x => new { x.Status, x.RequestedStart });
            e.HasIndex(x => x.TeacherId);
            e.HasOne(x => x.Teacher).WithMany(t => t.TrainingRequests).HasForeignKey(x => x.TeacherId).OnDelete(DeleteBehavior.Restrict);
            e.Ignore(x => x.RequestedEnd);
            ConfigureRowVersion(e.Property(x => x.RowVersion), isSqlServer);
        });
        b.Entity<TrainingRequestGroup>(e =>
        {
            e.HasKey(x => new { x.TrainingRequestId, x.GroupId });
            e.HasOne(x => x.TrainingRequest).WithMany(r => r.Groups).HasForeignKey(x => x.TrainingRequestId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Group).WithMany().HasForeignKey(x => x.GroupId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<ProposedTimeSlot>(e =>
        {
            e.Property(x => x.Comment).HasMaxLength(500);
            e.HasOne(x => x.TrainingRequest).WithMany(r => r.Slots).HasForeignKey(x => x.TrainingRequestId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Classroom).WithMany().HasForeignKey(x => x.ClassroomId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("CK_Slot_Range", isSqlServer ? "[EndsAt] > [StartsAt]" : "EndsAt > StartsAt"));
        });
        b.Entity<TrainingSession>(e =>
        {
            e.HasIndex(x => x.TrainingRequestId).IsUnique();
            // Index de recherche des chevauchements (RG1 / RG3).
            e.HasIndex(x => new { x.ClassroomId, x.Status, x.StartsAt, x.EndsAt });
            e.HasIndex(x => new { x.TeacherId, x.Status, x.StartsAt });
            e.Property(x => x.CancelReason).HasMaxLength(500);
            e.HasOne(x => x.TrainingRequest).WithOne(r => r.Session).HasForeignKey<TrainingSession>(x => x.TrainingRequestId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Classroom).WithMany(c => c.Sessions).HasForeignKey(x => x.ClassroomId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Teacher).WithMany().HasForeignKey(x => x.TeacherId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("CK_Session_Range", isSqlServer ? "[EndsAt] > [StartsAt]" : "EndsAt > StartsAt"));
            ConfigureRowVersion(e.Property(x => x.RowVersion), isSqlServer);
        });

        // Les horodatages *Utc sont relus avec DateTimeKind.Utc (sérialisation JSON avec « Z »).
        var utcConverter = new ValueConverter<DateTime, DateTime>(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
        var utcNullableConverter = new ValueConverter<DateTime?, DateTime?>(v => v, v => v.HasValue ? DateTime.SpecifyKind(v.Value, DateTimeKind.Utc) : v);
        foreach (var entity in b.Model.GetEntityTypes())
        foreach (var prop in entity.GetProperties().Where(p => p.Name.EndsWith("Utc")))
        {
            if (prop.ClrType == typeof(DateTime)) prop.SetValueConverter(utcConverter);
            else if (prop.ClrType == typeof(DateTime?)) prop.SetValueConverter(utcNullableConverter);
        }
    }

    private static void ConfigureRowVersion(Microsoft.EntityFrameworkCore.Metadata.Builders.PropertyBuilder<byte[]?> property, bool isSqlServer)
    {
        if (isSqlServer) property.IsRowVersion();
        else property.IsRequired(false);
    }
}
