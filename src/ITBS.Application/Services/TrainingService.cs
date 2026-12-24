using System.Data;
using FluentValidation;
using ITBS.Application.Abstractions;
using ITBS.Application.Validators;
using ITBS.Contracts;
using ITBS.Domain.Entities;
using ITBS.Domain.Rules;
using Microsoft.EntityFrameworkCore;

namespace ITBS.Application.Services;

/// <summary>Module formations : demandes des enseignants et traitement par l'administration (BF-F*, BF-FA*).</summary>
public class TrainingService
{
    private readonly IAppDbContext _db;
    private readonly IClock _clock;
    private readonly AuditService _audit;
    private readonly NotificationService _notifications;
    private readonly SettingsService _settings;
    private readonly AvailabilityService _availability;
    private readonly IBookingLock _bookingLock;

    public TrainingService(IAppDbContext db, IClock clock, AuditService audit, NotificationService notifications,
        SettingsService settings, AvailabilityService availability, IBookingLock bookingLock)
    {
        _db = db; _clock = clock; _audit = audit; _notifications = notifications;
        _settings = settings; _availability = availability; _bookingLock = bookingLock;
    }

    private IQueryable<TrainingRequest> FullQuery() => _db.TrainingRequests
        .Include(r => r.Teacher).ThenInclude(t => t.User)
        .Include(r => r.Groups).ThenInclude(g => g.Group).ThenInclude(g => g.Program)
        .Include(r => r.Groups).ThenInclude(g => g.Group).ThenInclude(g => g.Level)
        .Include(r => r.Slots).ThenInclude(s => s.Classroom)
        .Include(r => r.Session!).ThenInclude(s => s.Classroom)
        .Include(r => r.Session!).ThenInclude(s => s.Teacher)
        .AsSplitQuery();

    private async Task<Teacher> GetTeacherAsync(int userId, CancellationToken ct)
        => await _db.Teachers.Include(t => t.User).FirstOrDefaultAsync(t => t.UserId == userId, ct)
           ?? throw new ForbiddenException("Cet espace est réservé aux enseignants.");

    // ================================================================ Enseignant

