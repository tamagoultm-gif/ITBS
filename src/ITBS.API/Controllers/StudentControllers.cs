using ITBS.API.Configuration;
using ITBS.Application.Services;
using ITBS.Contracts;
using ITBS.Domain.Rules;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ITBS.API.Controllers;

/// <summary>Dossier d'inscription de l'étudiant connecté.</summary>
[Route("api/dossiers"), Authorize(Policy = Policies.Student)]
public class DossiersController : ApiControllerBase
{
    private readonly ApplicationService _applications;
    private readonly DocumentService _documents;
    private readonly AdminApplicationService _admin;

    public DossiersController(ApplicationService applications, DocumentService documents, AdminApplicationService admin)
    {
        _applications = applications; _documents = documents; _admin = admin;
    }

    /// <summary>Tous mes dossiers (historique des inscriptions).</summary>
    [HttpGet]
    public async Task<ActionResult<List<ApplicationListItemDto>>> List(CancellationToken ct)
        => Ok(await _applications.GetMyApplicationsAsync(UserId, ct));

    /// <summary>Dossier de la période courante (204 si aucun).</summary>
    [HttpGet("courant")]
    public async Task<ActionResult<ApplicationDto>> Current(CancellationToken ct)
    {
        var dto = await _applications.GetCurrentAsync(UserId, ct);
        return dto is null ? NoContent() : Ok(dto);
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<ApplicationDto>> Get(int id, CancellationToken ct) => Ok(await _applications.GetMineAsync(UserId, id, ct));

    /// <summary>Crée un dossier (brouillon) pour la période d'inscription courante.</summary>
    [HttpPost]
    public async Task<ActionResult<ApplicationDto>> Create(CreateApplicationRequest request, CancellationToken ct)
    {
        var dto = await _applications.CreateAsync(UserId, request, ct);
        return CreatedAtAction(nameof(Get), new { id = dto.Id }, dto);
    }

    /// <summary>Met à jour le formulaire (sauvegarde du brouillon).</summary>
    [HttpPut("{id:int}")]
    public async Task<ActionResult<ApplicationDto>> Update(int id, UpdateApplicationRequest request, CancellationToken ct)
        => Ok(await _applications.UpdateAsync(UserId, id, request, ct));

    /// <summary>Envoie une pièce (PDF, JPG, PNG) pour un type de pièce exigé. Remplace la version précédente.</summary>
    [HttpPost("{id:int}/documents"), RequestSizeLimit(25 * 1024 * 1024)]
    [Consumes("multipart/form-data")]
    public async Task<ActionResult<ApplicationDto>> Upload(int id, [FromForm] int documentTypeId, IFormFile file, CancellationToken ct)
    {
        if (file is null || file.Length == 0) throw new BusinessRuleException("FICHIER_VIDE", "Aucun fichier reçu.");
        await using var stream = file.OpenReadStream();
        using var ms = new MemoryStream();
        await stream.CopyToAsync(ms, ct);
        return Ok(await _documents.UploadAsync(UserId, id, documentTypeId, file.FileName, ms.ToArray(), ct));
    }

    [HttpDelete("{id:int}/documents/{documentId:int}")]
    public async Task<ActionResult<ApplicationDto>> DeleteDocument(int id, int documentId, CancellationToken ct)
        => Ok(await _documents.DeleteAsync(UserId, id, documentId, ct));

    /// <summary>Soumission définitive (ou resoumission après complément).</summary>
    [HttpPost("{id:int}/soumettre")]
    public async Task<ActionResult<ApplicationDto>> Submit(int id, SubmitApplicationRequest request, CancellationToken ct)
        => Ok(await _applications.SubmitAsync(UserId, id, request, ct));

    [HttpGet("{id:int}/historique")]
    public async Task<ActionResult<List<HistoryEntryDto>>> History(int id, CancellationToken ct)
    {
        await _applications.GetMineAsync(UserId, id, ct); // contrôle de propriété
        return Ok(await _applications.GetHistoryAsync(id, ct));
    }

    /// <summary>Attestation d'inscription PDF avec QR code (dossier validé uniquement).</summary>
    [HttpGet("{id:int}/attestation"), Produces("application/pdf")]
    public async Task<IActionResult> Certificate(int id, CancellationToken ct)
    {
        var file = await _admin.GetCertificateAsync(UserId, Role, id, ct);
        return PrivateFile(file.Content, file.ContentType, file.FileName);
    }
}

[Route("api/etudiant"), Authorize(Policy = Policies.Student)]
public class StudentDashboardController : ApiControllerBase
{
    private readonly DashboardService _dashboard;
    public StudentDashboardController(DashboardService dashboard) => _dashboard = dashboard;

