using ITBS.Application.Abstractions;
using ITBS.Contracts;
using ITBS.Domain.Entities;
using ITBS.Domain.Rules;
using Microsoft.EntityFrameworkCore;

namespace ITBS.Application.Services;

/// <summary>
/// Moteur de disponibilité : salles libres (RG1, RG2, équipements, indisponibilités)
/// et conflits enseignant / groupes (RG3). Utilisé pour l'affichage (BF-FA2, BF-FA3)
/// et revérifié par le serveur dans la transaction d'acceptation (RG6).
/// </summary>
public class AvailabilityService
{
    private readonly IAppDbContext _db;

    public AvailabilityService(IAppDbContext db) => _db = db;

    public async Task<List<ClassroomDto>> FindAvailableRoomsAsync(AvailableRoomsQuery query, CancellationToken ct = default)
    {
        TimeRange.EnsureValid(query.Start, query.End);
        var rooms = await _db.Classrooms.AsNoTracking()
            .Where(c => c.IsActive && c.Capacity >= query.Capacity)                        // RG2
            .Where(c => !query.NeedsProjector || c.HasProjector)
            .Where(c => !query.NeedsComputers || c.HasComputers)
            .Where(c => !query.NeedsInternet || c.HasInternet)
            .Where(c => query.Type == null || c.Type == query.Type)
            .Where(c => !c.Sessions.Any(s => s.Status == TrainingSessionStatus.Planifiee       // RG1
                                             && s.Id != (query.ExcludeSessionId ?? 0)
                                             && s.StartsAt < query.End && query.Start < s.EndsAt))
            .Where(c => !c.UnavailablePeriods.Any(u => u.StartsAt < query.End && query.Start < u.EndsAt))
            .OrderBy(c => c.Capacity).ThenBy(c => c.Name)
            .ToListAsync(ct);
        return rooms.Select(r => r.ToDto()).ToList();
    }

    /// <summary>RG3 : l'enseignant ou un groupe ciblé a déjà une formation qui chevauche le créneau.</summary>
    public async Task<List<ConflictDto>> FindPeopleConflictsAsync(DateTime start, DateTime end, int teacherId,
        IReadOnlyCollection<int> groupIds, int? excludeSessionId, CancellationToken ct = default)
    {
        var overlapping = await _db.Sessions.AsNoTracking()
            .Include(s => s.TrainingRequest).ThenInclude(r => r.Groups).ThenInclude(g => g.Group)
            .Include(s => s.Classroom)
            .Where(s => s.Status == TrainingSessionStatus.Planifiee && s.Id != (excludeSessionId ?? 0)
                        && s.StartsAt < end && start < s.EndsAt)
            .Where(s => s.TeacherId == teacherId || s.TrainingRequest.Groups.Any(g => groupIds.Contains(g.GroupId)))
            .ToListAsync(ct);

        var conflicts = new List<ConflictDto>();
        foreach (var s in overlapping)
        {
            if (s.TeacherId == teacherId)
                conflicts.Add(new ConflictDto
                {
                    Kind = ConflictKind.Enseignant, StartsAt = s.StartsAt, EndsAt = s.EndsAt,
                    Description = $"L'enseignant anime déjà « {s.TrainingRequest.Title} » ({s.StartsAt:dd/MM HH:mm}–{s.EndsAt:HH:mm}, {s.Classroom.Name})."
                });
            foreach (var g in s.TrainingRequest.Groups.Where(g => groupIds.Contains(g.GroupId)))
                conflicts.Add(new ConflictDto
                {
                    Kind = ConflictKind.Groupe, StartsAt = s.StartsAt, EndsAt = s.EndsAt,
                    Description = $"Le groupe {g.Group.Name} suit déjà « {s.TrainingRequest.Title} » ({s.StartsAt:dd/MM HH:mm}–{s.EndsAt:HH:mm})."
                });
        }
        return conflicts;
    }

