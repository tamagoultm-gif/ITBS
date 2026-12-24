using FluentValidation;
using ITBS.Application.Abstractions;
using ITBS.Application.Validators;
using ITBS.Contracts;
using ITBS.Domain.Entities;
using ITBS.Domain.Rules;
using Microsoft.EntityFrameworkCore;

namespace ITBS.Application.Services;

/// <summary>Paramétrage : filières, niveaux, groupes, périodes, types de pièces et pièces exigées (BF-A9).</summary>
public class ReferenceDataService
{
    private readonly IAppDbContext _db;
    private readonly IClock _clock;
    private readonly AuditService _audit;

    public ReferenceDataService(IAppDbContext db, IClock clock, AuditService audit)
    {
        _db = db; _clock = clock; _audit = audit;
    }

    // ------------------------------------------------------------- Niveaux

    public async Task<List<LevelDto>> GetLevelsAsync(bool includeInactive, CancellationToken ct = default)
        => (await _db.Levels.AsNoTracking().Where(l => includeInactive || l.IsActive).OrderBy(l => l.Order).ToListAsync(ct))
            .Select(l => l.ToDto()).ToList();

    public async Task<LevelDto> SaveLevelAsync(int? id, LevelSaveRequest request, CancellationToken ct = default)
    {
        await new LevelSaveValidator().ValidateAndThrowAsync(request, ct);
        var code = request.Code.Trim().ToUpperInvariant();
        if (await _db.Levels.AnyAsync(l => l.Code == code && l.Id != id, ct))
            throw new BusinessRuleException("CODE_EXISTANT", $"Le niveau « {code} » existe déjà.");
        var level = id is null ? new AcademicLevel() : await _db.Levels.FindAsync(new object[] { id.Value }, ct)
                    ?? throw new NotFoundException("Niveau introuvable.");
        level.Code = code; level.Name = request.Name.Trim(); level.Order = request.Order; level.IsActive = request.IsActive;
        if (id is null) _db.Levels.Add(level);
        _audit.Log(id is null ? "Création d'un niveau" : "Modification d'un niveau", "AcademicLevel", id, code);
        await _db.SaveChangesAsync(ct);
        return level.ToDto();
    }

    // ------------------------------------------------------------- Filières

    public async Task<List<ProgramDto>> GetProgramsAsync(bool includeInactive, CancellationToken ct = default)
        => (await _db.Programs.AsNoTracking().Include(p => p.Levels).ThenInclude(pl => pl.Level)
                .Where(p => includeInactive || p.IsActive).OrderBy(p => p.Code).ToListAsync(ct))
            .Select(p => p.ToDto()).ToList();

    public async Task<ProgramDto> SaveProgramAsync(int? id, ProgramSaveRequest request, CancellationToken ct = default)
    {
        await new ProgramSaveValidator().ValidateAndThrowAsync(request, ct);
        var code = request.Code.Trim().ToUpperInvariant();
        if (await _db.Programs.AnyAsync(p => p.Code == code && p.Id != id, ct))
            throw new BusinessRuleException("CODE_EXISTANT", $"La filière « {code} » existe déjà.");
        var program = id is null
            ? new AcademicProgram()
            : await _db.Programs.Include(p => p.Levels).FirstOrDefaultAsync(p => p.Id == id, ct) ?? throw new NotFoundException("Filière introuvable.");
        program.Code = code;
        program.Name = request.Name.Trim();
        program.Description = request.Description?.Trim();
        program.Department = request.Department?.Trim();
        program.IsActive = request.IsActive;

        var levelIds = request.LevelIds.Distinct().ToList();
        if (await _db.Levels.CountAsync(l => levelIds.Contains(l.Id), ct) != levelIds.Count)
            throw new BusinessRuleException("NIVEAU_INVALIDE", "Un des niveaux sélectionnés n'existe pas.");
        foreach (var pl in program.Levels.Where(pl => !levelIds.Contains(pl.LevelId)).ToList())
            program.Levels.Remove(pl);
        foreach (var lid in levelIds.Where(l => program.Levels.All(pl => pl.LevelId != l)))
            program.Levels.Add(new ProgramLevel { LevelId = lid });

        if (id is null) _db.Programs.Add(program);
        _audit.Log(id is null ? "Création d'une filière" : "Modification d'une filière", "Program", id, code);
        await _db.SaveChangesAsync(ct);
        var saved = await _db.Programs.AsNoTracking().Include(p => p.Levels).ThenInclude(pl => pl.Level).FirstAsync(p => p.Id == program.Id, ct);
        return saved.ToDto();
    }

    // ------------------------------------------------------------- Groupes

