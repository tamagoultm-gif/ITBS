using FluentValidation;
using ITBS.Application.Abstractions;
using ITBS.Application.Validators;
using ITBS.Contracts;
using ITBS.Domain.Entities;
using ITBS.Domain.Rules;
using Microsoft.EntityFrameworkCore;

namespace ITBS.Application.Services;

/// <summary>Tableaux de bord étudiant et enseignant.</summary>
public class DashboardService
{
    private readonly IAppDbContext _db;
    private readonly IClock _clock;
    private readonly ApplicationService _applications;
    private readonly CalendarService _calendar;
    private readonly NotificationQueryService _notifications;
    private readonly ReferenceDataService _reference;
    private readonly TrainingService _training;

    public DashboardService(IAppDbContext db, IClock clock, ApplicationService applications, CalendarService calendar,
        NotificationQueryService notifications, ReferenceDataService reference, TrainingService training)
    {
        _db = db; _clock = clock; _applications = applications; _calendar = calendar;
        _notifications = notifications; _reference = reference; _training = training;
    }

    public async Task<StudentDashboardDto> GetStudentAsync(int userId, CancellationToken ct = default)
    {
        var student = await _applications.GetStudentAsync(userId, ct);
        var now = _clock.LocalNow;
        var notifications = await _notifications.ListAsync(userId, false, 6, ct);
        var current = await _applications.GetCurrentAsync(userId, ct);
        var all = await _applications.GetMyApplicationsAsync(userId, ct);
        return new StudentDashboardDto
        {
            FirstName = student.FirstName,
            LastName = student.LastName,
            ActivePeriod = await _reference.GetCurrentPeriodAsync(ct),
            Application = current,
            PreviousApplications = all.Where(a => current is null || a.Id != current.Id).ToList(),
            UpcomingSessions = (await _calendar.GetEventsAsync(userId, UserRole.Student, now, now.AddDays(60), includeCancelled: false, ct)).Take(8).ToList(),
            RecentNotifications = notifications.Items,
            UnreadNotifications = notifications.UnreadCount
        };
    }

    public async Task<TeacherDashboardDto> GetTeacherAsync(int userId, CancellationToken ct = default)
    {
        var teacher = await _db.Teachers.AsNoTracking().FirstOrDefaultAsync(t => t.UserId == userId, ct)
                      ?? throw new ForbiddenException("Cet espace est réservé aux enseignants.");
        var counts = await _db.TrainingRequests.Where(r => r.TeacherId == teacher.Id)
            .GroupBy(r => r.Status).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        int C(TrainingRequestStatus s) => counts.FirstOrDefault(c => c.Key == s)?.Count ?? 0;
        var now = _clock.LocalNow;
        var notifications = await _notifications.ListAsync(userId, false, 6, ct);
        var requests = await _training.ListAsync(userId, UserRole.Teacher, new TrainingRequestQuery { Status = TrainingRequestStatus.CreneauPropose }, ct);
        return new TeacherDashboardDto
        {
            FirstName = teacher.FirstName,
            LastName = teacher.LastName,
            TotalRequests = counts.Sum(c => c.Count),
            Pending = C(TrainingRequestStatus.EnAttente),
            SlotProposed = C(TrainingRequestStatus.CreneauPropose),
            Scheduled = C(TrainingRequestStatus.Planifiee),
            Rejected = C(TrainingRequestStatus.Refusee),
            Cancelled = C(TrainingRequestStatus.Annulee),
            Completed = C(TrainingRequestStatus.Realisee),
            UpcomingSessions = (await _calendar.GetEventsAsync(userId, UserRole.Teacher, now, now.AddDays(60), includeCancelled: false, ct)).Take(8).ToList(),
            ActionRequired = requests,
            RecentNotifications = notifications.Items,
            UnreadNotifications = notifications.UnreadCount
        };
    }
}

/// <summary>Gestion des comptes du personnel par le super-administrateur.</summary>
public class UserAdminService
{
    private readonly IAppDbContext _db;
    private readonly IPasswordHasher _hasher;
    private readonly IClock _clock;
    private readonly AuditService _audit;
    private readonly NotificationService _notifications;

    public UserAdminService(IAppDbContext db, IPasswordHasher hasher, IClock clock, AuditService audit, NotificationService notifications)
    {
        _db = db; _hasher = hasher; _clock = clock; _audit = audit; _notifications = notifications;
    }

