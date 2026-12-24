using System.Globalization;
using System.Net;
using ITBS.Application.Abstractions;
using ITBS.Contracts;
using ITBS.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ITBS.Application.Services;

public record EmailMessage(string To, string Subject, string HtmlBody);

/// <summary>File d'attente des e-mails : l'envoi est fait en arrière-plan pour ne pas bloquer les requêtes.</summary>
public interface IEmailQueue
{
    void Enqueue(EmailMessage message);
}

public class AuditService
{
    private readonly IAppDbContext _db;
    private readonly ICurrentUser _user;
    private readonly IClock _clock;

    public AuditService(IAppDbContext db, ICurrentUser user, IClock clock)
    {
        _db = db; _user = user; _clock = clock;
    }

    /// <summary>Ajoute une entrée au journal (enregistrée avec le prochain SaveChanges).</summary>
    public void Log(string action, string? entityType = null, int? entityId = null, string? details = null, int? userId = null)
    {
        _db.AuditLogs.Add(new AuditLog
        {
            UserId = userId ?? _user.UserId,
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            Details = details is { Length: > 1000 } ? details[..1000] : details,
            CreatedAtUtc = _clock.UtcNow
        });
    }
}

public class SettingsService
{
    private readonly IAppDbContext _db;
    private readonly IClock _clock;

    public SettingsService(IAppDbContext db, IClock clock)
    {
        _db = db; _clock = clock;
    }

    public async Task<SystemSettingsDto> GetAsync(CancellationToken ct = default)
    {
        var values = await _db.Settings.AsNoTracking().ToDictionaryAsync(s => s.Key, s => s.Value, ct);
        var dto = new SystemSettingsDto();
        string? Get(string k) => values.TryGetValue(k, out var v) ? v : null;
        var ci = CultureInfo.InvariantCulture;
        if (Get(nameof(dto.InstitutionName)) is { } n) dto.InstitutionName = n;
        if (int.TryParse(Get(nameof(dto.MinimumLeadHours)), out var lead)) dto.MinimumLeadHours = lead;
        if (int.TryParse(Get(nameof(dto.MaxUploadSizeMb)), out var max)) dto.MaxUploadSizeMb = max;
        if (int.TryParse(Get(nameof(dto.MinImageWidth)), out var w)) dto.MinImageWidth = w;
        if (int.TryParse(Get(nameof(dto.MinImageHeight)), out var h)) dto.MinImageHeight = h;
        if (double.TryParse(Get(nameof(dto.BlurThreshold)), NumberStyles.Float, ci, out var b)) dto.BlurThreshold = b;
        if (double.TryParse(Get(nameof(dto.DarknessThreshold)), NumberStyles.Float, ci, out var d)) dto.DarknessThreshold = d;
        if (int.TryParse(Get(nameof(dto.SessionStartHour)), out var sh)) dto.SessionStartHour = sh;
        if (int.TryParse(Get(nameof(dto.SessionEndHour)), out var eh)) dto.SessionEndHour = eh;
        if (Get(nameof(dto.RegistrationNumberPrefix)) is { } p) dto.RegistrationNumberPrefix = p;
        return dto;
    }

