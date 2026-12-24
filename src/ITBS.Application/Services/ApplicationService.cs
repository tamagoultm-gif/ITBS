using System.Security.Cryptography;
using FluentValidation;
using ITBS.Application.Abstractions;
using ITBS.Application.Validators;
using ITBS.Contracts;
using ITBS.Domain.Entities;
using ITBS.Domain.Rules;
using Microsoft.EntityFrameworkCore;

namespace ITBS.Application.Services;

/// <summary>Côté étudiant : dossier d'inscription, brouillon, soumission, suivi (BF-E3 à BF-E10).</summary>
public class ApplicationService
{
    private readonly IAppDbContext _db;
    private readonly IClock _clock;
    private readonly AuditService _audit;
    private readonly NotificationService _notifications;
    private readonly ReferenceDataService _reference;

    public ApplicationService(IAppDbContext db, IClock clock, AuditService audit, NotificationService notifications, ReferenceDataService reference)
    {
        _db = db; _clock = clock; _audit = audit; _notifications = notifications; _reference = reference;
    }

    internal IQueryable<RegistrationApplication> FullQuery() => _db.Applications
        .Include(a => a.Student).ThenInclude(s => s.User)
        .Include(a => a.Period)
        .Include(a => a.Program).ThenInclude(p => p!.Requirements).ThenInclude(r => r.DocumentType)
        .Include(a => a.Level)
        .Include(a => a.Group)
        .Include(a => a.Diplomas)
        .Include(a => a.Documents)
        .Include(a => a.Decisions).ThenInclude(d => d.AdminUser).ThenInclude(u => u.Administrator)
        .AsSplitQuery();

    public async Task<Student> GetStudentAsync(int userId, CancellationToken ct)
        => await _db.Students.Include(s => s.User).FirstOrDefaultAsync(s => s.UserId == userId, ct)
           ?? throw new ForbiddenException("Cet espace est réservé aux étudiants.");

    public async Task<List<ApplicationListItemDto>> GetMyApplicationsAsync(int userId, CancellationToken ct = default)
    {
        var student = await GetStudentAsync(userId, ct);
        var list = await FullQuery().AsNoTracking().Where(a => a.StudentId == student.Id)
            .OrderByDescending(a => a.CreatedAtUtc).ToListAsync(ct);
        return list.Select(ToListItem).ToList();
    }

    /// <summary>Dossier de la période courante (ou le plus récent).</summary>
    public async Task<ApplicationDto?> GetCurrentAsync(int userId, CancellationToken ct = default)
    {
        var student = await GetStudentAsync(userId, ct);
        var current = await _reference.GetCurrentPeriodEntityAsync(ct);
        var query = FullQuery().AsNoTracking().Where(a => a.StudentId == student.Id);
        var app = current is not null
            ? await query.FirstOrDefaultAsync(a => a.PeriodId == current.Id, ct)
            : null;
        app ??= await query.OrderByDescending(a => a.CreatedAtUtc).FirstOrDefaultAsync(ct);
        return app is null ? null : await ToDtoAsync(app, ct);
    }

    public async Task<ApplicationDto> GetMineAsync(int userId, int applicationId, CancellationToken ct = default)
    {
        var app = await LoadOwnedAsync(userId, applicationId, ct, tracking: false);
        return await ToDtoAsync(app, ct);
    }

    public async Task<ApplicationDto> CreateAsync(int userId, CreateApplicationRequest request, CancellationToken ct = default)
    {
        var student = await GetStudentAsync(userId, ct);
        var period = await _reference.GetCurrentPeriodEntityAsync(ct)
                     ?? throw new BusinessRuleException("AUCUNE_PERIODE", "Aucune période d'inscription n'est programmée pour le moment.");
        if (await _db.Applications.AnyAsync(a => a.StudentId == student.Id && a.PeriodId == period.Id, ct))
            throw new BusinessRuleException("DOSSIER_EXISTANT", $"Vous avez déjà un dossier pour la période {period.Name}.");
        // Un ancien étudiant inscrit avant la mise en service du logiciel peut choisir « Réinscription » :
        // l'administration vérifie alors ses pièces comme pour tout dossier.
        await EnsureProgramLevelAsync(request.ProgramId, request.LevelId, ct);

        var now = _clock.UtcNow;
        var app = new RegistrationApplication
        {
            StudentId = student.Id,
            PeriodId = period.Id,
            Type = request.Type,
            ProgramId = request.ProgramId,
            LevelId = request.LevelId,
            Status = ApplicationStatus.Brouillon,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
            CurrentStep = 1
        };
        // Pré-remplissage à partir du dernier dossier (réinscription).
        var previous = await _db.Applications.AsNoTracking().Include(a => a.Diplomas)
            .Where(a => a.StudentId == student.Id).OrderByDescending(a => a.CreatedAtUtc).FirstOrDefaultAsync(ct);
        if (previous is not null)
        {
            app.BacSection = previous.BacSection; app.BacYear = previous.BacYear; app.BacAverage = previous.BacAverage;
            app.BacMention = previous.BacMention; app.BacInstitution = previous.BacInstitution;
            app.LastInstitution = previous.LastInstitution; app.LastLevelCompleted = previous.LastLevelCompleted;
            foreach (var d in previous.Diplomas)
                app.Diplomas.Add(new PreviousDiploma { Title = d.Title, Institution = d.Institution, Year = d.Year, Mention = d.Mention });
        }
        _db.Applications.Add(app);
        await _db.SaveChangesAsync(ct);
        _audit.Log("Création du dossier (brouillon)", "Application", app.Id, request.Type.ToLabel());
        await _db.SaveChangesAsync(ct);
        return await GetMineAsync(userId, app.Id, ct);
    }

