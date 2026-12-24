using System.Text;
using ITBS.Application.Abstractions;
using ITBS.Contracts;
using ITBS.Domain.Entities;
using ITBS.Domain.Rules;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ITBS.Application.Services;

/// <summary>
/// Calendriers (BF-F6, BF-FE1, BF-FE3). Le calendrier d'un étudiant est calculé à la volée
/// à partir des séances des groupes où son inscription est validée : rien n'est dupliqué.
/// </summary>
public class CalendarService
{
    private readonly IAppDbContext _db;
    private readonly AppOptions _options;

    public CalendarService(IAppDbContext db, IOptions<AppOptions> options)
    {
        _db = db; _options = options.Value;
    }

    private IQueryable<TrainingSession> Sessions() => _db.Sessions.AsNoTracking()
        .Include(s => s.TrainingRequest).ThenInclude(r => r.Groups).ThenInclude(g => g.Group)
        .Include(s => s.Classroom).Include(s => s.Teacher).AsSplitQuery();

    /// <summary>Groupes de l'étudiant (RG5 : dossiers validés uniquement).</summary>
    public async Task<List<int>> GetStudentGroupIdsAsync(int userId, CancellationToken ct = default)
        => await _db.Applications.Where(a => a.Student.UserId == userId && a.Status == ApplicationStatus.Valide && a.GroupId != null)
            .Select(a => a.GroupId!.Value).Distinct().ToListAsync(ct);

    public async Task<List<CalendarEventDto>> GetEventsAsync(int userId, UserRole role, DateTime from, DateTime to,
        bool includeCancelled = true, CancellationToken ct = default)
    {
        TimeRange.EnsureValid(from, to);
        var q = Sessions().Where(s => s.StartsAt < to && from < s.EndsAt);
        if (!includeCancelled) q = q.Where(s => s.Status != TrainingSessionStatus.Annulee);
        switch (role)
        {
            case UserRole.Student:
                var groupIds = await GetStudentGroupIdsAsync(userId, ct);
                if (groupIds.Count == 0) return new List<CalendarEventDto>();
                q = q.Where(s => s.TrainingRequest.Groups.Any(g => groupIds.Contains(g.GroupId)));
                break;
            case UserRole.Teacher:
                q = q.Where(s => s.Teacher.UserId == userId);
                break;
        }
        return (await q.OrderBy(s => s.StartsAt).ToListAsync(ct)).Select(s => s.ToEvent()).ToList();
    }

