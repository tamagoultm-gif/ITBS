using System.Globalization;
using System.Text;
using ITBS.Application.Abstractions;
using ITBS.Contracts;
using ITBS.Domain.Entities;
using ITBS.Domain.Rules;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ITBS.Application.Services;

/// <summary>Côté administration : liste, consultation, décision, statistiques, export, attestation (BF-A2 à BF-A10).</summary>
public class AdminApplicationService
{
    private readonly IAppDbContext _db;
    private readonly IClock _clock;
    private readonly AuditService _audit;
    private readonly NotificationService _notifications;
    private readonly ApplicationService _applications;
    private readonly SettingsService _settings;
    private readonly ReferenceDataService _reference;
    private readonly ICertificateGenerator _certificates;
    private readonly AppOptions _options;

    public AdminApplicationService(IAppDbContext db, IClock clock, AuditService audit, NotificationService notifications,
        ApplicationService applications, SettingsService settings, ReferenceDataService reference,
        ICertificateGenerator certificates, IOptions<AppOptions> options)
    {
        _db = db; _clock = clock; _audit = audit; _notifications = notifications; _applications = applications;
        _settings = settings; _reference = reference; _certificates = certificates; _options = options.Value;
    }

    public async Task<PagedResult<ApplicationListItemDto>> ListAsync(ApplicationQuery query, CancellationToken ct = default)
    {
        var q = _db.Applications.AsNoTracking().AsQueryable();
        if (!query.IncludeDrafts && query.Status != ApplicationStatus.Brouillon)
            q = q.Where(a => a.Status != ApplicationStatus.Brouillon);
        if (query.Status is { } status) q = q.Where(a => a.Status == status);
        if (query.ProgramId is { } pid) q = q.Where(a => a.ProgramId == pid);
        if (query.LevelId is { } lid) q = q.Where(a => a.LevelId == lid);
        if (query.PeriodId is { } per) q = q.Where(a => a.PeriodId == per);
        if (query.SubmittedFrom is { } from) q = q.Where(a => a.SubmittedAtUtc >= from.Date);
        if (query.SubmittedTo is { } to) q = q.Where(a => a.SubmittedAtUtc < to.Date.AddDays(1));
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLower();
            q = q.Where(a => a.Student.Cin.Contains(term)
                             || a.Student.FirstName.ToLower().Contains(term)
                             || a.Student.LastName.ToLower().Contains(term)
                             || (a.Student.FirstName + " " + a.Student.LastName).ToLower().Contains(term)
                             || (a.RegistrationNumber != null && a.RegistrationNumber.ToLower().Contains(term)));
        }