    /// <summary>Sauvegarde du brouillon à chaque étape (BF-E7).</summary>
    public async Task<ApplicationDto> UpdateAsync(int userId, int applicationId, UpdateApplicationRequest request, CancellationToken ct = default)
    {
        await new UpdateApplicationRequestValidator().ValidateAndThrowAsync(request, ct);
        var app = await LoadOwnedAsync(userId, applicationId, ct, tracking: true);
        if (!ApplicationRules.StudentCanEdit(app.Status))
            throw new BusinessRuleException("DOSSIER_VERROUILLE", $"Le dossier est « {app.Status.ToLabel()} » : il ne peut plus être modifié.");

        if (app.Status == ApplicationStatus.Brouillon)
        {
            // Le choix de filière/niveau/type n'est modifiable qu'en brouillon (les pièces exigées en dépendent).
            await EnsureProgramLevelAsync(request.ProgramId, request.LevelId, ct);
            app.Type = request.Type;
            app.ProgramId = request.ProgramId;
            app.LevelId = request.LevelId;
        }

        var s = app.Student;
        var p = request.Personal;
        s.FirstName = string.IsNullOrWhiteSpace(p.FirstName) ? s.FirstName : p.FirstName.Trim();
        s.LastName = string.IsNullOrWhiteSpace(p.LastName) ? s.LastName : p.LastName.Trim().ToUpperInvariant();
        s.BirthDate = p.BirthDate?.Date;
        s.BirthPlace = p.BirthPlace?.Trim();
        s.Gender = p.Gender;
        s.Nationality = p.Nationality?.Trim();
        s.ContactEmail = string.IsNullOrWhiteSpace(p.Email) ? s.ContactEmail : p.Email.Trim().ToLowerInvariant();
        s.Phone = string.IsNullOrWhiteSpace(p.Phone) ? null : Rules.NormalizePhone(p.Phone);
        s.Address = p.Address?.Trim();
        s.City = p.City?.Trim();
        s.Governorate = p.Governorate?.Trim();
        s.PostalCode = p.PostalCode?.Trim();
        s.EmergencyContactName = p.EmergencyContactName?.Trim();
        s.EmergencyContactPhone = string.IsNullOrWhiteSpace(p.EmergencyContactPhone) ? null : Rules.NormalizePhone(p.EmergencyContactPhone);
        s.UpdatedAtUtc = _clock.UtcNow;

        var a = request.Academic;
        app.BacSection = a.BacSection?.Trim();
        app.BacYear = a.BacYear;
        app.BacAverage = a.BacAverage;
        app.BacMention = a.BacMention?.Trim();
        app.BacInstitution = a.BacInstitution?.Trim();
        app.LastInstitution = a.LastInstitution?.Trim();
        app.LastLevelCompleted = a.LastLevelCompleted?.Trim();

        // Diplômes : remplacement complet de la liste.
        foreach (var d in app.Diplomas.ToList()) _db.Diplomas.Remove(d);
        foreach (var d in request.Diplomas)
            app.Diplomas.Add(new PreviousDiploma { Title = d.Title.Trim(), Institution = d.Institution.Trim(), Year = d.Year, Mention = d.Mention?.Trim() });

        app.CurrentStep = Math.Clamp(request.CurrentStep, 1, 6);
        app.UpdatedAtUtc = _clock.UtcNow;
        await _db.SaveChangesAsync(ct);
        return await GetMineAsync(userId, app.Id, ct);
    }