    /// <summary>Export iCalendar (.ics) des formations planifiées de l'utilisateur.</summary>
    public async Task<byte[]> ExportIcsAsync(int userId, UserRole role, DateTime from, DateTime to, CancellationToken ct = default)
    {
        var events = (await GetEventsAsync(userId, role, from, to, includeCancelled: false, ct))
            .Where(e => e.Status == TrainingSessionStatus.Planifiee).ToList();
        var tz = ResolveTimeZone();
        var sb = new StringBuilder();
        sb.Append("BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//ITBS//Gestion des formations//FR\r\nCALSCALE:GREGORIAN\r\nMETHOD:PUBLISH\r\n");
        sb.Append("X-WR-CALNAME:ITBS – Formations\r\n");
        var stamp = DateTime.UtcNow.ToString("yyyyMMdd'T'HHmmss'Z'");
        foreach (var e in events)
        {
            var startUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(e.StartsAt, DateTimeKind.Unspecified), tz);
            var endUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(e.EndsAt, DateTimeKind.Unspecified), tz);
            sb.Append("BEGIN:VEVENT\r\n");
            sb.Append($"UID:itbs-session-{e.SessionId}@itbs.tn\r\n");
            sb.Append($"DTSTAMP:{stamp}\r\n");
            sb.Append($"DTSTART:{startUtc:yyyyMMdd'T'HHmmss'Z'}\r\n");
            sb.Append($"DTEND:{endUtc:yyyyMMdd'T'HHmmss'Z'}\r\n");
            sb.Append(Fold($"SUMMARY:{Escape(e.Title)}"));
            sb.Append(Fold($"LOCATION:{Escape($"Salle {e.ClassroomName} – Bloc {e.Building}")}"));
            sb.Append(Fold($"DESCRIPTION:{Escape($"Enseignant : {e.TeacherName}\nGroupes : {e.Groups}\n{e.Description}")}"));
            sb.Append("STATUS:CONFIRMED\r\nEND:VEVENT\r\n");
        }
        sb.Append("END:VCALENDAR\r\n");
        return Encoding.UTF8.GetBytes(sb.ToString());
    }

    private TimeZoneInfo ResolveTimeZone()
    {
        foreach (var id in new[] { _options.TimeZoneId, "W. Central Africa Standard Time", "Africa/Tunis" })
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch (TimeZoneNotFoundException) { }
            catch (InvalidTimeZoneException) { }
        }
        return TimeZoneInfo.Local;
    }

    private static string Escape(string? v) => (v ?? "").Replace("\\", "\\\\").Replace(";", "\\;").Replace(",", "\\,").Replace("\r", "").Replace("\n", "\\n");

    /// <summary>Repli des lignes à 75 octets (RFC 5545).</summary>
    private static string Fold(string line)
    {
        var sb = new StringBuilder();
        var bytes = 0;
        foreach (var ch in line)
        {
            var len = Encoding.UTF8.GetByteCount(ch.ToString());
            if (bytes + len > 74) { sb.Append("\r\n "); bytes = 1; }
            sb.Append(ch);
            bytes += len;
        }
        return sb.Append("\r\n").ToString();
    }
}

public class NotificationQueryService
{
    private readonly IAppDbContext _db;
    private readonly IClock _clock;

    public NotificationQueryService(IAppDbContext db, IClock clock)
    {
        _db = db; _clock = clock;
    }

    public async Task<NotificationSummaryDto> ListAsync(int userId, bool unreadOnly, int take, CancellationToken ct = default)
    {
        var q = _db.Notifications.AsNoTracking().Where(n => n.UserId == userId);
        var unread = await q.CountAsync(n => !n.IsRead, ct);
        var total = await q.CountAsync(ct);
        if (unreadOnly) q = q.Where(n => !n.IsRead);
        var items = await q.OrderByDescending(n => n.CreatedAtUtc).ThenByDescending(n => n.Id).Take(Math.Clamp(take, 1, 500)).ToListAsync(ct);
        return new NotificationSummaryDto { UnreadCount = unread, TotalCount = total, Items = items.Select(n => n.ToDto()).ToList() };
    }

    public async Task<int> UnreadCountAsync(int userId, CancellationToken ct = default)
        => await _db.Notifications.CountAsync(n => n.UserId == userId && !n.IsRead, ct);

    public async Task MarkReadAsync(int userId, int id, CancellationToken ct = default)
    {
        var n = await _db.Notifications.FirstOrDefaultAsync(x => x.Id == id && x.UserId == userId, ct)
                ?? throw new NotFoundException("Notification introuvable.");
        if (!n.IsRead) { n.IsRead = true; n.ReadAtUtc = _clock.UtcNow; await _db.SaveChangesAsync(ct); }
    }

    public async Task<int> MarkAllReadAsync(int userId, CancellationToken ct = default)
    {
        var list = await _db.Notifications.Where(n => n.UserId == userId && !n.IsRead).ToListAsync(ct);
        foreach (var n in list) { n.IsRead = true; n.ReadAtUtc = _clock.UtcNow; }
        await _db.SaveChangesAsync(ct);
        return list.Count;
    }

    public async Task DeleteAsync(int userId, int id, CancellationToken ct = default)
    {
        var n = await _db.Notifications.FirstOrDefaultAsync(x => x.Id == id && x.UserId == userId, ct)
                ?? throw new NotFoundException("Notification introuvable.");
        _db.Notifications.Remove(n);
        await _db.SaveChangesAsync(ct);
    }
}
