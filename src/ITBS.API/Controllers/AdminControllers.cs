using ITBS.API.Configuration;
using ITBS.Application.Services;
using ITBS.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ITBS.API.Controllers;

/// <summary>Gestion des dossiers d'inscription par l'administration.</summary>
[Route("api/admin"), Authorize(Policy = Policies.Staff)]
public class AdminDossiersController : ApiControllerBase
{
    private readonly AdminApplicationService _admin;
    private readonly ApplicationService _applications;
    private readonly DocumentService _documents;

    public AdminDossiersController(AdminApplicationService admin, ApplicationService applications, DocumentService documents)
    {
        _admin = admin; _applications = applications; _documents = documents;
    }

    [HttpGet("tableau-de-bord")]
    public async Task<ActionResult<AdminDashboardDto>> Dashboard(CancellationToken ct) => Ok(await _admin.GetDashboardAsync(ct));

    /// <summary>Liste filtrée et paginée des dossiers (état, filière, niveau, dates, recherche nom/CIN).</summary>
    [HttpGet("dossiers")]
    public async Task<ActionResult<PagedResult<ApplicationListItemDto>>> List([FromQuery] ApplicationQuery query, CancellationToken ct)
        => Ok(await _admin.ListAsync(query, ct));

    /// <summary>Ouvre un dossier (passage automatique « Soumis » → « En vérification »).</summary>
    [HttpGet("dossiers/{id:int}")]
    public async Task<ActionResult<ApplicationDto>> Open(int id, CancellationToken ct) => Ok(await _admin.OpenAsync(id, ct));

    /// <summary>Raisons empêchant la validation (pièces non acceptées).</summary>
    [HttpGet("dossiers/{id:int}/blocages")]
    public async Task<ActionResult<List<string>>> Blockers(int id, CancellationToken ct) => Ok(await _admin.GetApprovalBlockersAsync(id, ct));

    /// <summary>Valider, rejeter (commentaire obligatoire) ou demander un complément.</summary>
    [HttpPost("dossiers/{id:int}/decision")]
    public async Task<ActionResult<ApplicationDto>> Decide(int id, DecisionRequest request, CancellationToken ct)
        => Ok(await _admin.DecideAsync(UserId, id, request, ct));

    [HttpGet("dossiers/{id:int}/historique")]
    public async Task<ActionResult<List<HistoryEntryDto>>> History(int id, CancellationToken ct) => Ok(await _applications.GetHistoryAsync(id, ct));

    [HttpGet("dossiers/{id:int}/attestation"), Produces("application/pdf")]
    public async Task<IActionResult> Certificate(int id, CancellationToken ct)
    {
        var file = await _admin.GetCertificateAsync(UserId, Role, id, ct);
        return PrivateFile(file.Content, file.ContentType, file.FileName);
    }

    /// <summary>Accepter ou refuser une pièce (motif obligatoire en cas de refus).</summary>
    [HttpPatch("documents/{id:int}")]
    public async Task<IActionResult> Review(int id, ReviewDocumentRequest request, CancellationToken ct)
    {
        var doc = await _documents.ReviewAsync(UserId, id, request, ct);
        return Ok(await _admin.OpenAsync(doc.ApplicationId, ct));
    }

    /// <summary>Export CSV (compatible Excel) des inscrits validés.</summary>
    [HttpGet("export/inscrits.csv"), Produces("text/csv")]
    public async Task<IActionResult> Export([FromQuery] int? periodeId, [FromQuery] int? filiereId, CancellationToken ct)
    {
        var bytes = await _admin.ExportApprovedCsvAsync(periodeId, filiereId, ct);
        return PrivateFile(bytes, "text/csv; charset=utf-8", $"inscrits_valides_{DateTime.Now:yyyyMMdd}.csv");
    }
}

/// <summary>Paramétrage : filières, niveaux, groupes, périodes, pièces exigées, paramètres système.</summary>
[Route("api/admin/parametrage"), Authorize(Policy = Policies.Staff)]
public class SettingsController : ApiControllerBase
{
    private readonly ReferenceDataService _reference;
    private readonly SettingsService _settings;

    public SettingsController(ReferenceDataService reference, SettingsService settings)
    {
        _reference = reference; _settings = settings;
    }

    [HttpGet("filieres")] public async Task<ActionResult<List<ProgramDto>>> Programs(CancellationToken ct) => Ok(await _reference.GetProgramsAsync(true, ct));
    [HttpPost("filieres")] public async Task<ActionResult<ProgramDto>> CreateProgram(ProgramSaveRequest r, CancellationToken ct) => Ok(await _reference.SaveProgramAsync(null, r, ct));
    [HttpPut("filieres/{id:int}")] public async Task<ActionResult<ProgramDto>> UpdateProgram(int id, ProgramSaveRequest r, CancellationToken ct) => Ok(await _reference.SaveProgramAsync(id, r, ct));

