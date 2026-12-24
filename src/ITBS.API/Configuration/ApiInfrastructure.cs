using System.Security.Claims;
using FluentValidation;
using ITBS.Application.Abstractions;
using ITBS.Contracts;
using ITBS.Domain.Rules;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ITBS.API.Configuration;

public static class Policies
{
    public const string Student = "Etudiant";
    public const string Teacher = "Enseignant";
    public const string Staff = "Administration";
    public const string SuperAdmin = "SuperAdministration";
    public const string StudentOrStaff = "EtudiantOuAdministration";
    public const string TeacherOrStaff = "EnseignantOuAdministration";
}

/// <summary>Utilisateur courant lu depuis le jeton JWT.</summary>
public class HttpCurrentUser : ICurrentUser
{
    private readonly IHttpContextAccessor _accessor;
    public HttpCurrentUser(IHttpContextAccessor accessor) => _accessor = accessor;

    private ClaimsPrincipal? Principal => _accessor.HttpContext?.User;

    public int? UserId => int.TryParse(Principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    public UserRole? Role => Enum.TryParse<UserRole>(Principal?.FindFirstValue(ClaimTypes.Role), out var r) ? r : null;
}

/// <summary>
/// Traduit les exceptions en réponses ProblemDetails (messages en français).
/// Les erreurs inattendues sont journalisées sans données sensibles et renvoyées comme erreur 500 générique.
/// </summary>
public class ExceptionHandlingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<ExceptionHandlingMiddleware> _logger;

    public ExceptionHandlingMiddleware(RequestDelegate next, ILogger<ExceptionHandlingMiddleware> logger)
    {
        _next = next; _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (Exception ex) when (!context.Response.HasStarted)
        {
            var (status, title, detail, code, errors) = Map(ex);
            if (status >= 500)
                _logger.LogError(ex, "Erreur non gérée sur {Method} {Path}", context.Request.Method, context.Request.Path);
            else if (status == 401)
                _logger.LogWarning(ex, "Accès non authentifié sur {Path}", context.Request.Path);
            else
                _logger.LogInformation("Requête refusée ({Status}) sur {Path} : {Code}", status, context.Request.Path, code);

            var problem = new ProblemDetails { Status = status, Title = title, Detail = detail, Instance = context.Request.Path };
            if (code is not null) problem.Extensions["code"] = code;
            if (errors is not null) problem.Extensions["errors"] = errors;
            problem.Extensions["traceId"] = context.TraceIdentifier;
            context.Response.StatusCode = status;
            await context.Response.WriteAsJsonAsync(problem, (System.Text.Json.JsonSerializerOptions?)null, "application/problem+json; charset=utf-8");
        }
    }

    private static (int, string, string, string?, Dictionary<string, string[]>?) Map(Exception ex) => ex switch
    {
        ValidationException v => (400, "Données invalides",
            v.Errors.FirstOrDefault()?.ErrorMessage ?? "Certaines informations sont invalides.", "VALIDATION",
            v.Errors.GroupBy(e => e.PropertyName).ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).Distinct().ToArray())),
        BusinessRuleException b => (b.Code is "RG1_SALLE_OCCUPEE" or "RG3_CONFLIT" or "DEMANDE_DEJA_TRAITEE" ? 409 : 422,
            "Opération impossible", b.Message, b.Code, null),
        NotFoundException n => (404, "Introuvable", n.Message, "INTROUVABLE", null),
        ForbiddenException f => (403, "Accès refusé", f.Message, "ACCES_REFUSE", null),
        UnauthorizedAccessException => (401, "Authentification requise", "Votre session a expiré. Reconnectez-vous.", "NON_AUTHENTIFIE", null),
        DbUpdateConcurrencyException => (409, "Conflit de mise à jour",
            "Ces données ont été modifiées par un autre utilisateur. Actualisez puis réessayez.", "CONCURRENCE", null),
        DbUpdateException => (409, "Enregistrement impossible",
            "L'enregistrement a été refusé par la base de données (doublon ou donnée liée). Actualisez puis réessayez.", "BASE_DE_DONNEES", null),
        TimeoutException t => (503, "Service occupé", t.Message, "OCCUPE", null),
        FileNotFoundException => (404, "Fichier introuvable", "Le fichier demandé est introuvable sur le serveur.", "FICHIER_INTROUVABLE", null),
        BadHttpRequestException bad => (bad.StatusCode, "Requête invalide",
            bad.StatusCode == 413 ? "Le fichier envoyé est trop volumineux." : "La requête est invalide.", "REQUETE_INVALIDE", null),
        _ => (500, "Erreur interne", "Une erreur inattendue est survenue. Elle a été enregistrée ; réessayez plus tard.", "ERREUR_INTERNE", null)
    };
}