    public async Task<List<UserListItemDto>> ListAsync(UserQuery query, CancellationToken ct = default)
    {
        var q = _db.Users.AsNoTracking().AsQueryable();
        if (query.Role is { } role) q = q.Where(u => u.Role == role);
        if (query.IsActive is { } active) q = q.Where(u => u.IsActive == active);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var t = query.Search.Trim().ToLower();
            q = q.Where(u => (u.Email != null && u.Email.Contains(t))
                             || (u.Student != null && (u.Student.Cin.Contains(t) || u.Student.LastName.ToLower().Contains(t) || u.Student.FirstName.ToLower().Contains(t)))
                             || (u.Teacher != null && (u.Teacher.LastName.ToLower().Contains(t) || u.Teacher.FirstName.ToLower().Contains(t) || u.Teacher.Matricule.ToLower().Contains(t)))
                             || (u.Administrator != null && (u.Administrator.LastName.ToLower().Contains(t) || u.Administrator.FirstName.ToLower().Contains(t))));
        }
        return await q.OrderBy(u => u.Role).ThenBy(u => u.Email)
            .Select(u => new UserListItemDto
            {
                Id = u.Id, Role = u.Role, Email = u.Email, Phone = u.Phone, IsActive = u.IsActive, IsVerified = u.IsVerified,
                CreatedAtUtc = u.CreatedAtUtc, LastLoginAtUtc = u.LastLoginAtUtc,
                FirstName = u.Student != null ? u.Student.FirstName : u.Teacher != null ? u.Teacher.FirstName : u.Administrator != null ? u.Administrator.FirstName : "",
                LastName = u.Student != null ? u.Student.LastName : u.Teacher != null ? u.Teacher.LastName : u.Administrator != null ? u.Administrator.LastName : "",
                Department = u.Teacher != null ? u.Teacher.Department : null,
                Matricule = u.Teacher != null ? u.Teacher.Matricule : u.Student != null ? u.Student.RegistrationNumber : null,
                Position = u.Administrator != null ? u.Administrator.Position : null,
                Cin = u.Student != null ? u.Student.Cin : null
            }).ToListAsync(ct);
    }

    public async Task<UserListItemDto> CreateAsync(StaffUserSaveRequest request, CancellationToken ct = default)
    {
        await new StaffUserSaveValidator().ValidateAndThrowAsync(request, ct);
        if (string.IsNullOrEmpty(request.Password))
            throw new BusinessRuleException("MOT_DE_PASSE_REQUIS", "Le mot de passe initial est obligatoire.");
        var email = request.Email.Trim().ToLowerInvariant();
        if (await _db.Users.AnyAsync(u => u.Email == email, ct))
            throw new BusinessRuleException("EMAIL_EXISTANT", "Cette adresse e-mail est déjà utilisée.");
        var user = new User
        {
            Email = email, Phone = string.IsNullOrWhiteSpace(request.Phone) ? null : Rules.NormalizePhone(request.Phone),
            PasswordHash = _hasher.Hash(request.Password), Role = request.Role, IsActive = request.IsActive, IsVerified = true,
            CreatedAtUtc = _clock.UtcNow
        };
        ApplyProfile(user, request);
        if (user.Teacher is not null) await EnsureTeacherMatriculeAsync(user.Teacher, null, ct);
        _db.Users.Add(user);
        await _db.SaveChangesAsync(ct);
        _audit.Log($"Création d'un compte {request.Role.ToLabel().ToLowerInvariant()}", "User", user.Id, email);
        _notifications.Notify(user, "Bienvenue sur ITBS",
            $"Votre compte {request.Role.ToLabel().ToLowerInvariant()} a été créé. Identifiant : {email}. Votre mot de passe initial vous sera communiqué par l'administration ; changez-le dès votre première connexion.",
            NotificationKind.Info, "Compte");
        await _db.SaveChangesAsync(ct);
        return (await ListAsync(new UserQuery(), ct)).First(u => u.Id == user.Id);
    }

    public async Task<UserListItemDto> UpdateAsync(int actorUserId, int id, StaffUserSaveRequest request, CancellationToken ct = default)
    {
        await new StaffUserSaveValidator().ValidateAndThrowAsync(request, ct);
        var user = await _db.Users.Include(u => u.Teacher).Include(u => u.Administrator).FirstOrDefaultAsync(u => u.Id == id, ct)
                   ?? throw new NotFoundException("Utilisateur introuvable.");
        if (user.Role == UserRole.Student)
            throw new BusinessRuleException("COMPTE_ETUDIANT", "Les comptes étudiants sont gérés par les étudiants eux-mêmes (activation/désactivation uniquement).");
        if (id == actorUserId && (request.Role != user.Role || !request.IsActive))
            throw new BusinessRuleException("AUTO_MODIFICATION", "Vous ne pouvez pas modifier votre propre rôle ni désactiver votre propre compte.");
        await EnsureNotLastSuperAdminAsync(user, request.Role, request.IsActive, ct);

        var email = request.Email.Trim().ToLowerInvariant();
        if (await _db.Users.AnyAsync(u => u.Email == email && u.Id != id, ct))
            throw new BusinessRuleException("EMAIL_EXISTANT", "Cette adresse e-mail est déjà utilisée.");
        var roleChanged = user.Role != request.Role;
        if (roleChanged && user.Role == UserRole.Teacher && await _db.TrainingRequests.AnyAsync(r => r.Teacher.UserId == id, ct))
            throw new BusinessRuleException("ROLE_VERROUILLE", "Cet enseignant a des demandes de formation : créez un compte distinct plutôt que de changer son rôle.");

        user.Email = email;
        user.Phone = string.IsNullOrWhiteSpace(request.Phone) ? null : Rules.NormalizePhone(request.Phone);
        if (user.IsActive != request.IsActive || roleChanged) user.SecurityStamp++;
        user.IsActive = request.IsActive;
        if (!string.IsNullOrEmpty(request.Password))
        {
            user.PasswordHash = _hasher.Hash(request.Password);
            user.SecurityStamp++;
            _audit.Log("Réinitialisation du mot de passe par le super-administrateur", "User", id);
        }
        if (roleChanged)
        {
            if (user.Teacher is not null && request.Role != UserRole.Teacher) { _db.Teachers.Remove(user.Teacher); user.Teacher = null; }
            if (user.Administrator is not null && request.Role == UserRole.Teacher) { _db.Administrators.Remove(user.Administrator); user.Administrator = null; }
            user.Role = request.Role;
        }
        ApplyProfile(user, request);
        if (user.Teacher is not null) await EnsureTeacherMatriculeAsync(user.Teacher, user.Teacher.Id == 0 ? null : user.Teacher.Id, ct);
        _audit.Log("Modification d'un compte", "User", id, $"{email} ({request.Role.ToLabel()})");
        await _db.SaveChangesAsync(ct);
        return (await ListAsync(new UserQuery(), ct)).First(u => u.Id == id);
    }

    public async Task<UserListItemDto> SetActiveAsync(int actorUserId, int id, bool isActive, CancellationToken ct = default)
    {
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == id, ct) ?? throw new NotFoundException("Utilisateur introuvable.");
        if (id == actorUserId && !isActive)
            throw new BusinessRuleException("AUTO_MODIFICATION", "Vous ne pouvez pas désactiver votre propre compte.");
        await EnsureNotLastSuperAdminAsync(user, user.Role, isActive, ct);
        if (user.IsActive != isActive)
        {
            user.IsActive = isActive;
            user.SecurityStamp++; // déconnecte immédiatement le compte désactivé
            _audit.Log(isActive ? "Compte activé" : "Compte désactivé", "User", id, user.Email);
            await _db.SaveChangesAsync(ct);
        }
        return (await ListAsync(new UserQuery(), ct)).First(u => u.Id == id);
    }

    private static void ApplyProfile(User user, StaffUserSaveRequest request)
    {
        if (request.Role == UserRole.Teacher)
        {
            user.Teacher ??= new Teacher();
            user.Teacher.FirstName = request.FirstName.Trim();
            user.Teacher.LastName = request.LastName.Trim();
            user.Teacher.Department = request.Department?.Trim();
            user.Teacher.Matricule = string.IsNullOrWhiteSpace(request.Matricule) ? user.Teacher.Matricule : request.Matricule.Trim().ToUpperInvariant();
        }
        else
        {
            user.Administrator ??= new Administrator();
            user.Administrator.FirstName = request.FirstName.Trim();
            user.Administrator.LastName = request.LastName.Trim();
            user.Administrator.Position = request.Position?.Trim();
        }
    }

    private async Task EnsureTeacherMatriculeAsync(Teacher teacher, int? teacherId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(teacher.Matricule))
        {
            var count = await _db.Teachers.CountAsync(ct);
            string candidate;
            do { candidate = $"ENS-{++count:D4}"; } while (await _db.Teachers.AnyAsync(t => t.Matricule == candidate, ct));
            teacher.Matricule = candidate;
        }
        else if (await _db.Teachers.AnyAsync(t => t.Matricule == teacher.Matricule && t.Id != (teacherId ?? 0), ct))
            throw new BusinessRuleException("MATRICULE_EXISTANT", $"Le matricule {teacher.Matricule} est déjà attribué.");
    }

    private async Task EnsureNotLastSuperAdminAsync(User user, UserRole newRole, bool newActive, CancellationToken ct)
    {
        if (user.Role != UserRole.SuperAdmin || (newRole == UserRole.SuperAdmin && newActive)) return;
        var others = await _db.Users.CountAsync(u => u.Role == UserRole.SuperAdmin && u.IsActive && u.Id != user.Id, ct);
        if (others == 0)
            throw new BusinessRuleException("DERNIER_SUPERADMIN", "Il doit rester au moins un super-administrateur actif.");
    }
}