    [HttpGet("filieres/{id:int}/pieces")] public async Task<ActionResult<List<RequirementDto>>> Requirements(int id, CancellationToken ct) => Ok(await _reference.GetRequirementsAsync(id, ct));
    [HttpPut("filieres/{id:int}/pieces")] public async Task<ActionResult<List<RequirementDto>>> SaveRequirements(int id, RequirementsSaveRequest r, CancellationToken ct) => Ok(await _reference.SaveRequirementsAsync(id, r, ct));

    [HttpGet("niveaux")] public async Task<ActionResult<List<LevelDto>>> Levels(CancellationToken ct) => Ok(await _reference.GetLevelsAsync(true, ct));
    [HttpPost("niveaux")] public async Task<ActionResult<LevelDto>> CreateLevel(LevelSaveRequest r, CancellationToken ct) => Ok(await _reference.SaveLevelAsync(null, r, ct));
    [HttpPut("niveaux/{id:int}")] public async Task<ActionResult<LevelDto>> UpdateLevel(int id, LevelSaveRequest r, CancellationToken ct) => Ok(await _reference.SaveLevelAsync(id, r, ct));

    [HttpGet("groupes")] public async Task<ActionResult<List<GroupDto>>> Groups(CancellationToken ct) => Ok(await _reference.GetGroupsAsync(null, null, true, ct));
    [HttpPost("groupes")] public async Task<ActionResult<GroupDto>> CreateGroup(GroupSaveRequest r, CancellationToken ct) => Ok(await _reference.SaveGroupAsync(null, r, ct));
    [HttpPut("groupes/{id:int}")] public async Task<ActionResult<GroupDto>> UpdateGroup(int id, GroupSaveRequest r, CancellationToken ct) => Ok(await _reference.SaveGroupAsync(id, r, ct));

    [HttpGet("periodes")] public async Task<ActionResult<List<PeriodDto>>> Periods(CancellationToken ct) => Ok(await _reference.GetPeriodsAsync(ct));
    [HttpPost("periodes")] public async Task<ActionResult<PeriodDto>> CreatePeriod(PeriodSaveRequest r, CancellationToken ct) => Ok(await _reference.SavePeriodAsync(null, r, ct));
    [HttpPut("periodes/{id:int}")] public async Task<ActionResult<PeriodDto>> UpdatePeriod(int id, PeriodSaveRequest r, CancellationToken ct) => Ok(await _reference.SavePeriodAsync(id, r, ct));

    [HttpGet("types-pieces")] public async Task<ActionResult<List<DocumentTypeDto>>> DocumentTypes(CancellationToken ct) => Ok(await _reference.GetDocumentTypesAsync(true, ct));
    [HttpPost("types-pieces")] public async Task<ActionResult<DocumentTypeDto>> CreateDocumentType(DocumentTypeSaveRequest r, CancellationToken ct) => Ok(await _reference.SaveDocumentTypeAsync(null, r, ct));
    [HttpPut("types-pieces/{id:int}")] public async Task<ActionResult<DocumentTypeDto>> UpdateDocumentType(int id, DocumentTypeSaveRequest r, CancellationToken ct) => Ok(await _reference.SaveDocumentTypeAsync(id, r, ct));

    [HttpGet("systeme")] public async Task<ActionResult<SystemSettingsDto>> System(CancellationToken ct) => Ok(await _settings.GetAsync(ct));

    /// <summary>Paramètres système (délai RG4, tailles, qualité des scans…) : super-administrateur uniquement.</summary>
    [HttpPut("systeme"), Authorize(Policy = Policies.SuperAdmin)]
    public async Task<ActionResult<SystemSettingsDto>> SaveSystem(SystemSettingsDto dto, CancellationToken ct)
        => Ok(await _settings.SaveAsync(dto, ct));
}

/// <summary>Comptes du personnel (super-administrateur).</summary>
[Route("api/superadmin/utilisateurs"), Authorize(Policy = Policies.SuperAdmin)]
public class UsersController : ApiControllerBase
{
    private readonly UserAdminService _users;
    public UsersController(UserAdminService users) => _users = users;

    [HttpGet] public async Task<ActionResult<List<UserListItemDto>>> List([FromQuery] UserQuery query, CancellationToken ct) => Ok(await _users.ListAsync(query, ct));
    [HttpPost] public async Task<ActionResult<UserListItemDto>> Create(StaffUserSaveRequest r, CancellationToken ct) => Ok(await _users.CreateAsync(r, ct));
    [HttpPut("{id:int}")] public async Task<ActionResult<UserListItemDto>> Update(int id, StaffUserSaveRequest r, CancellationToken ct) => Ok(await _users.UpdateAsync(UserId, id, r, ct));
    [HttpPost("{id:int}/activation")] public async Task<ActionResult<UserListItemDto>> Activation(int id, ActivationRequest r, CancellationToken ct) => Ok(await _users.SetActiveAsync(UserId, id, r.IsActive, ct));
}
