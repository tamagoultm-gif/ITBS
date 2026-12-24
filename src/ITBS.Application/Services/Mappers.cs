using ITBS.Contracts;
using ITBS.Domain.Entities;

namespace ITBS.Application.Services;

/// <summary>Conversions entités → DTO.</summary>
public static class Mappers
{
    public static LevelDto ToDto(this AcademicLevel l) => new()
    {
        Id = l.Id, Code = l.Code, Name = l.Name, Order = l.Order, IsActive = l.IsActive
    };

    public static ProgramDto ToDto(this AcademicProgram p) => new()
    {
        Id = p.Id, Code = p.Code, Name = p.Name, Description = p.Description, Department = p.Department, IsActive = p.IsActive,
        Levels = p.Levels.Where(pl => pl.Level is not null).Select(pl => pl.Level.ToDto()).OrderBy(l => l.Order).ToList()
    };

    public static PeriodDto ToDto(this RegistrationPeriod p, DateTime localNow, int applicationCount = 0) => new()
    {
        Id = p.Id, AcademicYear = p.AcademicYear, Name = p.Name, OpensAt = p.OpensAt, ClosesAt = p.ClosesAt,
        IsActive = p.IsActive, IsOpen = p.IsOpenAt(localNow), ApplicationCount = applicationCount
    };

    public static DocumentTypeDto ToDto(this DocumentType d) => new()
    {
        Id = d.Id, Code = d.Code, Name = d.Name, Description = d.Description,
        AcceptedFormats = d.AcceptedFormats, MaxSizeMb = d.MaxSizeMb, IsActive = d.IsActive
    };

    public static GroupRefDto ToRef(this AcademicGroup g) => new()
    {
        Id = g.Id, Name = g.Name, ProgramCode = g.Program?.Code ?? "", LevelCode = g.Level?.Code ?? ""
    };

    public static ClassroomDto ToDto(this Classroom c, bool includePeriods = false) => new()
    {
        Id = c.Id, Name = c.Name, Building = c.Building, Capacity = c.Capacity, Type = c.Type,
        HasProjector = c.HasProjector, HasComputers = c.HasComputers, ComputerCount = c.ComputerCount,
        HasInternet = c.HasInternet, OtherEquipment = c.OtherEquipment, IsActive = c.IsActive,
        UnavailablePeriods = includePeriods
            ? c.UnavailablePeriods.OrderBy(u => u.StartsAt).Select(u => u.ToDto()).ToList()
            : new List<UnavailablePeriodDto>()
    };

    public static UnavailablePeriodDto ToDto(this ClassroomUnavailablePeriod u) => new()
    {
        Id = u.Id, ClassroomId = u.ClassroomId, StartsAt = u.StartsAt, EndsAt = u.EndsAt, Reason = u.Reason
    };

    public static NotificationDto ToDto(this Notification n) => new()
    {
        Id = n.Id, Title = n.Title, Message = n.Message, Kind = n.Kind, Category = n.Category, IsRead = n.IsRead,
        CreatedAtUtc = n.CreatedAtUtc, RelatedEntityType = n.RelatedEntityType, RelatedEntityId = n.RelatedEntityId
    };

    public static TimeSlotDto ToDto(this ProposedTimeSlot s) => new()
    {
        Id = s.Id, StartsAt = s.StartsAt, EndsAt = s.EndsAt, Origin = s.Origin, Status = s.Status,
        ClassroomId = s.ClassroomId, ClassroomName = s.Classroom?.Name, Comment = s.Comment, CreatedAtUtc = s.CreatedAtUtc
    };

    public static TrainingSessionDto ToDto(this TrainingSession s)
    {
        var r = s.TrainingRequest;
        return new TrainingSessionDto
        {
            Id = s.Id, RequestId = s.TrainingRequestId, Title = r?.Title ?? "", Description = r?.Description,
            TeacherId = s.TeacherId, TeacherName = s.Teacher?.FullName ?? r?.Teacher?.FullName ?? "",
            ClassroomId = s.ClassroomId, ClassroomName = s.Classroom?.Name ?? "", Building = s.Classroom?.Building,
            StartsAt = s.StartsAt, EndsAt = s.EndsAt, Status = s.Status, ParticipantCount = r?.ParticipantCount ?? 0,
            Groups = r?.Groups.Where(g => g.Group is not null).Select(g => g.Group.ToRef()).ToList() ?? new(),
            CancellationRequested = r?.CancellationRequested ?? false, CancellationReason = r?.CancellationReason
        };
    }

    public static CalendarEventDto ToEvent(this TrainingSession s) => new()
    {
        Id = s.Id,
        SessionId = s.Id,
        Title = s.TrainingRequest?.Title ?? "Formation",
        Description = s.TrainingRequest?.Description,
        StartsAt = s.StartsAt,
        EndsAt = s.EndsAt,
        ClassroomId = s.ClassroomId,
        ClassroomName = s.Classroom?.Name,
        Building = s.Classroom?.Building,
        TeacherName = s.Teacher?.FullName,
        Groups = string.Join(", ", s.TrainingRequest?.Groups.Where(g => g.Group is not null).Select(g => g.Group.Name) ?? Enumerable.Empty<string>()),
        Status = s.Status,
        Kind = "Formation"
    };

    public static TrainingRequestDto ToDto(this TrainingRequest r, bool forTeacher)
    {
        var dto = new TrainingRequestDto
        {
            Id = r.Id, Title = r.Title, Description = r.Description, TeacherId = r.TeacherId,
            TeacherName = r.Teacher?.FullName ?? "", TeacherDepartment = r.Teacher?.Department,
            RequestedStart = r.RequestedStart, DurationMinutes = r.DurationMinutes, ParticipantCount = r.ParticipantCount,
            NeedsProjector = r.NeedsProjector, NeedsComputers = r.NeedsComputers, NeedsInternet = r.NeedsInternet,
            PreferredRoomType = r.PreferredRoomType, OtherNeeds = r.OtherNeeds, Status = r.Status, AdminComment = r.AdminComment,
            CreatedAtUtc = r.CreatedAtUtc, UpdatedAtUtc = r.UpdatedAtUtc, ProcessedAtUtc = r.ProcessedAtUtc,
            Groups = r.Groups.Where(g => g.Group is not null).Select(g => g.Group.ToRef()).ToList(),
            Slots = r.Slots.OrderBy(s => s.CreatedAtUtc).ThenBy(s => s.StartsAt).Select(s => s.ToDto()).ToList(),
            Session = r.Session?.ToDto(),
            CancellationRequested = r.CancellationRequested, CancellationReason = r.CancellationReason
        };
        if (forTeacher)
        {
            dto.CanEdit = Domain.Rules.TrainingRules.TeacherCanEdit(r.Status);
            dto.CanCancel = Domain.Rules.TrainingRules.TeacherCanCancel(r.Status);
            dto.CanRespondToProposal = r.Status == TrainingRequestStatus.CreneauPropose;
            dto.CanRequestCancellation = r.Status == TrainingRequestStatus.Planifiee && !r.CancellationRequested;
        }
        return dto;
    }
}