        var total = await q.CountAsync(ct);
        var pageSize = Math.Clamp(query.PageSize, 5, 200);
        var page = Math.Max(1, query.Page);
        var items = await q
            .OrderBy(a => a.Status == ApplicationStatus.Soumis ? 0 : a.Status == ApplicationStatus.EnVerification ? 1 : 2)
            .ThenByDescending(a => a.SubmittedAtUtc ?? a.UpdatedAtUtc)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(a => new ApplicationListItemDto
            {
                Id = a.Id,
                StudentName = a.Student.FirstName + " " + a.Student.LastName,
                Cin = a.Student.Cin,
                ProgramCode = a.Program != null ? a.Program.Code : null,
                ProgramName = a.Program != null ? a.Program.Name : null,
                LevelCode = a.Level != null ? a.Level.Code : null,
                Type = a.Type,
                Status = a.Status,
                SubmittedAtUtc = a.SubmittedAtUtc,
                UpdatedAtUtc = a.UpdatedAtUtc,
                DocumentsTotal = a.Program != null
                    ? a.Program.Requirements.Count(r => r.AppliesTo == null || r.AppliesTo == a.Type) : 0,
                DocumentsAccepted = a.Documents.Count(d => d.IsCurrent && d.Status == DocumentStatus.Accepte),
                DocumentsRejected = a.Documents.Count(d => d.IsCurrent && d.Status == DocumentStatus.Refuse),
                DocumentsPending = a.Documents.Count(d => d.IsCurrent && d.Status == DocumentStatus.Envoye),
                RegistrationNumber = a.RegistrationNumber
            }).ToListAsync(ct);
        return new PagedResult<ApplicationListItemDto> { Items = items, TotalCount = total, Page = page, PageSize = pageSize };
    }

    /// <summary>Ouverture d'un dossier par l'administration : « Soumis » → « En vérification ».</summary>
    public async Task<ApplicationDto> OpenAsync(int applicationId, CancellationToken ct = default)
    {
        var app = await _applications.FullQuery().FirstOrDefaultAsync(a => a.Id == applicationId, ct)
                  ?? throw new NotFoundException("Dossier introuvable.");
        if (app.Status == ApplicationStatus.Soumis)
        {
            app.Status = ApplicationStatus.EnVerification;
            app.ReviewStartedAtUtc ??= _clock.UtcNow;
            app.UpdatedAtUtc = _clock.UtcNow;
            _audit.Log("Dossier ouvert – en vérification", "Application", app.Id);
            await _db.SaveChangesAsync(ct);
        }
        var dto = await _applications.ToDtoAsync(app, ct);
        dto.CanEdit = dto.CanSubmit = dto.CanUploadDocuments = false;
        return dto;
    }

    public async Task<List<string>> GetApprovalBlockersAsync(int applicationId, CancellationToken ct = default)
    {
        var app = await _applications.FullQuery().AsNoTracking().FirstOrDefaultAsync(a => a.Id == applicationId, ct)
                  ?? throw new NotFoundException("Dossier introuvable.");
        if (app.Program is null) return new List<string> { "Aucune filière choisie" };
        return ApplicationRules.ApprovalBlockers(app.Program.Requirements, app.Documents, app.Type).ToList();
    }

    public async Task<ApplicationDto> DecideAsync(int adminUserId, int applicationId, DecisionRequest request, CancellationToken ct = default)
    {
        var app = await _applications.FullQuery().FirstOrDefaultAsync(a => a.Id == applicationId, ct)
                  ?? throw new NotFoundException("Dossier introuvable.");
        var comment = request.Comment?.Trim();
        var now = _clock.UtcNow;
        var user = app.Student.User;

        switch (request.Action)
        {
            case DecisionAction.Validation:
            {
                if (app.Status == ApplicationStatus.Soumis) app.Status = ApplicationStatus.EnVerification;
                ApplicationRules.EnsureTransition(app.Status, ApplicationStatus.Valide);
                var blockers = ApplicationRules.ApprovalBlockers(app.Program!.Requirements, app.Documents, app.Type);
                if (blockers.Count > 0)
                    throw new BusinessRuleException("PIECES_NON_ACCEPTEES",
                        "Le dossier ne peut être validé que lorsque toutes les pièces exigées sont acceptées. À traiter : " + string.Join(" ; ", blockers) + ".");

                app.Group = await ResolveGroupAsync(app, request.GroupId, ct);
                app.GroupId = app.Group.Id;
                if (string.IsNullOrEmpty(app.Student.RegistrationNumber))
                    app.Student.RegistrationNumber = await NextRegistrationNumberAsync(ct);
                app.RegistrationNumber = app.Student.RegistrationNumber;
                app.CertificateCode ??= ApplicationService.NewCertificateCode();
                app.Status = ApplicationStatus.Valide;
                _notifications.Notify(user, "Inscription validée",
                    $"Félicitations ! Votre inscription en {app.Program.Name} ({app.Level?.Name}) est validée.\n" +
                    $"Matricule : {app.RegistrationNumber} – Groupe : {app.Group.Name}.\nVotre attestation d'inscription est disponible dans votre espace." +
                    (string.IsNullOrWhiteSpace(comment) ? "" : $"\nCommentaire : {comment}"),
                    NotificationKind.Success, "Inscription", "Application", app.Id);
                break;
            }
            case DecisionAction.Rejet:
                if (string.IsNullOrWhiteSpace(comment) || comment.Length < 10)
                    throw new BusinessRuleException("COMMENTAIRE_OBLIGATOIRE", "Un commentaire d'au moins 10 caractères est obligatoire pour rejeter un dossier.");
                ApplicationRules.EnsureTransition(app.Status == ApplicationStatus.Soumis ? ApplicationStatus.EnVerification : app.Status, ApplicationStatus.Rejete);
                app.Status = ApplicationStatus.Rejete;
                _notifications.Notify(user, "Dossier rejeté",
                    $"Votre dossier d'inscription a été rejeté.\nMotif : {comment}", NotificationKind.Error, "Inscription", "Application", app.Id);
                break;
            case DecisionAction.DemandeComplement:
                if (string.IsNullOrWhiteSpace(comment) || comment.Length < 5)
                    throw new BusinessRuleException("COMMENTAIRE_OBLIGATOIRE", "Précisez les compléments attendus (5 caractères minimum).");
                if (app.Status == ApplicationStatus.Soumis) app.Status = ApplicationStatus.EnVerification;
                if (app.Status != ApplicationStatus.ComplementDemande)
                    ApplicationRules.EnsureTransition(app.Status, ApplicationStatus.ComplementDemande);
                app.Status = ApplicationStatus.ComplementDemande;
                _notifications.Notify(user, "Complément demandé",
                    $"L'administration demande un complément à votre dossier :\n{comment}", NotificationKind.Warning, "Inscription", "Application", app.Id);
                break;
            default:
                throw new BusinessRuleException("ACTION_INCONNUE", "Décision inconnue.");
        }

        app.ReviewStartedAtUtc ??= now;
        if (app.Status is ApplicationStatus.Valide or ApplicationStatus.Rejete) app.DecisionAtUtc = now;
        app.UpdatedAtUtc = now;
        app.Decisions.Add(new ApplicationDecision { AdminUserId = adminUserId, Action = request.Action, Comment = comment, CreatedAtUtc = now });
        _audit.Log($"Décision : {request.Action.ToLabel()}", "Application", app.Id,
            request.Action == DecisionAction.Validation ? $"Matricule {app.RegistrationNumber}, groupe {app.Group?.Name}" : comment);
        await _db.SaveChangesAsync(ct);
        return await OpenAsync(app.Id, ct);
    }

    private async Task<AcademicGroup> ResolveGroupAsync(RegistrationApplication app, int? groupId, CancellationToken ct)
    {
        if (groupId is not null)
        {
            var g = await _db.Groups.FirstOrDefaultAsync(x => x.Id == groupId, ct) ?? throw new BusinessRuleException("GROUPE_INVALIDE", "Groupe introuvable.");
            if (g.ProgramId != app.ProgramId || g.LevelId != app.LevelId)
                throw new BusinessRuleException("GROUPE_INCOMPATIBLE", "Le groupe choisi ne correspond pas à la filière et au niveau du dossier.");
            return g;
        }
        // Affectation automatique : groupe actif le moins rempli de la filière/niveau/année.
        var candidates = await _db.Groups.Where(g => g.IsActive && g.ProgramId == app.ProgramId && g.LevelId == app.LevelId && g.AcademicYear == app.Period.AcademicYear)
            .Select(g => new { Group = g, Count = g.Applications.Count(a => a.Status == ApplicationStatus.Valide) })
            .ToListAsync(ct);
        var best = candidates.Where(c => c.Count < c.Group.Capacity).OrderBy(c => c.Count).FirstOrDefault()
                   ?? throw new BusinessRuleException("AUCUN_GROUPE",
                       $"Aucun groupe disponible pour {app.Program?.Code} {app.Level?.Code} ({app.Period.AcademicYear}). Créez un groupe dans le paramétrage.");
        return best.Group;
    }

    /// <summary>Matricule unique : PREFIXE-ANNÉE-00001 (BF-A6). Compteur protégé par jeton de concurrence.</summary>
    private async Task<string> NextRegistrationNumberAsync(CancellationToken ct)
    {
        var settings = await _settings.GetAsync(ct);
        var year = _clock.LocalNow.Year;
        var seq = await _db.RegistrationSequences.FirstOrDefaultAsync(s => s.Year == year, ct);
        if (seq is null)
        {
            seq = new RegistrationSequence { Year = year, LastValue = 0 };
            _db.RegistrationSequences.Add(seq);
        }
        seq.LastValue++;
        return $"{settings.RegistrationNumberPrefix}-{year}-{seq.LastValue:D5}";
    }

    // ------------------------------------------------------------- Statistiques (BF-A8)

    public async Task<AdminDashboardDto> GetDashboardAsync(CancellationToken ct = default)
    {
        var period = await _reference.GetCurrentPeriodEntityAsync(ct);
        var apps = _db.Applications.AsNoTracking();
        var counts = await apps.GroupBy(a => a.Status).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        int C(ApplicationStatus s) => counts.FirstOrDefault(c => c.Key == s)?.Count ?? 0;

        var decided = await apps.Where(a => a.DecisionAtUtc != null && a.FirstSubmittedAtUtc != null)
            .Select(a => new { a.FirstSubmittedAtUtc, a.DecisionAtUtc }).ToListAsync(ct);
        var avg = decided.Count == 0 ? 0 : decided.Average(d => (d.DecisionAtUtc!.Value - d.FirstSubmittedAtUtc!.Value).TotalDays);

        var byProgram = await apps.Where(a => a.Program != null && a.Status != ApplicationStatus.Brouillon)
            .GroupBy(a => new { a.Program!.Code, a.Program.Name })
            .Select(g => new ProgramStatDto
            {
                ProgramCode = g.Key.Code,
                ProgramName = g.Key.Name,
                Total = g.Count(),
                Approved = g.Count(a => a.Status == ApplicationStatus.Valide),
                Rejected = g.Count(a => a.Status == ApplicationStatus.Rejete),
                Pending = g.Count(a => a.Status == ApplicationStatus.Soumis || a.Status == ApplicationStatus.EnVerification || a.Status == ApplicationStatus.ComplementDemande)
            }).OrderByDescending(p => p.Total).ToListAsync(ct);

        var since = _clock.UtcNow.Date.AddDays(-13);
        var submissions = await apps.Where(a => a.FirstSubmittedAtUtc != null && a.FirstSubmittedAtUtc >= since)
            .Select(a => a.FirstSubmittedAtUtc!.Value).ToListAsync(ct);
        var perDay = Enumerable.Range(0, 14).Select(i => since.AddDays(i))
            .Select(d => new DailyCountDto { Date = d, Count = submissions.Count(s => s.Date == d) }).ToList();

        var localNow = _clock.LocalNow;
        var weekStart = localNow.Date.AddDays(-(((int)localNow.DayOfWeek + 6) % 7));
        var weekEnd = weekStart.AddDays(7);

        var recent = await _db.AuditLogs.AsNoTracking()
            .Where(l => l.Action != "Connexion" && l.Action != "Pièce consultée")
            .OrderByDescending(l => l.CreatedAtUtc).Take(12)
            .Select(l => new HistoryEntryDto
            {
                Id = l.Id, Action = l.Action, Details = l.Details, EntityType = l.EntityType, EntityId = l.EntityId, CreatedAtUtc = l.CreatedAtUtc,
                UserName = l.User == null ? "Système"
                    : l.User.Student != null ? l.User.Student.FirstName + " " + l.User.Student.LastName
                    : l.User.Administrator != null ? l.User.Administrator.FirstName + " " + l.User.Administrator.LastName
                    : l.User.Teacher != null ? l.User.Teacher.FirstName + " " + l.User.Teacher.LastName
                    : "Utilisateur"
            }).ToListAsync(ct);

        return new AdminDashboardDto
        {
            TotalStudents = await _db.Students.CountAsync(ct),
            TotalApplications = counts.Where(c => c.Key != ApplicationStatus.Brouillon).Sum(c => c.Count),
            Drafts = C(ApplicationStatus.Brouillon),
            Submitted = C(ApplicationStatus.Soumis),
            UnderReview = C(ApplicationStatus.EnVerification),
            ComplementRequested = C(ApplicationStatus.ComplementDemande),
            Approved = C(ApplicationStatus.Valide),
            Rejected = C(ApplicationStatus.Rejete),
            AverageProcessingDays = Math.Round(avg, 1),
            PendingTrainingRequests = await _db.TrainingRequests.CountAsync(r => r.Status == TrainingRequestStatus.EnAttente, ct),
            ScheduledSessionsThisWeek = await _db.Sessions.CountAsync(s => s.Status == TrainingSessionStatus.Planifiee && s.StartsAt >= weekStart && s.StartsAt < weekEnd, ct),
            ActiveClassrooms = await _db.Classrooms.CountAsync(c => c.IsActive, ct),
            ActivePeriod = period?.ToDto(localNow),
            ByProgram = byProgram,
            SubmissionsLast14Days = perDay,
            RecentActivity = recent
        };
    }

    // ------------------------------------------------------------- Export (BF-A10)

    public async Task<byte[]> ExportApprovedCsvAsync(int? periodId, int? programId, CancellationToken ct = default)
    {
        var q = _db.Applications.AsNoTracking().Where(a => a.Status == ApplicationStatus.Valide);
        if (periodId is not null) q = q.Where(a => a.PeriodId == periodId);
        if (programId is not null) q = q.Where(a => a.ProgramId == programId);
        var rows = await q.Include(a => a.Student).ThenInclude(s => s.User).Include(a => a.Program).Include(a => a.Level)
            .Include(a => a.Group).Include(a => a.Period)
            .OrderBy(a => a.Program!.Code).ThenBy(a => a.Student.LastName).ThenBy(a => a.Student.FirstName)
            .ToListAsync(ct);

        var sb = new StringBuilder();
        sb.AppendLine("Matricule;Nom;Prénom;CIN;Date de naissance;Sexe;Filière;Niveau;Groupe;Type d'inscription;Année universitaire;E-mail;Téléphone;Date de validation");
        foreach (var a in rows)
        {
            sb.AppendLine(string.Join(";", new[]
            {
                a.RegistrationNumber, a.Student.LastName, a.Student.FirstName, a.Student.Cin,
                a.Student.BirthDate?.ToString("dd/MM/yyyy"), a.Student.Gender?.ToLabel(),
                a.Program?.Code, a.Level?.Code, a.Group?.Name, a.Type.ToLabel(), a.Period.AcademicYear,
                a.Student.ContactEmail ?? a.Student.User.Email, a.Student.Phone,
                a.DecisionAtUtc?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)
            }.Select(Csv)));
        }
        _audit.Log("Export de la liste des inscrits", null, null, $"{rows.Count} étudiant(s)");
        await _db.SaveChangesAsync(ct);
        var preamble = Encoding.UTF8.GetPreamble();
        return preamble.Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
    }

    private static string Csv(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        var v = value;
        // Neutralise l'injection de formules dans Excel.
        if ("=+-@".Contains(v[0])) v = "'" + v;
        return v.Contains(';') || v.Contains('"') || v.Contains('\n') ? $"\"{v.Replace("\"", "\"\"")}\"" : v;
    }

    // ------------------------------------------------------------- Attestation (BF-E12)

    public async Task<DocumentContent> GetCertificateAsync(int userId, UserRole role, int applicationId, CancellationToken ct = default)
    {
        var app = await _applications.FullQuery().AsNoTracking().FirstOrDefaultAsync(a => a.Id == applicationId, ct)
                  ?? throw new NotFoundException("Dossier introuvable.");
        var isAdmin = role is UserRole.Admin or UserRole.SuperAdmin;
        if (!isAdmin && app.Student.UserId != userId) throw new ForbiddenException("Ce dossier ne vous appartient pas.");
        if (app.Status != ApplicationStatus.Valide || app.RegistrationNumber is null || app.CertificateCode is null)
            throw new BusinessRuleException("ATTESTATION_INDISPONIBLE", "L'attestation n'est disponible qu'après la validation de l'inscription.");
        var settings = await _settings.GetAsync(ct);
        var pdf = _certificates.Generate(new CertificateModel
        {
            InstitutionName = settings.InstitutionName,
            StudentName = $"{app.Student.FirstName} {app.Student.LastName}",
            Cin = app.Student.Cin,
            BirthDate = app.Student.BirthDate,
            BirthPlace = app.Student.BirthPlace,
            RegistrationNumber = app.RegistrationNumber,
            ProgramName = app.Program?.Name ?? "",
            LevelName = app.Level?.Name ?? "",
            GroupName = app.Group?.Name,
            AcademicYear = app.Period.AcademicYear,
            ApplicationType = app.Type.ToLabel(),
            ValidatedAt = app.DecisionAtUtc ?? _clock.UtcNow,
            VerificationCode = app.CertificateCode,
            VerificationUrl = $"{_options.PublicBaseUrl.TrimEnd('/')}/api/public/attestations/{app.CertificateCode}"
        });
        _audit.Log("Attestation téléchargée", "Application", app.Id);
        await _db.SaveChangesAsync(ct);
        return new DocumentContent(pdf, "application/pdf", $"Attestation_{app.RegistrationNumber}.pdf");
    }

    /// <summary>Vérification publique d'une attestation via son QR code (données minimales).</summary>
    public async Task<CertificateVerificationDto> VerifyCertificateAsync(string code, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length > 40) return new CertificateVerificationDto { IsValid = false };
        var app = await _db.Applications.AsNoTracking().Include(a => a.Student).Include(a => a.Program).Include(a => a.Level).Include(a => a.Period)
            .FirstOrDefaultAsync(a => a.CertificateCode == code && a.Status == ApplicationStatus.Valide, ct);
        if (app is null) return new CertificateVerificationDto { IsValid = false };
        return new CertificateVerificationDto
        {
            IsValid = true,
            RegistrationNumber = app.RegistrationNumber,
            // Minimisation des données (loi 2004-63) : initiale du prénom et nom uniquement.
            StudentName = $"{app.Student.FirstName[..1]}. {app.Student.LastName}",
            Program = app.Program?.Name,
            Level = app.Level?.Name,
            AcademicYear = app.Period.AcademicYear,
            ValidatedAtUtc = app.DecisionAtUtc
        };
    }
}
