using FluentValidation;
using ITBS.Application.Abstractions;
using ITBS.Application.Validators;
using ITBS.Contracts;
using ITBS.Domain.Entities;
using ITBS.Domain.Rules;
using Microsoft.EntityFrameworkCore;

namespace ITBS.Application.Services;

/// <summary>Gestion des salles et de leurs périodes d'indisponibilité (BF-FA6), planning des salles (BF-FA8).</summary>
public class ClassroomService
{
    private readonly IAppDbContext _db;
    private readonly IClock _clock;
    private readonly AuditService _audit;

    public ClassroomService(IAppDbContext db, IClock clock, AuditService audit)
    {
        _db = db; _clock = clock; _audit = audit;
    }

    public async Task<List<ClassroomDto>> ListAsync(bool includeInactive, string? search, ClassroomType? type, CancellationToken ct = default)
    {
        var q = _db.Classrooms.AsNoTracking().Include(c => c.UnavailablePeriods).Where(c => includeInactive || c.IsActive);
        if (type is not null) q = q.Where(c => c.Type == type);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var t = search.Trim().ToLower();
            q = q.Where(c => c.Name.ToLower().Contains(t) || c.Building.ToLower().Contains(t));
        }
        var list = await q.OrderBy(c => c.Building).ThenBy(c => c.Name).ToListAsync(ct);
        return list.Select(c => c.ToDto(includePeriods: true)).ToList();
    }

    public async Task<ClassroomDto> GetAsync(int id, CancellationToken ct = default)
    {
        var c = await _db.Classrooms.AsNoTracking().Include(x => x.UnavailablePeriods).FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundException("Salle introuvable.");
        return c.ToDto(includePeriods: true);
    }

    public async Task<ClassroomDto> SaveAsync(int? id, ClassroomSaveRequest request, CancellationToken ct = default)
    {
        await new ClassroomSaveValidator().ValidateAndThrowAsync(request, ct);
        var name = request.Name.Trim();
        if (await _db.Classrooms.AnyAsync(c => c.Name == name && c.Id != id, ct))
            throw new BusinessRuleException("SALLE_EXISTANTE", $"Une salle nommée « {name} » existe déjà.");
        var room = id is null ? new Classroom() : await _db.Classrooms.FindAsync(new object[] { id.Value }, ct)
                   ?? throw new NotFoundException("Salle introuvable.");

        if (id is not null)
        {
            var now = _clock.LocalNow;
            var future = await _db.Sessions.Include(s => s.TrainingRequest)
                .Where(s => s.ClassroomId == id && s.Status == TrainingSessionStatus.Planifiee && s.EndsAt > now).ToListAsync(ct);
            if (!request.IsActive && future.Count > 0)
                throw new BusinessRuleException("SALLE_RESERVEE",
                    $"Impossible de désactiver la salle : {future.Count} formation(s) planifiée(s) à venir. Reportez-les d'abord.");
            var tooSmall = future.Where(s => s.TrainingRequest.ParticipantCount > request.Capacity).ToList();
            if (tooSmall.Count > 0)
                throw new BusinessRuleException("RG2_CAPACITE",
                    $"RG2 : la nouvelle capacité est insuffisante pour {tooSmall.Count} formation(s) planifiée(s) (ex. « {tooSmall[0].TrainingRequest.Title} », {tooSmall[0].TrainingRequest.ParticipantCount} participants).");
        }

        room.Name = name;
        room.Building = request.Building.Trim().ToUpperInvariant();
        room.Capacity = request.Capacity;
        room.Type = request.Type;
        room.HasProjector = request.HasProjector;
        room.HasComputers = request.HasComputers;
        room.ComputerCount = request.HasComputers ? request.ComputerCount : 0;
        room.HasInternet = request.HasInternet;
        room.OtherEquipment = string.IsNullOrWhiteSpace(request.OtherEquipment) ? null : request.OtherEquipment.Trim();
        room.IsActive = request.IsActive;
        if (id is null) _db.Classrooms.Add(room);
        _audit.Log(id is null ? "Création d'une salle" : "Modification d'une salle", "Classroom", id, name);
        await _db.SaveChangesAsync(ct);
        return await GetAsync(room.Id, ct);
    }

    /// <summary>Suppression définitive seulement si la salle n'a jamais été réservée ; sinon il faut la désactiver.</summary>
    public async Task DeleteAsync(int id, CancellationToken ct = default)
    {
        var room = await _db.Classrooms.Include(c => c.UnavailablePeriods).FirstOrDefaultAsync(c => c.Id == id, ct)
                   ?? throw new NotFoundException("Salle introuvable.");
        if (await _db.Sessions.AnyAsync(s => s.ClassroomId == id, ct) || await _db.TimeSlots.AnyAsync(s => s.ClassroomId == id, ct))
            throw new BusinessRuleException("SALLE_UTILISEE", "Cette salle a déjà été utilisée pour des formations : désactivez-la au lieu de la supprimer.");
        _db.UnavailablePeriods.RemoveRange(room.UnavailablePeriods);
        _db.Classrooms.Remove(room);
        _audit.Log("Suppression d'une salle", "Classroom", id, room.Name);
        await _db.SaveChangesAsync(ct);
    }

    public async Task<ClassroomDto> AddUnavailabilityAsync(int classroomId, UnavailablePeriodSaveRequest request, CancellationToken ct = default)
    {
        TimeRange.EnsureValid(request.StartsAt, request.EndsAt);
        if (string.IsNullOrWhiteSpace(request.Reason))
            throw new BusinessRuleException("MOTIF_OBLIGATOIRE", "Indiquez le motif de l'indisponibilité (travaux, examen, maintenance…).");
        var room = await _db.Classrooms.FirstOrDefaultAsync(c => c.Id == classroomId, ct) ?? throw new NotFoundException("Salle introuvable.");
        var clash = await _db.Sessions.Include(s => s.TrainingRequest)
            .Where(s => s.ClassroomId == classroomId && s.Status == TrainingSessionStatus.Planifiee
                        && s.StartsAt < request.EndsAt && request.StartsAt < s.EndsAt).ToListAsync(ct);
        if (clash.Count > 0)
            throw new BusinessRuleException("RG1_SALLE_OCCUPEE",
                $"La salle accueille déjà {clash.Count} formation(s) sur cette période (ex. « {clash[0].TrainingRequest.Title} » le {clash[0].StartsAt:dd/MM à HH:mm}). Reportez-la d'abord.");
        _db.UnavailablePeriods.Add(new ClassroomUnavailablePeriod
        {
            ClassroomId = classroomId, StartsAt = request.StartsAt, EndsAt = request.EndsAt, Reason = request.Reason.Trim()
        });
        _audit.Log("Indisponibilité de salle ajoutée", "Classroom", classroomId, $"{room.Name} : {request.StartsAt:dd/MM HH:mm} → {request.EndsAt:dd/MM HH:mm}");
        await _db.SaveChangesAsync(ct);
        return await GetAsync(classroomId, ct);
    }

    public async Task<ClassroomDto> RemoveUnavailabilityAsync(int classroomId, int periodId, CancellationToken ct = default)
    {
        var period = await _db.UnavailablePeriods.FirstOrDefaultAsync(u => u.Id == periodId && u.ClassroomId == classroomId, ct)
                     ?? throw new NotFoundException("Période introuvable.");
        _db.UnavailablePeriods.Remove(period);
        _audit.Log("Indisponibilité de salle supprimée", "Classroom", classroomId);
        await _db.SaveChangesAsync(ct);
        return await GetAsync(classroomId, ct);
    }

    /// <summary>Occupation de toutes les salles sur une période (planning BF-FA8).</summary>
    public async Task<List<RoomOccupancyDto>> GetOccupancyAsync(DateTime from, DateTime to, CancellationToken ct = default)
    {
        TimeRange.EnsureValid(from, to);
        var rooms = await _db.Classrooms.AsNoTracking().Where(c => c.IsActive).OrderBy(c => c.Building).ThenBy(c => c.Name).ToListAsync(ct);
        var sessions = await _db.Sessions.AsNoTracking()
            .Include(s => s.TrainingRequest).ThenInclude(r => r.Groups).ThenInclude(g => g.Group)
            .Include(s => s.Teacher).Include(s => s.Classroom)
            .Where(s => s.Status != TrainingSessionStatus.Annulee && s.StartsAt < to && from < s.EndsAt).ToListAsync(ct);
        var unavailable = await _db.UnavailablePeriods.AsNoTracking().Where(u => u.StartsAt < to && from < u.EndsAt).ToListAsync(ct);
        return rooms.Select(r => new RoomOccupancyDto
        {
            Classroom = r.ToDto(),
            Events = sessions.Where(s => s.ClassroomId == r.Id).Select(s => s.ToEvent())
                .Concat(unavailable.Where(u => u.ClassroomId == r.Id).Select(u => new CalendarEventDto
                {
                    Id = -u.Id, Title = "Indisponible", Description = u.Reason, StartsAt = u.StartsAt, EndsAt = u.EndsAt,
                    ClassroomId = r.Id, ClassroomName = r.Name, Building = r.Building, Kind = "Indisponibilité"
                }))
                .OrderBy(e => e.StartsAt).ToList()
        }).ToList();
    }
}