    /// <summary>Soumission (BF-E8) ou resoumission après complément (BF-E10).</summary>
    public async Task<ApplicationDto> SubmitAsync(int userId, int applicationId, SubmitApplicationRequest request, CancellationToken ct = default)
    {
        var app = await LoadOwnedAsync(userId, applicationId, ct, tracking: true);
        if (!request.DeclarationAccepted)
            throw new BusinessRuleException("ENGAGEMENT_REQUIS", "Vous devez certifier l'exactitude des informations avant l'envoi.");
        if (app.Status is not (ApplicationStatus.Brouillon or ApplicationStatus.ComplementDemande))
            throw new BusinessRuleException("DEJA_SOUMIS", $"Le dossier est déjà « {app.Status.ToLabel()} ».");

        var now = _clock.UtcNow;
        if (app.Status == ApplicationStatus.Brouillon && !app.Period.IsOpenAt(_clock.LocalNow))
            throw new BusinessRuleException("PERIODE_CLOSE",
                $"La période d'inscription est close. Elle est ouverte du {app.Period.OpensAt:dd/MM/yyyy} au {app.Period.ClosesAt:dd/MM/yyyy}.");

        var missingFields = MissingFields(app);
        if (missingFields.Count > 0)
            throw new BusinessRuleException("FORMULAIRE_INCOMPLET", "Formulaire incomplet : " + string.Join(", ", missingFields) + ".");

        var requirements = app.Program!.Requirements;
        var missingDocs = ApplicationRules.MissingForSubmission(requirements, app.Documents, app.Type);
        if (missingDocs.Count > 0)
            throw new BusinessRuleException("PIECES_MANQUANTES",
                "Pièces à fournir ou à remplacer avant l'envoi : " + string.Join(", ", missingDocs) + ".");

        var wasComplement = app.Status == ApplicationStatus.ComplementDemande;
        ApplicationRules.EnsureTransition(app.Status, ApplicationStatus.Soumis);
        app.Status = ApplicationStatus.Soumis;
        app.DeclarationAccepted = true;
        app.SubmittedAtUtc = now;
        app.FirstSubmittedAtUtc ??= now;
        app.UpdatedAtUtc = now;

        _audit.Log(wasComplement ? "Dossier resoumis après complément" : "Dossier soumis", "Application", app.Id);
        _notifications.Notify(app.Student.User, "Dossier reçu",
            wasComplement
                ? $"Vos pièces corrigées ont bien été reçues. Votre dossier ({app.Program.Code}) est de nouveau en attente de vérification."
                : $"Votre dossier d'inscription ({app.Program.Code} – {app.Level?.Name}) a bien été reçu. Vous serez notifié à chaque étape.",
            NotificationKind.Success, "Inscription", "Application", app.Id);
        await _notifications.NotifyAdminsAsync(wasComplement ? "Dossier resoumis" : "Nouveau dossier soumis",
            $"{app.Student.FullName} ({app.Program.Code}) a {(wasComplement ? "resoumis" : "soumis")} son dossier.",
            NotificationKind.Info, "Inscription", "Application", app.Id, ct: ct);
        await _db.SaveChangesAsync(ct);
        return await GetMineAsync(userId, app.Id, ct);
    }

    public async Task<List<HistoryEntryDto>> GetHistoryAsync(int applicationId, CancellationToken ct = default)
    {
        var documentIds = await _db.Documents.Where(d => d.ApplicationId == applicationId).Select(d => d.Id).ToListAsync(ct);
        return await _db.AuditLogs.AsNoTracking()
            .Where(l => (l.EntityType == "Application" && l.EntityId == applicationId)
                        || (l.EntityType == "Document" && l.EntityId != null && documentIds.Contains(l.EntityId.Value)))
            .OrderByDescending(l => l.CreatedAtUtc)
            .Select(l => new HistoryEntryDto
            {
                Id = l.Id, Action = l.Action, Details = l.Details, EntityType = l.EntityType, EntityId = l.EntityId,
                CreatedAtUtc = l.CreatedAtUtc,
                UserName = l.User == null ? "Système"
                    : l.User.Student != null ? l.User.Student.FirstName + " " + l.User.Student.LastName
                    : l.User.Administrator != null ? l.User.Administrator.FirstName + " " + l.User.Administrator.LastName
                    : l.User.Teacher != null ? l.User.Teacher.FirstName + " " + l.User.Teacher.LastName
                    : (l.User.Email ?? "Utilisateur")
            }).ToListAsync(ct);
    }

    // ------------------------------------------------------------- helpers

