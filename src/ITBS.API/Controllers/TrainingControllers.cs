using System.Net;
using ITBS.API.Configuration;
using ITBS.Application.Services;
using ITBS.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ITBS.API.Controllers;

/// <summary>Demandes de formation : création et suivi par l'enseignant, consultation par l'administration.</summary>
[Route("api/formations/demandes"), Authorize(Policy = Policies.TeacherOrStaff)]
public class TrainingRequestsController : ApiControllerBase
{
    private readonly TrainingService _training;
    public TrainingRequestsController(TrainingService training) => _training = training;

    /// <summary>Liste de mes demandes (enseignant) ou de toutes les demandes (administration).</summary>
    [HttpGet]
    public async Task<ActionResult<List<TrainingRequestDto>>> List([FromQuery] TrainingRequestQuery query, CancellationToken ct)
        => Ok(await _training.ListAsync(UserId, Role, query, ct));

    [HttpGet("{id:int}")]
    public async Task<ActionResult<TrainingRequestDto>> Get(int id, CancellationToken ct) => Ok(await _training.GetAsync(UserId, Role, id, ct));

    /// <summary>Nouvelle demande (RG4 : délai minimum, RG3 : disponibilité de l'enseignant).</summary>
    [HttpPost, Authorize(Policy = Policies.Teacher)]
    public async Task<ActionResult<TrainingRequestDto>> Create(TrainingRequestSaveRequest request, CancellationToken ct)
    {
        var dto = await _training.CreateAsync(UserId, request, ct);
        return CreatedAtAction(nameof(Get), new { id = dto.Id }, dto);
    }

    /// <summary>Modifier une demande non traitée.</summary>
    [HttpPut("{id:int}"), Authorize(Policy = Policies.Teacher)]
    public async Task<ActionResult<TrainingRequestDto>> Update(int id, TrainingRequestSaveRequest request, CancellationToken ct)
        => Ok(await _training.UpdateAsync(UserId, id, request, ct));

    [HttpPost("{id:int}/annuler"), Authorize(Policy = Policies.Teacher)]
    public async Task<ActionResult<TrainingRequestDto>> Cancel(int id, ReasonRequest request, CancellationToken ct)
        => Ok(await _training.CancelAsync(UserId, id, request, ct));

    /// <summary>Accepter ou refuser le créneau proposé par l'administration.</summary>
    [HttpPost("{id:int}/reponse-proposition"), Authorize(Policy = Policies.Teacher)]
    public async Task<ActionResult<TrainingRequestDto>> Respond(int id, RespondProposalRequest request, CancellationToken ct)
        => Ok(await _training.RespondToProposalAsync(UserId, id, request, ct));

    /// <summary>Demander l'annulation d'une formation déjà planifiée.</summary>
    [HttpPost("{id:int}/demande-annulation"), Authorize(Policy = Policies.Teacher)]
    public async Task<ActionResult<TrainingRequestDto>> RequestCancellation(int id, ReasonRequest request, CancellationToken ct)
        => Ok(await _training.RequestCancellationAsync(UserId, id, request, ct));
}

[Route("api/enseignant"), Authorize(Policy = Policies.Teacher)]
public class TeacherDashboardController : ApiControllerBase
{
    private readonly DashboardService _dashboard;
    public TeacherDashboardController(DashboardService dashboard) => _dashboard = dashboard;

    [HttpGet("tableau-de-bord")]
    public async Task<ActionResult<TeacherDashboardDto>> Dashboard(CancellationToken ct) => Ok(await _dashboard.GetTeacherAsync(UserId, ct));
}

/// <summary>Traitement des demandes par l'administration, gestion des séances (report, annulation).</summary>
[Route("api/admin/formations"), Authorize(Policy = Policies.Staff)]
public class AdminTrainingController : ApiControllerBase
{
    private readonly TrainingService _training;
    public AdminTrainingController(TrainingService training) => _training = training;

    /// <summary>Salles libres et conflits pour chaque créneau de la demande.</summary>
    [HttpGet("demandes/{id:int}/disponibilites")]
    public async Task<ActionResult<RequestAvailabilityDto>> Availability(int id, CancellationToken ct) => Ok(await _training.GetAvailabilityAsync(id, ct));

    /// <summary>Accepter en affectant une salle (revérification RG1/RG2/RG3 en transaction – RG6).</summary>
    [HttpPost("demandes/{id:int}/accepter")]
    public async Task<ActionResult<TrainingRequestDto>> Accept(int id, AcceptTrainingRequest request, CancellationToken ct)
        => Ok(await _training.AcceptAsync(UserId, id, request, ct));