    public async Task<List<GroupDto>> GetGroupsAsync(int? programId, int? levelId, bool includeInactive, CancellationToken ct = default)
    {
        var q = _db.Groups.AsNoTracking().Where(g => includeInactive || g.IsActive);
        if (programId is not null) q = q.Where(g => g.ProgramId == programId);
        if (levelId is not null) q = q.Where(g => g.LevelId == levelId);
        return await q.OrderBy(g => g.Program.Code).ThenBy(g => g.Level.Order).ThenBy(g => g.Name)
            .Select(g => new GroupDto
            {
                Id = g.Id, Name = g.Name, ProgramId = g.ProgramId, ProgramCode = g.Program.Code, LevelId = g.LevelId,
                LevelCode = g.Level.Code, AcademicYear = g.AcademicYear, Capacity = g.Capacity, IsActive = g.IsActive,
                StudentCount = g.Applications.Count(a => a.Status == ApplicationStatus.Valide)
            }).ToListAsync(ct);
    }

    public async Task<GroupDto> SaveGroupAsync(int? id, GroupSaveRequest request, CancellationToken ct = default)
    {
        await new GroupSaveValidator().ValidateAndThrowAsync(request, ct);
        if (!await _db.ProgramLevels.AnyAsync(pl => pl.ProgramId == request.ProgramId && pl.LevelId == request.LevelId, ct))
            throw new BusinessRuleException("NIVEAU_NON_PROPOSE", "Ce niveau n'est pas proposé par la filière choisie.");
        var name = request.Name.Trim();
        if (await _db.Groups.AnyAsync(g => g.Name == name && g.AcademicYear == request.AcademicYear && g.Id != id, ct))
            throw new BusinessRuleException("GROUPE_EXISTANT", $"Le groupe « {name} » existe déjà pour {request.AcademicYear}.");
        var group = id is null ? new AcademicGroup() : await _db.Groups.FindAsync(new object[] { id.Value }, ct)
                    ?? throw new NotFoundException("Groupe introuvable.");
        group.Name = name; group.ProgramId = request.ProgramId; group.LevelId = request.LevelId;
        group.AcademicYear = request.AcademicYear; group.Capacity = request.Capacity; group.IsActive = request.IsActive;
        if (id is null) _db.Groups.Add(group);
        _audit.Log(id is null ? "Création d'un groupe" : "Modification d'un groupe", "AcademicGroup", id, name);
        await _db.SaveChangesAsync(ct);
        return (await GetGroupsAsync(null, null, true, ct)).First(g => g.Id == group.Id);
    }

    // ------------------------------------------------------------- Périodes

    public async Task<List<PeriodDto>> GetPeriodsAsync(CancellationToken ct = default)
    {
        var now = _clock.LocalNow;
        var list = await _db.Periods.AsNoTracking().OrderByDescending(p => p.OpensAt)
            .Select(p => new { Period = p, Count = p.Applications.Count }).ToListAsync(ct);
        return list.Select(x => x.Period.ToDto(now, x.Count)).ToList();
    }

    /// <summary>Période courante : ouverte en priorité, sinon la prochaine, sinon la plus récente.</summary>
    public async Task<RegistrationPeriod?> GetCurrentPeriodEntityAsync(CancellationToken ct = default)
    {
        var now = _clock.LocalNow;
        var active = await _db.Periods.Where(p => p.IsActive).ToListAsync(ct);
        return active.Where(p => p.IsOpenAt(now)).OrderBy(p => p.ClosesAt).FirstOrDefault()
               ?? active.Where(p => p.OpensAt > now).OrderBy(p => p.OpensAt).FirstOrDefault()
               ?? active.OrderByDescending(p => p.ClosesAt).FirstOrDefault();
    }

    public async Task<PeriodDto?> GetCurrentPeriodAsync(CancellationToken ct = default)
        => (await GetCurrentPeriodEntityAsync(ct))?.ToDto(_clock.LocalNow);

    public async Task<PeriodDto> SavePeriodAsync(int? id, PeriodSaveRequest request, CancellationToken ct = default)
    {
        await new PeriodSaveValidator().ValidateAndThrowAsync(request, ct);
        var period = id is null ? new RegistrationPeriod() : await _db.Periods.FindAsync(new object[] { id.Value }, ct)
                     ?? throw new NotFoundException("Période introuvable.");
        var overlapping = await _db.Periods.Where(p => p.Id != id && p.IsActive && p.OpensAt < request.ClosesAt && request.OpensAt < p.ClosesAt).AnyAsync(ct);
        if (request.IsActive && overlapping)
            throw new BusinessRuleException("PERIODE_CHEVAUCHEMENT", "Cette période chevauche une autre période d'inscription active.");
        period.AcademicYear = request.AcademicYear.Trim(); period.Name = request.Name.Trim();
        period.OpensAt = request.OpensAt; period.ClosesAt = request.ClosesAt; period.IsActive = request.IsActive;
        if (id is null) _db.Periods.Add(period);
        _audit.Log(id is null ? "Création d'une période d'inscription" : "Modification d'une période d'inscription", "RegistrationPeriod", id,
            $"{period.Name} : {period.OpensAt:dd/MM/yyyy} → {period.ClosesAt:dd/MM/yyyy}");
        await _db.SaveChangesAsync(ct);
        return period.ToDto(_clock.LocalNow);
    }