    public async Task<List<TrainingRequestDto>> ListAsync(int userId, UserRole role, TrainingRequestQuery query, CancellationToken ct = default)
    {
        var isAdmin = role is UserRole.Admin or UserRole.SuperAdmin;
        var q = FullQuery().AsNoTracking();
        if (!isAdmin)
        {
            var teacher = await GetTeacherAsync(userId, ct);
            q = q.Where(r => r.TeacherId == teacher.Id);
        }
        else if (query.TeacherId is { } tid) q = q.Where(r => r.TeacherId == tid);
        if (query.Status is { } st) q = q.Where(r => r.Status == st);
        if (query.From is { } from) q = q.Where(r => r.RequestedStart >= from.Date);
        if (query.To is { } to) q = q.Where(r => r.RequestedStart < to.Date.AddDays(1));
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var t = query.Search.Trim().ToLower();
            q = q.Where(r => r.Title.ToLower().Contains(t) || r.Teacher.LastName.ToLower().Contains(t) || r.Teacher.FirstName.ToLower().Contains(t));
        }
        var list = await q.OrderBy(r => r.Status == TrainingRequestStatus.EnAttente ? 0 : r.Status == TrainingRequestStatus.CreneauPropose ? 1 : 2)
            .ThenByDescending(r => r.CreatedAtUtc).ToListAsync(ct);
        return list.Select(r => r.ToDto(forTeacher: !isAdmin)).ToList();
    }

    public async Task<TrainingRequestDto> GetAsync(int userId, UserRole role, int id, CancellationToken ct = default)
    {
        var r = await FullQuery().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Demande introuvable.");
        var isAdmin = role is UserRole.Admin or UserRole.SuperAdmin;
        if (!isAdmin && r.Teacher.UserId != userId) throw new ForbiddenException("Cette demande ne vous appartient pas.");
        return r.ToDto(forTeacher: !isAdmin);
    }

    public async Task<TrainingRequestDto> CreateAsync(int userId, TrainingRequestSaveRequest request, CancellationToken ct = default)
    {
        var teacher = await GetTeacherAsync(userId, ct);
        var entity = new TrainingRequest
        {
            TeacherId = teacher.Id, Teacher = teacher, Status = TrainingRequestStatus.EnAttente,
            CreatedAtUtc = _clock.UtcNow
        };
        await ApplyAsync(entity, request, ct);
        _db.TrainingRequests.Add(entity);
        await _db.SaveChangesAsync(ct);
        _audit.Log("Demande de formation créée", "TrainingRequest", entity.Id, entity.Title);
        await _notifications.NotifyAdminsAsync("Nouvelle demande de formation",
            $"{teacher.FullName} demande « {entity.Title} » le {entity.RequestedStart:dd/MM/yyyy à HH:mm} ({entity.ParticipantCount} participants).",
            NotificationKind.Info, "Formation", "TrainingRequest", entity.Id, sendEmail: true, ct: ct);
        _notifications.Notify(teacher.User, "Demande de formation reçue",
            $"Votre demande « {entity.Title} » a bien été enregistrée. Elle est en attente de traitement par l'administration.",
            NotificationKind.Success, "Formation", "TrainingRequest", entity.Id, sendEmail: false);
        await _db.SaveChangesAsync(ct);
        return await GetAsync(userId, UserRole.Teacher, entity.Id, ct);
    }

    public async Task<TrainingRequestDto> UpdateAsync(int userId, int id, TrainingRequestSaveRequest request, CancellationToken ct = default)
    {
        var entity = await LoadOwnedAsync(userId, id, ct);
        if (!TrainingRules.TeacherCanEdit(entity.Status))
            throw new BusinessRuleException("DEMANDE_TRAITEE", "Cette demande a déjà été traitée : elle ne peut plus être modifiée.");
        await ApplyAsync(entity, request, ct);
        _audit.Log("Demande de formation modifiée", "TrainingRequest", entity.Id, entity.Title);
        await _db.SaveChangesAsync(ct);
        return await GetAsync(userId, UserRole.Teacher, entity.Id, ct);
    }

    /// <summary>Annulation d'une demande non traitée (BF-F4).</summary>
    public async Task<TrainingRequestDto> CancelAsync(int userId, int id, ReasonRequest request, CancellationToken ct = default)
    {
        var entity = await LoadOwnedAsync(userId, id, ct);
        if (!TrainingRules.TeacherCanCancel(entity.Status))
            throw new BusinessRuleException("ANNULATION_IMPOSSIBLE",
                entity.Status == TrainingRequestStatus.Planifiee
                    ? "La formation est déjà planifiée : utilisez « Demander l'annulation »."
                    : $"La demande est « {entity.Status.ToLabel()} » : elle ne peut plus être annulée.");
        TrainingRules.EnsureTransition(entity.Status, TrainingRequestStatus.Annulee);
        entity.Status = TrainingRequestStatus.Annulee;
        entity.CancellationReason = string.IsNullOrWhiteSpace(request.Reason) ? "Annulée par l'enseignant" : request.Reason.Trim();
        entity.UpdatedAtUtc = _clock.UtcNow;
        foreach (var s in entity.Slots.Where(s => s.Status == SlotStatus.Propose)) s.Status = SlotStatus.Remplace;
        _audit.Log("Demande de formation annulée par l'enseignant", "TrainingRequest", entity.Id, entity.CancellationReason);
        await _notifications.NotifyAdminsAsync("Demande de formation annulée",
            $"{entity.Teacher.FullName} a annulé sa demande « {entity.Title} ».", NotificationKind.Info, "Formation", "TrainingRequest", entity.Id, ct: ct);
        await _db.SaveChangesAsync(ct);
        return await GetAsync(userId, UserRole.Teacher, entity.Id, ct);
    }

    /// <summary>Réponse de l'enseignant à une contre-proposition de l'administration (BF-F5).</summary>
    public async Task<TrainingRequestDto> RespondToProposalAsync(int userId, int id, RespondProposalRequest request, CancellationToken ct = default)
    {
        var teacher = await GetTeacherAsync(userId, ct);
        return await InBookingTransactionAsync(async () =>
        {
            var entity = await FullQuery().FirstOrDefaultAsync(r => r.Id == id, ct) ?? throw new NotFoundException("Demande introuvable.");
            if (entity.TeacherId != teacher.Id) throw new ForbiddenException("Cette demande ne vous appartient pas.");
            if (entity.Status != TrainingRequestStatus.CreneauPropose)
                throw new BusinessRuleException("AUCUNE_PROPOSITION", "Aucun créneau n'est actuellement proposé pour cette demande.");
            var slot = entity.Slots.Where(s => s.Origin == SlotOrigin.Administration && s.Status == SlotStatus.Propose)
                           .OrderByDescending(s => s.CreatedAtUtc).FirstOrDefault()
                       ?? throw new BusinessRuleException("AUCUNE_PROPOSITION", "Aucun créneau n'est actuellement proposé pour cette demande.");
            var now = _clock.UtcNow;

            if (request.Accept)
            {
                if (slot.StartsAt <= _clock.LocalNow)
                    throw new BusinessRuleException("CRENEAU_PASSE", "Le créneau proposé est déjà passé. Refusez-le pour que l'administration en propose un autre.");
                // RG6 : revérification au moment de la réservation.
                var roomId = slot.ClassroomId ?? throw new BusinessRuleException("SALLE_MANQUANTE", "La proposition ne comporte pas de salle.");
                try
                {
                    await _availability.EnsureBookableAsync(roomId, slot.StartsAt, slot.EndsAt, entity, null, ct);
                }
                catch (BusinessRuleException ex) when (ex.Code is "RG1_SALLE_OCCUPEE" or "SALLE_INDISPONIBLE")
                {
                    // La salle proposée a été prise entre-temps : on cherche une autre salle libre adaptée.
                    var alternative = (await _availability.FindAvailableRoomsAsync(new AvailableRoomsQuery
                    {
                        Start = slot.StartsAt, End = slot.EndsAt, Capacity = entity.ParticipantCount, NeedsProjector = entity.NeedsProjector,
                        NeedsComputers = entity.NeedsComputers, NeedsInternet = entity.NeedsInternet, Type = entity.PreferredRoomType
                    }, ct)).FirstOrDefault();
                    if (alternative is null)
                        throw new BusinessRuleException("CRENEAU_PLUS_DISPONIBLE",
                            "Ce créneau n'est plus disponible (salle réservée entre-temps). Refusez-le pour que l'administration en propose un autre.");
                    roomId = alternative.Id;
                    await _availability.EnsureBookableAsync(roomId, slot.StartsAt, slot.EndsAt, entity, null, ct);
                }
                slot.Status = SlotStatus.Accepte;
                slot.ClassroomId = roomId;
                var session = CreateSession(entity, roomId, slot.StartsAt, slot.EndsAt, now);
                TrainingRules.EnsureTransition(entity.Status, TrainingRequestStatus.Planifiee);
                entity.Status = TrainingRequestStatus.Planifiee;
                entity.ProcessedAtUtc = now;
                entity.UpdatedAtUtc = now;
                await _db.SaveChangesAsync(ct);
                _audit.Log("Contre-proposition acceptée – formation planifiée", "TrainingRequest", entity.Id,
                    $"{slot.StartsAt:dd/MM/yyyy HH:mm}–{slot.EndsAt:HH:mm}");
                await NotifyScheduledAsync(entity, session, ct);
                await _notifications.NotifyAdminsAsync("Créneau accepté par l'enseignant",
                    $"{teacher.FullName} a accepté le créneau du {slot.StartsAt:dd/MM/yyyy à HH:mm} pour « {entity.Title} ».",
                    NotificationKind.Success, "Formation", "TrainingRequest", entity.Id, ct: ct);
            }
            else
            {
                slot.Status = SlotStatus.Decline;
                slot.Comment = string.IsNullOrWhiteSpace(request.Comment) ? slot.Comment : request.Comment.Trim();
                TrainingRules.EnsureTransition(entity.Status, TrainingRequestStatus.EnAttente);
                entity.Status = TrainingRequestStatus.EnAttente;
                entity.UpdatedAtUtc = now;
                _audit.Log("Contre-proposition refusée par l'enseignant", "TrainingRequest", entity.Id, request.Comment);
                await _notifications.NotifyAdminsAsync("Créneau refusé par l'enseignant",
                    $"{teacher.FullName} a refusé le créneau proposé pour « {entity.Title} »." +
                    (string.IsNullOrWhiteSpace(request.Comment) ? "" : $" Commentaire : {request.Comment}"),
                    NotificationKind.Warning, "Formation", "TrainingRequest", entity.Id, ct: ct);
            }
            await _db.SaveChangesAsync(ct);
            return await GetAsync(userId, UserRole.Teacher, entity.Id, ct);
        }, ct);
    }

    /// <summary>Demande d'annulation d'une formation déjà planifiée (BF-F4).</summary>
    public async Task<TrainingRequestDto> RequestCancellationAsync(int userId, int id, ReasonRequest request, CancellationToken ct = default)
    {
        var entity = await LoadOwnedAsync(userId, id, ct);
        if (entity.Status != TrainingRequestStatus.Planifiee)
            throw new BusinessRuleException("NON_PLANIFIEE", "Seule une formation planifiée peut faire l'objet d'une demande d'annulation.");
        if (string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Trim().Length < 5)
            throw new BusinessRuleException("MOTIF_OBLIGATOIRE", "Indiquez le motif de la demande d'annulation (5 caractères minimum).");
        if (entity.CancellationRequested)
            throw new BusinessRuleException("DEJA_DEMANDEE", "Une demande d'annulation est déjà en cours.");
        entity.CancellationRequested = true;
        entity.CancellationReason = request.Reason.Trim();
        entity.UpdatedAtUtc = _clock.UtcNow;
        _audit.Log("Demande d'annulation d'une formation planifiée", "TrainingRequest", entity.Id, entity.CancellationReason);
        await _notifications.NotifyAdminsAsync("Demande d'annulation de formation",
            $"{entity.Teacher.FullName} demande l'annulation de « {entity.Title} » ({entity.Session?.StartsAt:dd/MM/yyyy HH:mm}). Motif : {entity.CancellationReason}",
            NotificationKind.Warning, "Formation", "TrainingRequest", entity.Id, sendEmail: true, ct: ct);
        await _db.SaveChangesAsync(ct);
        return await GetAsync(userId, UserRole.Teacher, entity.Id, ct);
    }

    private async Task<TrainingRequest> LoadOwnedAsync(int userId, int id, CancellationToken ct)
    {
        var entity = await FullQuery().FirstOrDefaultAsync(r => r.Id == id, ct) ?? throw new NotFoundException("Demande introuvable.");
        if (entity.Teacher.UserId != userId) throw new ForbiddenException("Cette demande ne vous appartient pas.");
        return entity;
    }

    /// <summary>Contrôles de saisie et règles RG4 / RG3 (enseignant) à l'enregistrement d'une demande.</summary>
    private async Task ApplyAsync(TrainingRequest entity, TrainingRequestSaveRequest request, CancellationToken ct)
    {
        await new TrainingRequestSaveValidator().ValidateAndThrowAsync(request, ct);
        var settings = await _settings.GetAsync(ct);
        var localNow = _clock.LocalNow;
        TrainingRules.EnsureLeadTime(localNow, request.RequestedStart, settings.MinimumLeadHours);
        EnsureWorkingHours(request.RequestedStart, request.DurationMinutes, settings);

        var alternatives = request.AlternativeSlots.Where(a => a.StartsAt != default).Select(a => a.StartsAt).Distinct().ToList();
        foreach (var alt in alternatives)
        {
            if (alt == request.RequestedStart)
                throw new BusinessRuleException("CRENEAU_DOUBLON", "Un créneau de remplacement est identique au créneau principal.");
            if (!TrainingRules.RespectsLeadTime(localNow, alt, settings.MinimumLeadHours))
                throw new BusinessRuleException("RG4_DELAI", $"RG4 : le créneau de remplacement du {alt:dd/MM/yyyy HH:mm} doit être au moins {settings.MinimumLeadHours} h après aujourd'hui.");
            EnsureWorkingHours(alt, request.DurationMinutes, settings);
        }

        var groupIds = request.GroupIds.Distinct().ToList();
        var groups = await _db.Groups.Where(g => groupIds.Contains(g.Id) && g.IsActive).ToListAsync(ct);
        if (groups.Count != groupIds.Count)
            throw new BusinessRuleException("GROUPE_INVALIDE", "Un des groupes sélectionnés n'existe pas ou n'est plus actif.");

        var maxCapacity = await _db.Classrooms.Where(c => c.IsActive).Select(c => (int?)c.Capacity).MaxAsync(ct) ?? 0;
        if (request.ParticipantCount > maxCapacity)
            throw new BusinessRuleException("RG2_CAPACITE", $"RG2 : aucune salle ne peut accueillir {request.ParticipantCount} participants (capacité maximale : {maxCapacity}).");

        // RG3 (enseignant) : pas de chevauchement avec une de ses formations planifiées.
        var end = request.RequestedStart.AddMinutes(request.DurationMinutes);
        var teacherBusy = await _db.Sessions.Include(s => s.TrainingRequest)
            .Where(s => s.TeacherId == entity.TeacherId && s.Status == TrainingSessionStatus.Planifiee
                        && s.StartsAt < end && request.RequestedStart < s.EndsAt).FirstOrDefaultAsync(ct);
        if (teacherBusy is not null)
            throw new BusinessRuleException("RG3_CONFLIT",
                $"RG3 : vous animez déjà « {teacherBusy.TrainingRequest.Title} » sur ce créneau ({teacherBusy.StartsAt:dd/MM HH:mm}–{teacherBusy.EndsAt:HH:mm}).");

        entity.Title = request.Title.Trim();
        entity.Description = request.Description?.Trim();
        entity.RequestedStart = request.RequestedStart;
        entity.DurationMinutes = request.DurationMinutes;
        entity.ParticipantCount = request.ParticipantCount;
        entity.NeedsProjector = request.NeedsProjector;
        entity.NeedsComputers = request.NeedsComputers;
        entity.NeedsInternet = request.NeedsInternet;
        entity.PreferredRoomType = request.PreferredRoomType;
        entity.OtherNeeds = string.IsNullOrWhiteSpace(request.OtherNeeds) ? null : request.OtherNeeds.Trim();
        entity.UpdatedAtUtc = _clock.UtcNow;

        foreach (var g in entity.Groups.Where(g => !groupIds.Contains(g.GroupId)).ToList()) entity.Groups.Remove(g);
        foreach (var g in groups.Where(g => entity.Groups.All(x => x.GroupId != g.Id)))
            entity.Groups.Add(new TrainingRequestGroup { GroupId = g.Id, Group = g });

        foreach (var s in entity.Slots.Where(s => s.Origin == SlotOrigin.Enseignant).ToList())
        {
            entity.Slots.Remove(s);
            if (s.Id != 0) _db.TimeSlots.Remove(s);
        }
        foreach (var alt in alternatives)
            entity.Slots.Add(new ProposedTimeSlot
            {
                StartsAt = alt, EndsAt = alt.AddMinutes(request.DurationMinutes), Origin = SlotOrigin.Enseignant,
                Status = SlotStatus.Propose, CreatedAtUtc = _clock.UtcNow
            });
    }

    private static void EnsureWorkingHours(DateTime start, int durationMinutes, SystemSettingsDto settings)
    {
        var end = start.AddMinutes(durationMinutes);
        if (start.DayOfWeek == DayOfWeek.Sunday)
            throw new BusinessRuleException("JOUR_FERME", "L'établissement est fermé le dimanche.");
        if (start.Hour < settings.SessionStartHour || end.Date != start.Date || end.TimeOfDay > TimeSpan.FromHours(settings.SessionEndHour))
            throw new BusinessRuleException("HORS_HORAIRES",
                $"Les formations doivent se dérouler entre {settings.SessionStartHour}h00 et {settings.SessionEndHour}h00.");
    }

    // ================================================================ Administration

    /// <summary>Salles libres et conflits pour le créneau principal et chaque créneau proposé (BF-FA2, BF-FA3).</summary>
    public async Task<RequestAvailabilityDto> GetAvailabilityAsync(int id, CancellationToken ct = default)
    {
        var r = await FullQuery().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Demande introuvable.");
        var result = new RequestAvailabilityDto { RequestId = id };
        var excludeSession = r.Session?.Id;
        result.Slots.Add(await _availability.AnalyzeAsync(r, r.RequestedStart, r.RequestedEnd, "Créneau demandé", null, excludeSession, ct));
        var i = 1;
        foreach (var s in r.Slots.Where(s => s.Status == SlotStatus.Propose).OrderBy(s => s.CreatedAtUtc))
        {
            var label = s.Origin == SlotOrigin.Enseignant ? $"Créneau de remplacement {i++}" : "Créneau proposé par l'administration";
            result.Slots.Add(await _availability.AnalyzeAsync(r, s.StartsAt, s.EndsAt, label, s.Id, excludeSession, ct));
        }
        return result;
    }

    /// <summary>
    /// Acceptation avec affectation de salle (BF-FA4, BF-FA5). Les règles RG1/RG2/RG3 sont revérifiées
    /// dans une transaction sérialisable protégée par un verrou applicatif (RG6).
    /// </summary>
    public async Task<TrainingRequestDto> AcceptAsync(int adminUserId, int id, AcceptTrainingRequest request, CancellationToken ct = default)
    {
        return await InBookingTransactionAsync(async () =>
        {
            var entity = await FullQuery().FirstOrDefaultAsync(r => r.Id == id, ct) ?? throw new NotFoundException("Demande introuvable.");
            // « Créneau proposé » : l'administration peut encore planifier directement (créneau demandé,
            // alternative de l'enseignant ou sa propre proposition) ; l'enseignant est notifié.
            if (entity.Status is not (TrainingRequestStatus.EnAttente or TrainingRequestStatus.CreneauPropose))
                throw new BusinessRuleException("DEMANDE_DEJA_TRAITEE", $"La demande est « {entity.Status.ToLabel()} » : elle a peut-être été traitée par un autre administrateur.");

            DateTime start = entity.RequestedStart, end = entity.RequestedEnd;
            ProposedTimeSlot? slot = null;
            if (request.SlotId is { } slotId)
            {
                slot = entity.Slots.FirstOrDefault(s => s.Id == slotId && s.Status == SlotStatus.Propose)
                       ?? throw new BusinessRuleException("CRENEAU_INVALIDE", "Ce créneau de remplacement n'est plus valide.");
                start = slot.StartsAt; end = slot.EndsAt;
            }
            if (start <= _clock.LocalNow)
                throw new BusinessRuleException("CRENEAU_PASSE", "Ce créneau est déjà passé : proposez un autre créneau.");

            await _availability.EnsureBookableAsync(request.ClassroomId, start, end, entity, null, ct);

            var now = _clock.UtcNow;
            if (slot is not null) slot.Status = SlotStatus.Accepte;
            foreach (var other in entity.Slots.Where(s => s != slot && s.Status == SlotStatus.Propose)) other.Status = SlotStatus.Remplace;
            var session = CreateSession(entity, request.ClassroomId, start, end, now);
            TrainingRules.EnsureTransition(entity.Status, TrainingRequestStatus.Planifiee);
            entity.Status = TrainingRequestStatus.Planifiee;
            entity.AdminComment = string.IsNullOrWhiteSpace(request.Comment) ? null : request.Comment.Trim();
            entity.ProcessedAtUtc = now;
            entity.UpdatedAtUtc = now;
            await _db.SaveChangesAsync(ct);

            _audit.Log("Demande de formation acceptée – salle affectée", "TrainingRequest", entity.Id,
                $"Salle #{request.ClassroomId}, {start:dd/MM/yyyy HH:mm}–{end:HH:mm}", adminUserId);
            await NotifyScheduledAsync(entity, session, ct);
            await _db.SaveChangesAsync(ct);
            return await GetAsync(adminUserId, UserRole.Admin, entity.Id, ct);
        }, ct);
    }

    /// <summary>Contre-proposition d'un autre créneau (avec salle libre) : la demande passe en « Créneau proposé ».</summary>
    public async Task<TrainingRequestDto> ProposeSlotAsync(int adminUserId, int id, ProposeSlotRequest request, CancellationToken ct = default)
    {
        TimeRange.EnsureValid(request.StartsAt, request.EndsAt);
        var entity = await FullQuery().FirstOrDefaultAsync(r => r.Id == id, ct) ?? throw new NotFoundException("Demande introuvable.");
        if (entity.Status is not (TrainingRequestStatus.EnAttente or TrainingRequestStatus.CreneauPropose))
            throw new BusinessRuleException("DEMANDE_DEJA_TRAITEE", $"La demande est « {entity.Status.ToLabel()} » : impossible de proposer un créneau.");
        if (request.StartsAt <= _clock.LocalNow)
            throw new BusinessRuleException("CRENEAU_PASSE", "Le créneau proposé doit être dans le futur.");
        if (request.ClassroomId is null)
            throw new BusinessRuleException("SALLE_REQUISE", "Choisissez une salle libre pour le créneau proposé.");
        EnsureWorkingHours(request.StartsAt, (int)(request.EndsAt - request.StartsAt).TotalMinutes, await _settings.GetAsync(ct));
        // Le créneau proposé doit être réellement disponible au moment de la proposition.
        await _availability.EnsureBookableAsync(request.ClassroomId.Value, request.StartsAt, request.EndsAt, entity, null, ct);

        var now = _clock.UtcNow;
        foreach (var s in entity.Slots.Where(s => s.Origin == SlotOrigin.Administration && s.Status == SlotStatus.Propose))
            s.Status = SlotStatus.Remplace;
        var slot = new ProposedTimeSlot
        {
            StartsAt = request.StartsAt, EndsAt = request.EndsAt, Origin = SlotOrigin.Administration, Status = SlotStatus.Propose,
            ClassroomId = request.ClassroomId, Comment = request.Comment?.Trim(), CreatedAtUtc = now
        };
        entity.Slots.Add(slot);
        // Une nouvelle proposition remplace la précédente (marquée « remplacée » ci-dessus).
        if (entity.Status != TrainingRequestStatus.CreneauPropose)
            TrainingRules.EnsureTransition(entity.Status, TrainingRequestStatus.CreneauPropose);
        entity.Status = TrainingRequestStatus.CreneauPropose;
        entity.AdminComment = request.Comment?.Trim();
        entity.UpdatedAtUtc = now;
        var room = await _db.Classrooms.FindAsync(new object[] { request.ClassroomId.Value }, ct);
        _audit.Log("Autre créneau proposé", "TrainingRequest", entity.Id, $"{request.StartsAt:dd/MM/yyyy HH:mm}–{request.EndsAt:HH:mm}, {room?.Name}", adminUserId);
        _notifications.Notify(entity.Teacher.User, "Nouveau créneau proposé",
            $"Pour « {entity.Title} », l'administration propose le {request.StartsAt:dddd dd/MM/yyyy} de {request.StartsAt:HH:mm} à {request.EndsAt:HH:mm} (salle {room?.Name})." +
            (string.IsNullOrWhiteSpace(request.Comment) ? "" : $"\nCommentaire : {request.Comment}") + "\nAcceptez ou refusez ce créneau depuis votre espace.",
            NotificationKind.Warning, "Formation", "TrainingRequest", entity.Id);
        await _db.SaveChangesAsync(ct);
        return await GetAsync(adminUserId, UserRole.Admin, entity.Id, ct);
    }

    public async Task<TrainingRequestDto> RefuseAsync(int adminUserId, int id, ReasonRequest request, CancellationToken ct = default)
    {
        var entity = await FullQuery().FirstOrDefaultAsync(r => r.Id == id, ct) ?? throw new NotFoundException("Demande introuvable.");
        if (string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Trim().Length < 5)
            throw new BusinessRuleException("MOTIF_OBLIGATOIRE", "Le motif du refus est obligatoire (5 caractères minimum).");
        TrainingRules.EnsureTransition(entity.Status, TrainingRequestStatus.Refusee);
        var now = _clock.UtcNow;
        entity.Status = TrainingRequestStatus.Refusee;
        entity.AdminComment = request.Reason.Trim();
        entity.ProcessedAtUtc = now;
        entity.UpdatedAtUtc = now;
        foreach (var s in entity.Slots.Where(s => s.Status == SlotStatus.Propose)) s.Status = SlotStatus.Remplace;
        _audit.Log("Demande de formation refusée", "TrainingRequest", entity.Id, entity.AdminComment, adminUserId);
        _notifications.Notify(entity.Teacher.User, "Demande de formation refusée",
            $"Votre demande « {entity.Title} » a été refusée.\nMotif : {entity.AdminComment}", NotificationKind.Error, "Formation", "TrainingRequest", entity.Id);
        await _db.SaveChangesAsync(ct);
        return await GetAsync(adminUserId, UserRole.Admin, entity.Id, ct);
    }

    // ---------------------------------------------------------------- Séances (report / annulation, BF-FA7)

    public async Task<List<TrainingSessionDto>> ListSessionsAsync(DateTime? from, DateTime? to, TrainingSessionStatus? status, CancellationToken ct = default)
    {
        var q = _db.Sessions.AsNoTracking()
            .Include(s => s.TrainingRequest).ThenInclude(r => r.Groups).ThenInclude(g => g.Group).ThenInclude(g => g.Program)
            .Include(s => s.TrainingRequest).ThenInclude(r => r.Groups).ThenInclude(g => g.Group).ThenInclude(g => g.Level)
            .Include(s => s.Classroom).Include(s => s.Teacher).AsSplitQuery().AsQueryable();
        if (from is not null) q = q.Where(s => s.EndsAt >= from);
        if (to is not null) q = q.Where(s => s.StartsAt <= to);
        if (status is not null) q = q.Where(s => s.Status == status);
        return (await q.OrderBy(s => s.StartsAt).ToListAsync(ct)).Select(s => s.ToDto()).ToList();
    }

    public async Task<TrainingSessionDto> RescheduleAsync(int adminUserId, int sessionId, RescheduleSessionRequest request, CancellationToken ct = default)
    {
        TimeRange.EnsureValid(request.StartsAt, request.EndsAt);
        if (string.IsNullOrWhiteSpace(request.Reason))
            throw new BusinessRuleException("MOTIF_OBLIGATOIRE", "Indiquez le motif du report ou du changement de salle.");
        return await InBookingTransactionAsync(async () =>
        {
            var session = await _db.Sessions.Include(s => s.Classroom).FirstOrDefaultAsync(s => s.Id == sessionId, ct)
                          ?? throw new NotFoundException("Séance introuvable.");
            if (session.Status != TrainingSessionStatus.Planifiee)
                throw new BusinessRuleException("SEANCE_NON_PLANIFIEE", "Seule une séance planifiée peut être reportée.");
            if (request.StartsAt <= _clock.LocalNow)
                throw new BusinessRuleException("CRENEAU_PASSE", "Le nouveau créneau doit être dans le futur.");
            var entity = await FullQuery().FirstAsync(r => r.Id == session.TrainingRequestId, ct);
            EnsureWorkingHours(request.StartsAt, (int)(request.EndsAt - request.StartsAt).TotalMinutes, await _settings.GetAsync(ct));
            await _availability.EnsureBookableAsync(request.ClassroomId, request.StartsAt, request.EndsAt, entity, session.Id, ct);

            var old = $"{session.StartsAt:dd/MM/yyyy HH:mm}–{session.EndsAt:HH:mm} ({session.Classroom.Name})";
            session.StartsAt = request.StartsAt;
            session.EndsAt = request.EndsAt;
            session.ClassroomId = request.ClassroomId;
            session.UpdatedAtUtc = _clock.UtcNow;
            entity.UpdatedAtUtc = _clock.UtcNow;
            await _db.SaveChangesAsync(ct);
            var room = await _db.Classrooms.FirstAsync(c => c.Id == request.ClassroomId, ct);
            var message = $"La formation « {entity.Title} » prévue le {old} est déplacée au {request.StartsAt:dddd dd/MM/yyyy} de {request.StartsAt:HH:mm} à {request.EndsAt:HH:mm}, salle {room.Name} (bloc {room.Building}).\nMotif : {request.Reason.Trim()}";
            _audit.Log("Formation reportée / changement de salle", "TrainingRequest", entity.Id, $"{old} → {request.StartsAt:dd/MM/yyyy HH:mm} ({room.Name})", adminUserId);
            await NotifyParticipantsAsync(entity, "Formation reportée", message, NotificationKind.Warning, ct);
            await _db.SaveChangesAsync(ct);
            return (await ListSessionsAsync(null, null, null, ct)).First(s => s.Id == sessionId);
        }, ct);
    }

    public async Task<TrainingSessionDto> CancelSessionAsync(int adminUserId, int sessionId, ReasonRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Trim().Length < 5)
            throw new BusinessRuleException("MOTIF_OBLIGATOIRE", "Le motif de l'annulation est obligatoire (5 caractères minimum).");
        var session = await _db.Sessions.FirstOrDefaultAsync(s => s.Id == sessionId, ct) ?? throw new NotFoundException("Séance introuvable.");
        if (session.Status != TrainingSessionStatus.Planifiee)
            throw new BusinessRuleException("SEANCE_NON_PLANIFIEE", "Cette séance n'est plus planifiée.");
        var entity = await FullQuery().FirstAsync(r => r.Id == session.TrainingRequestId, ct);
        var now = _clock.UtcNow;
        session.Status = TrainingSessionStatus.Annulee;
        session.CancelReason = request.Reason.Trim();
        session.UpdatedAtUtc = now;
        TrainingRules.EnsureTransition(entity.Status, TrainingRequestStatus.Annulee);
        entity.Status = TrainingRequestStatus.Annulee;
        entity.AdminComment = request.Reason.Trim();
        entity.CancellationRequested = false;
        entity.UpdatedAtUtc = now;
        _audit.Log("Formation annulée", "TrainingRequest", entity.Id, session.CancelReason, adminUserId);
        await NotifyParticipantsAsync(entity, "Formation annulée",
            $"La formation « {entity.Title} » du {session.StartsAt:dddd dd/MM/yyyy} ({session.StartsAt:HH:mm}–{session.EndsAt:HH:mm}) est annulée.\nMotif : {session.CancelReason}",
            NotificationKind.Error, ct);
        await _db.SaveChangesAsync(ct);
        return (await ListSessionsAsync(null, null, null, ct)).First(s => s.Id == sessionId);
    }

    /// <summary>Passe en « Réalisée » les séances terminées (exécuté périodiquement par le serveur).</summary>
    public async Task<int> CompletePastSessionsAsync(CancellationToken ct = default)
    {
        var now = _clock.LocalNow;
        var done = await _db.Sessions.Include(s => s.TrainingRequest)
            .Where(s => s.Status == TrainingSessionStatus.Planifiee && s.EndsAt < now).ToListAsync(ct);
        foreach (var s in done)
        {
            s.Status = TrainingSessionStatus.Realisee;
            s.UpdatedAtUtc = _clock.UtcNow;
            if (TrainingRules.CanTransition(s.TrainingRequest.Status, TrainingRequestStatus.Realisee))
                s.TrainingRequest.Status = TrainingRequestStatus.Realisee;
        }
        if (done.Count > 0) await _db.SaveChangesAsync(ct);
        return done.Count;
    }

    // ---------------------------------------------------------------- helpers

    private TrainingSession CreateSession(TrainingRequest entity, int classroomId, DateTime start, DateTime end, DateTime now)
    {
        var session = new TrainingSession
        {
            TrainingRequestId = entity.Id, TrainingRequest = entity, ClassroomId = classroomId, TeacherId = entity.TeacherId,
            StartsAt = start, EndsAt = end, Status = TrainingSessionStatus.Planifiee, CreatedAtUtc = now, UpdatedAtUtc = now
        };
        _db.Sessions.Add(session);
        entity.Session = session;
        return session;
    }

    /// <summary>
    /// RG5 : étudiants concernés = inscription validée dans un des groupes ciblés.
    /// Aucune copie du calendrier n'est créée : seule une notification leur est envoyée.
    /// </summary>
    private async Task<List<User>> GetConcernedStudentsAsync(TrainingRequest entity, CancellationToken ct)
    {
        var groupIds = entity.Groups.Select(g => g.GroupId).ToList();
        return await _db.Users.Include(u => u.Student)
            .Where(u => u.IsActive && u.Student != null && u.Student.Applications.Any(a =>
                a.Status == ApplicationStatus.Valide && a.GroupId != null && groupIds.Contains(a.GroupId.Value)))
            .ToListAsync(ct);
    }

    private async Task NotifyScheduledAsync(TrainingRequest entity, TrainingSession session, CancellationToken ct)
    {
        var room = await _db.Classrooms.FirstAsync(c => c.Id == session.ClassroomId, ct);
        var when = $"le {session.StartsAt:dddd dd/MM/yyyy} de {session.StartsAt:HH:mm} à {session.EndsAt:HH:mm}, salle {room.Name} (bloc {room.Building})";
        _notifications.Notify(entity.Teacher.User, "Demande de formation acceptée",
            $"Votre formation « {entity.Title} » est planifiée {when}. Elle a été ajoutée à votre calendrier.",
            NotificationKind.Success, "Formation", "TrainingRequest", entity.Id);
        foreach (var student in await GetConcernedStudentsAsync(entity, ct))
            _notifications.Notify(student, "Nouvelle formation dans votre calendrier",
                $"« {entity.Title} » avec {entity.Teacher.FullName} {when}.", NotificationKind.Info, "Formation", "TrainingSession", session.Id);
    }

    private async Task NotifyParticipantsAsync(TrainingRequest entity, string title, string message, NotificationKind kind, CancellationToken ct)
    {
        _notifications.Notify(entity.Teacher.User, title, message, kind, "Formation", "TrainingRequest", entity.Id);
        foreach (var student in await GetConcernedStudentsAsync(entity, ct))
            _notifications.Notify(student, title, message, kind, "Formation", "TrainingSession", entity.Session?.Id);
    }

    /// <summary>
    /// RG6 : exécute une réservation dans une transaction sérialisable protégée par le verrou de réservation.
    /// Sous SQL Server, la connexion réessaie automatiquement les erreurs transitoires (EnableRetryOnFailure) :
    /// la stratégie d'exécution rejoue alors l'opération complète (transaction comprise). Les entités suivies
    /// sont oubliées avant chaque nouvel essai pour repartir de l'état réel de la base.
    /// </summary>
    private async Task<T> InBookingTransactionAsync<T>(Func<Task<T>> operation, CancellationToken ct)
    {
        var attempt = 0;
        var strategy = _db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            if (attempt++ > 0) _db.ChangeTracker.Clear();
            await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            await using var bookingLock = await _bookingLock.AcquireAsync(ct);
            var result = await operation();
            await tx.CommitAsync(ct);
            return result;
        });
    }
}