    public async Task<SystemSettingsDto> SaveAsync(SystemSettingsDto dto, CancellationToken ct = default)
    {
        await FluentValidation.DefaultValidatorExtensions.ValidateAndThrowAsync(new Validators.SystemSettingsValidator(), dto, ct);
        var ci = CultureInfo.InvariantCulture;
        var pairs = new Dictionary<string, string>
        {
            [nameof(dto.InstitutionName)] = dto.InstitutionName.Trim(),
            [nameof(dto.MinimumLeadHours)] = dto.MinimumLeadHours.ToString(ci),
            [nameof(dto.MaxUploadSizeMb)] = dto.MaxUploadSizeMb.ToString(ci),
            [nameof(dto.MinImageWidth)] = dto.MinImageWidth.ToString(ci),
            [nameof(dto.MinImageHeight)] = dto.MinImageHeight.ToString(ci),
            [nameof(dto.BlurThreshold)] = dto.BlurThreshold.ToString(ci),
            [nameof(dto.DarknessThreshold)] = dto.DarknessThreshold.ToString(ci),
            [nameof(dto.SessionStartHour)] = dto.SessionStartHour.ToString(ci),
            [nameof(dto.SessionEndHour)] = dto.SessionEndHour.ToString(ci),
            [nameof(dto.RegistrationNumberPrefix)] = dto.RegistrationNumberPrefix.Trim()
        };
        var existing = await _db.Settings.ToListAsync(ct);
        foreach (var (key, value) in pairs)
        {
            var s = existing.FirstOrDefault(e => e.Key == key);
            if (s is null) _db.Settings.Add(new SystemSetting { Key = key, Value = value, UpdatedAtUtc = _clock.UtcNow });
            else if (s.Value != value) { s.Value = value; s.UpdatedAtUtc = _clock.UtcNow; }
        }
        await _db.SaveChangesAsync(ct);
        return await GetAsync(ct);
    }
}

/// <summary>Notifications internes + e-mail (BF-E11, BF-FE2, §10).</summary>
public class NotificationService
{
    private readonly IAppDbContext _db;
    private readonly IClock _clock;
    private readonly IEmailQueue _emails;

    public NotificationService(IAppDbContext db, IClock clock, IEmailQueue emails)
    {
        _db = db; _clock = clock; _emails = emails;
    }

    /// <summary>Crée la notification (enregistrée au prochain SaveChanges) et planifie l'e-mail.</summary>
    public void Notify(User user, string title, string message, NotificationKind kind, string category,
        string? entityType = null, int? entityId = null, bool sendEmail = true)
    {
        _db.Notifications.Add(new Notification
        {
            UserId = user.Id,
            User = user,
            Title = title,
            Message = message,
            Kind = kind,
            Category = category,
            CreatedAtUtc = _clock.UtcNow,
            RelatedEntityType = entityType,
            RelatedEntityId = entityId
        });
        var email = user.Email ?? user.Student?.ContactEmail;
        if (sendEmail && !string.IsNullOrWhiteSpace(email))
            _emails.Enqueue(new EmailMessage(email!, $"ITBS – {title}", BuildEmail(title, message)));
    }

    public async Task NotifyAdminsAsync(string title, string message, NotificationKind kind, string category,
        string? entityType = null, int? entityId = null, bool sendEmail = false, CancellationToken ct = default)
    {
        var admins = await _db.Users
            .Where(u => u.IsActive && (u.Role == UserRole.Admin || u.Role == UserRole.SuperAdmin))
            .ToListAsync(ct);
        foreach (var admin in admins)
            Notify(admin, title, message, kind, category, entityType, entityId, sendEmail);
    }

    public static string BuildEmail(string title, string message)
    {
        var t = WebUtility.HtmlEncode(title);
        var m = WebUtility.HtmlEncode(message).Replace("\n", "<br/>");
        return $"""
            <div style="font-family:Segoe UI,Arial,sans-serif;background:#f4f6fb;padding:24px">
              <div style="max-width:560px;margin:auto;background:#fff;border-radius:12px;overflow:hidden;border:1px solid #e2e8f0">
                <div style="background:#0b1f4b;color:#fff;padding:18px 24px;font-size:18px;font-weight:600">ITBS – Institut de Formation</div>
                <div style="padding:24px;color:#0f172a">
                  <h2 style="margin:0 0 12px;font-size:18px">{t}</h2>
                  <p style="margin:0;line-height:1.6;color:#334155">{m}</p>
                </div>
                <div style="padding:14px 24px;color:#64748b;font-size:12px;border-top:1px solid #e2e8f0">
                  Message automatique du logiciel ITBS – Gestion des Inscriptions et des Formations. Merci de ne pas répondre.
                </div>
              </div>
            </div>
            """;
    }
}