    internal async Task<RegistrationApplication> LoadOwnedAsync(int userId, int applicationId, CancellationToken ct, bool tracking)
    {
        var query = FullQuery();
        if (!tracking) query = query.AsNoTracking();
        var app = await query.FirstOrDefaultAsync(a => a.Id == applicationId, ct)
                  ?? throw new NotFoundException("Dossier introuvable.");
        if (app.Student.UserId != userId) throw new ForbiddenException("Ce dossier ne vous appartient pas.");
        return app;
    }

    private async Task EnsureProgramLevelAsync(int? programId, int? levelId, CancellationToken ct)
    {
        if (programId is null) return;
        var program = await _db.Programs.Include(p => p.Levels).FirstOrDefaultAsync(p => p.Id == programId, ct)
                      ?? throw new BusinessRuleException("FILIERE_INVALIDE", "Filière inconnue.");
        if (!program.IsActive) throw new BusinessRuleException("FILIERE_FERMEE", "Cette filière n'accepte plus d'inscriptions.");
        if (levelId is not null && program.Levels.All(l => l.LevelId != levelId))
            throw new BusinessRuleException("NIVEAU_NON_PROPOSE", $"Ce niveau n'est pas proposé par la filière {program.Code}.");
    }

    internal static List<string> MissingFields(RegistrationApplication app)
    {
        var s = app.Student;
        var missing = new List<string>();
        if (app.ProgramId is null) missing.Add("filière");
        if (app.LevelId is null) missing.Add("niveau");
        if (s.BirthDate is null) missing.Add("date de naissance");
        if (string.IsNullOrWhiteSpace(s.BirthPlace)) missing.Add("lieu de naissance");
        if (s.Gender is null) missing.Add("sexe");
        if (string.IsNullOrWhiteSpace(s.Phone)) missing.Add("téléphone");
        if (string.IsNullOrWhiteSpace(s.ContactEmail)) missing.Add("e-mail de contact");
        if (string.IsNullOrWhiteSpace(s.Address)) missing.Add("adresse");
        if (string.IsNullOrWhiteSpace(s.City)) missing.Add("ville");
        if (string.IsNullOrWhiteSpace(app.BacSection)) missing.Add("section du bac");
        if (app.BacYear is null) missing.Add("année du bac");
        if (app.BacAverage is null) missing.Add("moyenne du bac");
        return missing;
    }

    internal static ApplicationListItemDto ToListItem(RegistrationApplication a)
    {
        var required = a.Program?.Requirements.Where(r => r.AppliesToType(a.Type)).ToList() ?? new();
        var current = a.Documents.Where(d => d.IsCurrent).ToList();
        return new ApplicationListItemDto
        {
            Id = a.Id, StudentName = a.Student.FullName, Cin = a.Student.Cin, ProgramCode = a.Program?.Code, ProgramName = a.Program?.Name,
            LevelCode = a.Level?.Code, Type = a.Type, Status = a.Status, SubmittedAtUtc = a.SubmittedAtUtc, UpdatedAtUtc = a.UpdatedAtUtc,
            DocumentsTotal = required.Count,
            DocumentsAccepted = current.Count(d => d.Status == DocumentStatus.Accepte),
            DocumentsRejected = current.Count(d => d.Status == DocumentStatus.Refuse),
            DocumentsPending = current.Count(d => d.Status == DocumentStatus.Envoye),
            RegistrationNumber = a.RegistrationNumber
        };
    }

    internal Task<ApplicationDto> ToDtoAsync(RegistrationApplication a, CancellationToken ct)
        => Task.FromResult(ToDto(a));