    [HttpGet("tableau-de-bord")]
    public async Task<ActionResult<StudentDashboardDto>> Dashboard(CancellationToken ct) => Ok(await _dashboard.GetStudentAsync(UserId, ct));
}

/// <summary>Accès sécurisé au contenu des pièces : étudiant propriétaire ou administration uniquement.</summary>
[Route("api/documents"), Authorize(Policy = Policies.StudentOrStaff)]
public class DocumentsController : ApiControllerBase
{
    private readonly DocumentService _documents;
    public DocumentsController(DocumentService documents) => _documents = documents;

    [HttpGet("{id:int}/contenu")]
    public async Task<IActionResult> Content(int id, CancellationToken ct)
    {
        var file = await _documents.GetContentAsync(UserId, Role, id, ct);
        return PrivateFile(file.Content, file.ContentType, file.FileName, inline: true);
    }
}

/// <summary>Données de référence nécessaires aux formulaires (filières, niveaux, groupes, période).</summary>
[Route("api/reference"), Authorize]
public class ReferenceController : ApiControllerBase
{
    private readonly ReferenceDataService _reference;
    private readonly SettingsService _settings;
    public ReferenceController(ReferenceDataService reference, SettingsService settings)
    {
        _reference = reference;
        _settings = settings;
    }

    /// <summary>Seuils de qualité utilisés par l'outil de capture (webcam / scanner) avant l'envoi d'une pièce.</summary>
    [HttpGet("qualite-image")]
    public async Task<ActionResult<ImageQualitySettingsDto>> ImageQuality(CancellationToken ct)
    {
        var s = await _settings.GetAsync(ct);
        return Ok(new ImageQualitySettingsDto
        {
            MinImageWidth = s.MinImageWidth, MinImageHeight = s.MinImageHeight, BlurThreshold = s.BlurThreshold,
            DarknessThreshold = s.DarknessThreshold, MaxUploadSizeMb = s.MaxUploadSizeMb
        });
    }

    [HttpGet("filieres")]
    public async Task<ActionResult<List<ProgramDto>>> Programs(CancellationToken ct) => Ok(await _reference.GetProgramsAsync(false, ct));

    [HttpGet("niveaux")]
    public async Task<ActionResult<List<LevelDto>>> Levels(CancellationToken ct) => Ok(await _reference.GetLevelsAsync(false, ct));

    [HttpGet("groupes")]
    public async Task<ActionResult<List<GroupDto>>> Groups([FromQuery] int? filiereId, [FromQuery] int? niveauId, CancellationToken ct)
        => Ok(await _reference.GetGroupsAsync(filiereId, niveauId, false, ct));

    [HttpGet("periode-courante")]
    public async Task<ActionResult<PeriodDto>> CurrentPeriod(CancellationToken ct)
    {
        var p = await _reference.GetCurrentPeriodAsync(ct);
        return p is null ? NoContent() : Ok(p);
    }

    [HttpGet("filieres/{id:int}/pieces")]
    public async Task<ActionResult<List<RequirementDto>>> Requirements(int id, CancellationToken ct)
        => Ok((await _reference.GetRequirementsAsync(id, ct)).Where(r => r.IsRequired).ToList());
}