    [HttpPost("demandes/{id:int}/proposer-creneau")]
    public async Task<ActionResult<TrainingRequestDto>> Propose(int id, ProposeSlotRequest request, CancellationToken ct)
        => Ok(await _training.ProposeSlotAsync(UserId, id, request, ct));

    [HttpPost("demandes/{id:int}/refuser")]
    public async Task<ActionResult<TrainingRequestDto>> Refuse(int id, ReasonRequest request, CancellationToken ct)
        => Ok(await _training.RefuseAsync(UserId, id, request, ct));

    [HttpGet("seances")]
    public async Task<ActionResult<List<TrainingSessionDto>>> Sessions([FromQuery] DateTime? du, [FromQuery] DateTime? au, [FromQuery] TrainingSessionStatus? etat, CancellationToken ct)
        => Ok(await _training.ListSessionsAsync(du, au, etat, ct));

    [HttpPost("seances/{id:int}/reporter")]
    public async Task<ActionResult<TrainingSessionDto>> Reschedule(int id, RescheduleSessionRequest request, CancellationToken ct)
        => Ok(await _training.RescheduleAsync(UserId, id, request, ct));

    [HttpPost("seances/{id:int}/annuler")]
    public async Task<ActionResult<TrainingSessionDto>> CancelSession(int id, ReasonRequest request, CancellationToken ct)
        => Ok(await _training.CancelSessionAsync(UserId, id, request, ct));
}

/// <summary>Salles : gestion, recherche de salles libres, planning d'occupation.</summary>
[Route("api/admin/salles"), Authorize(Policy = Policies.Staff)]
public class ClassroomsController : ApiControllerBase
{
    private readonly ClassroomService _rooms;
    private readonly AvailabilityService _availability;

    public ClassroomsController(ClassroomService rooms, AvailabilityService availability)
    {
        _rooms = rooms; _availability = availability;
    }

    [HttpGet]
    public async Task<ActionResult<List<ClassroomDto>>> List([FromQuery] bool inactives = true, [FromQuery] string? recherche = null, [FromQuery] ClassroomType? type = null, CancellationToken ct = default)
        => Ok(await _rooms.ListAsync(inactives, recherche, type, ct));

    [HttpGet("{id:int}")] public async Task<ActionResult<ClassroomDto>> Get(int id, CancellationToken ct) => Ok(await _rooms.GetAsync(id, ct));
    [HttpPost] public async Task<ActionResult<ClassroomDto>> Create(ClassroomSaveRequest r, CancellationToken ct) => Ok(await _rooms.SaveAsync(null, r, ct));
    [HttpPut("{id:int}")] public async Task<ActionResult<ClassroomDto>> Update(int id, ClassroomSaveRequest r, CancellationToken ct) => Ok(await _rooms.SaveAsync(id, r, ct));

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        await _rooms.DeleteAsync(id, ct);
        return NoContent();
    }

    [HttpPost("{id:int}/indisponibilites")]
    public async Task<ActionResult<ClassroomDto>> AddUnavailability(int id, UnavailablePeriodSaveRequest r, CancellationToken ct) => Ok(await _rooms.AddUnavailabilityAsync(id, r, ct));

    [HttpDelete("{id:int}/indisponibilites/{periodId:int}")]
    public async Task<ActionResult<ClassroomDto>> RemoveUnavailability(int id, int periodId, CancellationToken ct) => Ok(await _rooms.RemoveUnavailabilityAsync(id, periodId, ct));

    /// <summary>Salles libres sur un créneau (capacité et équipements).</summary>
    [HttpGet("disponibles")]
    public async Task<ActionResult<List<ClassroomDto>>> Available([FromQuery] DateTime debut, [FromQuery] DateTime fin, [FromQuery] int capacite = 1,
        [FromQuery] bool projecteur = false, [FromQuery] bool ordinateurs = false, [FromQuery] bool internet = false, [FromQuery] ClassroomType? type = null,
        [FromQuery] int? exclureSeanceId = null, CancellationToken ct = default)
        => Ok(await _availability.FindAvailableRoomsAsync(new AvailableRoomsQuery
        {
            Start = debut, End = fin, Capacity = capacite, NeedsProjector = projecteur, NeedsComputers = ordinateurs, NeedsInternet = internet,
            Type = type, ExcludeSessionId = exclureSeanceId
        }, ct));

    [HttpGet("occupation")]
    public async Task<ActionResult<List<RoomOccupancyDto>>> Occupancy([FromQuery] DateTime du, [FromQuery] DateTime au, CancellationToken ct)
        => Ok(await _rooms.GetOccupancyAsync(du, au, ct));
}