    /// <summary>
    /// Vérification complète d'une réservation (RG1, RG2, RG3, équipements, indisponibilité).
    /// Lève une exception métier détaillée si la salle ne peut pas être réservée.
    /// </summary>
    public async Task EnsureBookableAsync(int classroomId, DateTime start, DateTime end, TrainingRequest request,
        int? excludeSessionId, CancellationToken ct = default)
    {
        TimeRange.EnsureValid(start, end);
        var room = await _db.Classrooms.Include(c => c.UnavailablePeriods)
                       .FirstOrDefaultAsync(c => c.Id == classroomId, ct)
                   ?? throw new NotFoundException("Salle introuvable.");
        if (!room.IsActive)
            throw new BusinessRuleException("SALLE_INACTIVE", $"La salle {room.Name} est désactivée.");
        if (!TrainingRules.HasCapacity(room, request.ParticipantCount))
            throw new BusinessRuleException("RG2_CAPACITE",
                $"RG2 : la salle {room.Name} ({room.Capacity} places) est trop petite pour {request.ParticipantCount} participants.");
        if (!TrainingRules.HasEquipment(room, request.NeedsProjector, request.NeedsComputers, request.NeedsInternet, request.PreferredRoomType))
            throw new BusinessRuleException("EQUIPEMENT_MANQUANT", $"La salle {room.Name} ne dispose pas des équipements demandés ({request.ToDto(false).NeedsDisplay}).");
        var unavailable = room.UnavailablePeriods.FirstOrDefault(u => TimeRange.Overlaps(start, end, u.StartsAt, u.EndsAt));
        if (unavailable is not null)
            throw new BusinessRuleException("SALLE_INDISPONIBLE",
                $"La salle {room.Name} est indisponible du {unavailable.StartsAt:dd/MM HH:mm} au {unavailable.EndsAt:dd/MM HH:mm} ({unavailable.Reason}).");

        var roomTaken = await _db.Sessions.Include(s => s.TrainingRequest)
            .Where(s => s.ClassroomId == classroomId && s.Status == TrainingSessionStatus.Planifiee && s.Id != (excludeSessionId ?? 0)
                        && s.StartsAt < end && start < s.EndsAt)
            .FirstOrDefaultAsync(ct);
        if (roomTaken is not null)
            throw new BusinessRuleException("RG1_SALLE_OCCUPEE",
                $"RG1 : la salle {room.Name} est déjà réservée pour « {roomTaken.TrainingRequest.Title} » ({roomTaken.StartsAt:dd/MM HH:mm}–{roomTaken.EndsAt:HH:mm}).");

        var conflicts = await FindPeopleConflictsAsync(start, end, request.TeacherId,
            request.Groups.Select(g => g.GroupId).ToList(), excludeSessionId, ct);
        if (conflicts.Count > 0)
            throw new BusinessRuleException("RG3_CONFLIT", "RG3 : " + string.Join(" ", conflicts.Select(c => c.Description)));
    }

    /// <summary>Analyse d'un créneau candidat pour une demande (écran administrateur).</summary>
    public async Task<SlotAnalysisDto> AnalyzeAsync(TrainingRequest request, DateTime start, DateTime end, string label,
        int? slotId, int? excludeSessionId, CancellationToken ct = default)
    {
        var rooms = await FindAvailableRoomsAsync(new AvailableRoomsQuery
        {
            Start = start, End = end, Capacity = request.ParticipantCount,
            NeedsProjector = request.NeedsProjector, NeedsComputers = request.NeedsComputers, NeedsInternet = request.NeedsInternet,
            Type = request.PreferredRoomType, ExcludeSessionId = excludeSessionId
        }, ct);
        var conflicts = await FindPeopleConflictsAsync(start, end, request.TeacherId,
            request.Groups.Select(g => g.GroupId).ToList(), excludeSessionId, ct);
        return new SlotAnalysisDto { SlotId = slotId, Label = label, StartsAt = start, EndsAt = end, AvailableRooms = rooms, Conflicts = conflicts };
    }
}