    // ------------------------------------------------------------- Types de pièces

    public async Task<List<DocumentTypeDto>> GetDocumentTypesAsync(bool includeInactive, CancellationToken ct = default)
        => (await _db.DocumentTypes.AsNoTracking().Where(d => includeInactive || d.IsActive).OrderBy(d => d.Name).ToListAsync(ct))
            .Select(d => d.ToDto()).ToList();

    public async Task<DocumentTypeDto> SaveDocumentTypeAsync(int? id, DocumentTypeSaveRequest request, CancellationToken ct = default)
    {
        await new DocumentTypeSaveValidator().ValidateAndThrowAsync(request, ct);
        var code = request.Code.Trim().ToUpperInvariant();
        if (await _db.DocumentTypes.AnyAsync(d => d.Code == code && d.Id != id, ct))
            throw new BusinessRuleException("CODE_EXISTANT", $"Le type de pièce « {code} » existe déjà.");
        var type = id is null ? new DocumentType() : await _db.DocumentTypes.FindAsync(new object[] { id.Value }, ct)
                   ?? throw new NotFoundException("Type de pièce introuvable.");
        type.Code = code; type.Name = request.Name.Trim(); type.Description = request.Description?.Trim();
        type.AcceptedFormats = string.Join(",", request.AcceptedFormats.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(e => e.TrimStart('.').ToLowerInvariant()).Distinct());
        type.MaxSizeMb = request.MaxSizeMb; type.IsActive = request.IsActive;
        if (id is null) _db.DocumentTypes.Add(type);
        _audit.Log(id is null ? "Création d'un type de pièce" : "Modification d'un type de pièce", "DocumentType", id, code);
        await _db.SaveChangesAsync(ct);
        return type.ToDto();
    }

    // ------------------------------------------------------------- Pièces exigées par filière

    public async Task<List<RequirementDto>> GetRequirementsAsync(int programId, CancellationToken ct = default)
    {
        if (!await _db.Programs.AnyAsync(p => p.Id == programId, ct)) throw new NotFoundException("Filière introuvable.");
        var reqs = await _db.Requirements.AsNoTracking().Where(r => r.ProgramId == programId).ToListAsync(ct);
        var types = await _db.DocumentTypes.AsNoTracking().OrderBy(d => d.Name).ToListAsync(ct);
        return types.Select(t =>
        {
            var r = reqs.FirstOrDefault(x => x.DocumentTypeId == t.Id);
            return new RequirementDto
            {
                DocumentTypeId = t.Id, DocumentTypeCode = t.Code, DocumentTypeName = t.Name,
                IsRequired = r is not null, IsMandatory = r?.IsMandatory ?? true, AppliesTo = r?.AppliesTo
            };
        }).ToList();
    }

    public async Task<List<RequirementDto>> SaveRequirementsAsync(int programId, RequirementsSaveRequest request, CancellationToken ct = default)
    {
        var program = await _db.Programs.Include(p => p.Requirements).FirstOrDefaultAsync(p => p.Id == programId, ct)
                      ?? throw new NotFoundException("Filière introuvable.");
        var ids = request.Items.Select(i => i.DocumentTypeId).Distinct().ToList();
        if (await _db.DocumentTypes.CountAsync(d => ids.Contains(d.Id), ct) != ids.Count)
            throw new BusinessRuleException("TYPE_INVALIDE", "Un des types de pièce n'existe pas.");
        foreach (var r in program.Requirements.Where(r => !ids.Contains(r.DocumentTypeId)).ToList())
            program.Requirements.Remove(r);
        foreach (var item in request.Items.GroupBy(i => i.DocumentTypeId).Select(g => g.First()))
        {
            var existing = program.Requirements.FirstOrDefault(r => r.DocumentTypeId == item.DocumentTypeId);
            if (existing is null)
                program.Requirements.Add(new ProgramDocumentRequirement { DocumentTypeId = item.DocumentTypeId, IsMandatory = item.IsMandatory, AppliesTo = item.AppliesTo });
            else { existing.IsMandatory = item.IsMandatory; existing.AppliesTo = item.AppliesTo; }
        }
        _audit.Log("Modification des pièces exigées", "Program", programId, $"{program.Code} : {ids.Count} pièce(s)");
        await _db.SaveChangesAsync(ct);
        return await GetRequirementsAsync(programId, ct);
    }
}