    internal ApplicationDto ToDto(RegistrationApplication a)
    {
        var s = a.Student;
        var localNow = _clock.LocalNow;
        var requirements = a.Program?.Requirements.Where(r => r.AppliesToType(a.Type) && r.DocumentType.IsActive)
            .OrderByDescending(r => r.IsMandatory).ThenBy(r => r.DocumentType.Name).ToList() ?? new();
        var current = a.Documents.Where(d => d.IsCurrent).ToList();

        var documents = requirements.Select(r =>
        {
            var doc = current.FirstOrDefault(d => d.DocumentTypeId == r.DocumentTypeId);
            return new RequiredDocumentDto
            {
                DocumentTypeId = r.DocumentTypeId, Code = r.DocumentType.Code, Name = r.DocumentType.Name,
                Description = r.DocumentType.Description, IsMandatory = r.IsMandatory,
                AcceptedFormats = r.DocumentType.AcceptedFormats, MaxSizeMb = r.DocumentType.MaxSizeMb,
                Status = doc?.Status ?? DocumentStatus.Manquante, DocumentId = doc?.Id, FileName = doc?.OriginalFileName,
                ContentType = doc?.ContentType, SizeBytes = doc?.SizeBytes, UploadedAtUtc = doc?.UploadedAtUtc,
                RejectionReason = doc?.RejectionReason, ReviewedAtUtc = doc?.ReviewedAtUtc, Version = doc?.Version ?? 0
            };
        }).ToList();

        var missingFields = MissingFields(a);
        var missingDocs = ApplicationRules.MissingForSubmission(requirements, a.Documents, a.Type);
        var editable = ApplicationRules.StudentCanEdit(a.Status);
        var periodOpen = a.Period.IsOpenAt(localNow);

        // Avancement : 6 étapes de formulaire + pièces.
        int progress;
        if (a.Status == ApplicationStatus.Valide) progress = 100;
        else if (a.Status is ApplicationStatus.Soumis or ApplicationStatus.EnVerification) progress = 85;
        else
        {
            const int totalFields = 12;
            var fieldsPart = (totalFields - Math.Min(totalFields, missingFields.Count)) / (double)totalFields;
            var mandatory = documents.Count(d => d.IsMandatory);
            var docsPart = mandatory == 0 ? 1 : documents.Count(d => d.IsMandatory && d.Status is DocumentStatus.Envoye or DocumentStatus.Accepte) / (double)mandatory;
            progress = (int)Math.Round(75 * (0.5 * fieldsPart + 0.5 * docsPart));
        }

        return new ApplicationDto
        {
            Id = a.Id, StudentId = a.StudentId, Type = a.Type, Status = a.Status,
            Period = a.Period.ToDto(localNow),
            ProgramId = a.ProgramId, ProgramCode = a.Program?.Code, ProgramName = a.Program?.Name,
            LevelId = a.LevelId, LevelCode = a.Level?.Code, LevelName = a.Level?.Name,
            Personal = new StudentProfileDto
            {
                Cin = s.Cin, FirstName = s.FirstName, LastName = s.LastName, BirthDate = s.BirthDate, BirthPlace = s.BirthPlace,
                Gender = s.Gender, Nationality = s.Nationality, Email = s.ContactEmail ?? s.User?.Email, Phone = s.Phone,
                Address = s.Address, City = s.City, Governorate = s.Governorate, PostalCode = s.PostalCode,
                EmergencyContactName = s.EmergencyContactName, EmergencyContactPhone = s.EmergencyContactPhone,
                RegistrationNumber = s.RegistrationNumber
            },
            Academic = new AcademicBackgroundDto
            {
                BacSection = a.BacSection, BacYear = a.BacYear, BacAverage = a.BacAverage, BacMention = a.BacMention,
                BacInstitution = a.BacInstitution, LastInstitution = a.LastInstitution, LastLevelCompleted = a.LastLevelCompleted
            },
            Diplomas = a.Diplomas.OrderByDescending(d => d.Year)
                .Select(d => new DiplomaDto { Id = d.Id, Title = d.Title, Institution = d.Institution, Year = d.Year, Mention = d.Mention }).ToList(),
            Documents = documents,
            Decisions = a.Decisions.OrderByDescending(d => d.CreatedAtUtc).Select(d => new DecisionDto
            {
                Id = d.Id, Action = d.Action, Comment = d.Comment, CreatedAtUtc = d.CreatedAtUtc,
                AdminName = d.AdminUser?.Administrator?.FullName ?? "Administration"
            }).ToList(),
            CreatedAtUtc = a.CreatedAtUtc, UpdatedAtUtc = a.UpdatedAtUtc, SubmittedAtUtc = a.SubmittedAtUtc, DecisionAtUtc = a.DecisionAtUtc,
            RegistrationNumber = a.RegistrationNumber, GroupId = a.GroupId, GroupName = a.Group?.Name,
            CurrentStep = a.CurrentStep, DeclarationAccepted = a.DeclarationAccepted,
            CanEdit = editable,
            CanUploadDocuments = editable,
            CanSubmit = editable && missingFields.Count == 0 && missingDocs.Count == 0
                        && (a.Status == ApplicationStatus.ComplementDemande || periodOpen),
            CanDownloadCertificate = a.Status == ApplicationStatus.Valide && a.RegistrationNumber is not null,
            Progress = progress,
            MissingFields = missingFields.Concat(missingDocs.Select(d => "pièce : " + d)).ToList()
        };
    }

    internal static string NewCertificateCode()
        => Convert.ToHexString(RandomNumberGenerator.GetBytes(10));
}