/// <summary>Calendrier de l'utilisateur connecté (calculé, jamais dupliqué) et export iCalendar.</summary>
[Route("api/calendrier"), Authorize]
public class CalendarController : ApiControllerBase
{
    private readonly CalendarService _calendar;
    public CalendarController(CalendarService calendar) => _calendar = calendar;

    [HttpGet]
    public async Task<ActionResult<List<CalendarEventDto>>> Get([FromQuery] DateTime? du, [FromQuery] DateTime? au, CancellationToken ct)
    {
        // Par défaut : du début du mois courant à la fin du mois suivant.
        var from = du ?? new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        var to = au ?? from.AddMonths(2);
        return Ok(await _calendar.GetEventsAsync(UserId, Role, from, to, true, ct));
    }

    [HttpGet("export.ics"), Produces("text/calendar")]
    public async Task<IActionResult> Export([FromQuery] DateTime? du, [FromQuery] DateTime? au, CancellationToken ct)
    {
        var from = du ?? DateTime.Today.AddMonths(-1);
        var to = au ?? DateTime.Today.AddMonths(6);
        var bytes = await _calendar.ExportIcsAsync(UserId, Role, from, to, ct);
        return PrivateFile(bytes, "text/calendar; charset=utf-8", "itbs-formations.ics");
    }
}

[Route("api/notifications"), Authorize]
public class NotificationsController : ApiControllerBase
{
    private readonly NotificationQueryService _notifications;
    public NotificationsController(NotificationQueryService notifications) => _notifications = notifications;

    [HttpGet]
    public async Task<ActionResult<NotificationSummaryDto>> List([FromQuery] bool nonLues = false, [FromQuery] int nombre = 100, CancellationToken ct = default)
        => Ok(await _notifications.ListAsync(UserId, nonLues, nombre, ct));

    [HttpGet("non-lues")]
    public async Task<ActionResult<int>> UnreadCount(CancellationToken ct) => Ok(await _notifications.UnreadCountAsync(UserId, ct));

    [HttpPost("{id:int}/lue")]
    public async Task<IActionResult> MarkRead(int id, CancellationToken ct)
    {
        await _notifications.MarkReadAsync(UserId, id, ct);
        return NoContent();
    }

    [HttpPost("tout-lu")]
    public async Task<ActionResult<int>> MarkAllRead(CancellationToken ct) => Ok(await _notifications.MarkAllReadAsync(UserId, ct));

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        await _notifications.DeleteAsync(UserId, id, ct);
        return NoContent();
    }
}

/// <summary>Vérification publique d'une attestation (cible du QR code). Données minimales.</summary>
[Route("api/public"), AllowAnonymous]
public class PublicController : ApiControllerBase
{
    private readonly AdminApplicationService _admin;
    public PublicController(AdminApplicationService admin) => _admin = admin;

    [HttpGet("attestations/{code}"), Produces("text/html")]
    public async Task<ContentResult> Verify(string code, CancellationToken ct)
    {
        var r = await _admin.VerifyCertificateAsync(code, ct);
        string E(string? v) => WebUtility.HtmlEncode(v ?? "");
        var body = r.IsValid
            ? $"<div class='ok'>✔ Attestation authentique</div><p><b>{E(r.StudentName)}</b><br/>Matricule : {E(r.RegistrationNumber)}<br/>{E(r.Program)} – {E(r.Level)}<br/>Année universitaire {E(r.AcademicYear)}</p>"
            : "<div class='ko'>✖ Attestation introuvable ou non valide</div><p>Ce code ne correspond à aucune inscription validée.</p>";
        var html = $$"""
            <!DOCTYPE html><html lang="fr"><head><meta charset="utf-8"/><meta name="viewport" content="width=device-width,initial-scale=1"/>
            <title>ITBS – Vérification d'attestation</title>
            <style>body{font-family:Segoe UI,Arial,sans-serif;background:#f4f6fb;margin:0;padding:24px;color:#0f172a}
            .card{max-width:460px;margin:40px auto;background:#fff;border-radius:16px;border:1px solid #e2e8f0;overflow:hidden}
            .head{background:#0b1f4b;color:#fff;padding:18px 24px;font-weight:600;font-size:18px}.content{padding:24px;line-height:1.6}
            .ok{color:#15803d;font-weight:600;font-size:18px}.ko{color:#b91c1c;font-weight:600;font-size:18px}</style></head>
            <body><div class="card"><div class="head">ITBS – Vérification d'attestation</div><div class="content">{{body}}</div></div></body></html>
            """;
        Response.Headers.CacheControl = "no-store";
        return new ContentResult { Content = html, ContentType = "text/html; charset=utf-8", StatusCode = r.IsValid ? 200 : 404 };
    }
}
