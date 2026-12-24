using ITBS.Contracts;
using ITBS.Domain.Entities;

namespace ITBS.Domain.Rules;

/// <summary>Violation d'une règle de gestion : renvoyée au client avec un message français (HTTP 409/422).</summary>
public class BusinessRuleException : Exception
{
    public string Code { get; }
    public BusinessRuleException(string code, string message) : base(message) => Code = code;
}

public class NotFoundException : Exception
{
    public NotFoundException(string message) : base(message) { }
}

public class ForbiddenException : Exception
{
    public ForbiddenException(string message = "Vous n'avez pas accès à cette ressource.") : base(message) { }
}

/// <summary>Règles sur les intervalles de temps (base de RG1 et RG3).</summary>
public static class TimeRange
{
    /// <summary>Deux créneaux [aStart, aEnd[ et [bStart, bEnd[ se chevauchent. Des créneaux bout à bout ne se chevauchent pas.</summary>
    public static bool Overlaps(DateTime aStart, DateTime aEnd, DateTime bStart, DateTime bEnd)
        => aStart < bEnd && bStart < aEnd;

    public static void EnsureValid(DateTime start, DateTime end)
    {
        if (end <= start)
            throw new BusinessRuleException("CRENEAU_INVALIDE", "L'heure de fin doit être postérieure à l'heure de début.");
    }
}

/// <summary>Règles du dossier d'inscription (§5.3).</summary>
public static class ApplicationRules
{
    private static readonly Dictionary<ApplicationStatus, ApplicationStatus[]> Transitions = new()
    {
        [ApplicationStatus.Brouillon] = new[] { ApplicationStatus.Soumis },
        [ApplicationStatus.Soumis] = new[] { ApplicationStatus.EnVerification, ApplicationStatus.ComplementDemande, ApplicationStatus.Rejete, ApplicationStatus.Valide },
        [ApplicationStatus.EnVerification] = new[] { ApplicationStatus.Valide, ApplicationStatus.ComplementDemande, ApplicationStatus.Rejete },
        [ApplicationStatus.ComplementDemande] = new[] { ApplicationStatus.Soumis, ApplicationStatus.Rejete },
        [ApplicationStatus.Valide] = Array.Empty<ApplicationStatus>(),
        [ApplicationStatus.Rejete] = Array.Empty<ApplicationStatus>()
    };

    public static bool CanTransition(ApplicationStatus from, ApplicationStatus to)
        => Transitions.TryGetValue(from, out var next) && next.Contains(to);

    public static void EnsureTransition(ApplicationStatus from, ApplicationStatus to)
    {
        if (!CanTransition(from, to))
            throw new BusinessRuleException("TRANSITION_INTERDITE",
                $"Le dossier ne peut pas passer de « {from.ToLabel()} » à « {to.ToLabel()} ».");
    }

    /// <summary>L'étudiant peut modifier son formulaire et ses pièces.</summary>
    public static bool StudentCanEdit(ApplicationStatus status)
        => status is ApplicationStatus.Brouillon or ApplicationStatus.ComplementDemande;

    /// <summary>L'administration peut examiner les pièces.</summary>
    public static bool AdminCanReview(ApplicationStatus status)
        => status is ApplicationStatus.Soumis or ApplicationStatus.EnVerification or ApplicationStatus.ComplementDemande;

    /// <summary>
    /// État de chaque pièce exigée : Manquante si aucune version courante n'a été envoyée.
    /// </summary>
    public static DocumentStatus StatusOf(int documentTypeId, IEnumerable<ApplicationDocument> documents)
    {
        var current = documents.FirstOrDefault(d => d.DocumentTypeId == documentTypeId && d.IsCurrent);
        return current?.Status ?? DocumentStatus.Manquante;
    }

    /// <summary>
    /// Règle métier centrale : un dossier n'est validable que si toutes les pièces obligatoires
    /// sont acceptées et qu'aucune pièce envoyée n'est refusée ou en attente d'examen.
    /// </summary>
    public static IReadOnlyList<string> ApprovalBlockers(
        IEnumerable<ProgramDocumentRequirement> requirements,
        IEnumerable<ApplicationDocument> documents,
        ApplicationType type)
    {
        var docs = documents.Where(d => d.IsCurrent).ToList();
        var blockers = new List<string>();
        foreach (var req in requirements.Where(r => r.AppliesToType(type)))
        {
            var status = StatusOf(req.DocumentTypeId, docs);
            var name = req.DocumentType?.Name ?? $"Pièce #{req.DocumentTypeId}";
            if (req.IsMandatory && status != DocumentStatus.Accepte)
                blockers.Add($"{name} : {status.ToLabel().ToLowerInvariant()}");
            else if (!req.IsMandatory && status is DocumentStatus.Refuse or DocumentStatus.Envoye)
                blockers.Add($"{name} : {status.ToLabel().ToLowerInvariant()}");
        }
        return blockers;
    }

    /// <summary>Pièces obligatoires non envoyées (bloque la soumission).</summary>
    public static IReadOnlyList<string> MissingForSubmission(
        IEnumerable<ProgramDocumentRequirement> requirements,
        IEnumerable<ApplicationDocument> documents,
        ApplicationType type)
    {
        var docs = documents.Where(d => d.IsCurrent).ToList();
        return requirements
            .Where(r => r.AppliesToType(type) && r.IsMandatory)
            .Where(r => StatusOf(r.DocumentTypeId, docs) is DocumentStatus.Manquante or DocumentStatus.Refuse)
            .Select(r => r.DocumentType?.Name ?? $"Pièce #{r.DocumentTypeId}")
            .ToList();
    }
}

/// <summary>Règles des demandes de formation (§3.6 et §5.5).</summary>
public static class TrainingRules
{
    private static readonly Dictionary<TrainingRequestStatus, TrainingRequestStatus[]> Transitions = new()
    {
        [TrainingRequestStatus.EnAttente] = new[] { TrainingRequestStatus.Planifiee, TrainingRequestStatus.CreneauPropose, TrainingRequestStatus.Refusee, TrainingRequestStatus.Annulee },
        [TrainingRequestStatus.CreneauPropose] = new[] { TrainingRequestStatus.Planifiee, TrainingRequestStatus.Refusee, TrainingRequestStatus.Annulee, TrainingRequestStatus.EnAttente },
        [TrainingRequestStatus.Planifiee] = new[] { TrainingRequestStatus.Realisee, TrainingRequestStatus.Annulee },
        [TrainingRequestStatus.Refusee] = Array.Empty<TrainingRequestStatus>(),
        [TrainingRequestStatus.Annulee] = Array.Empty<TrainingRequestStatus>(),
        [TrainingRequestStatus.Realisee] = Array.Empty<TrainingRequestStatus>()
    };

    public static bool CanTransition(TrainingRequestStatus from, TrainingRequestStatus to)
        => Transitions.TryGetValue(from, out var next) && next.Contains(to);

    public static void EnsureTransition(TrainingRequestStatus from, TrainingRequestStatus to)
    {
        if (!CanTransition(from, to))
            throw new BusinessRuleException("TRANSITION_INTERDITE",
                $"La demande ne peut pas passer de « {from.ToLabel()} » à « {to.ToLabel()} ».");
    }

    /// <summary>RG4 : la demande doit précéder la formation d'au moins <paramref name="minimumLeadHours"/> heures.</summary>
    public static bool RespectsLeadTime(DateTime localNow, DateTime requestedStart, int minimumLeadHours)
        => requestedStart >= localNow.AddHours(minimumLeadHours);

    public static void EnsureLeadTime(DateTime localNow, DateTime requestedStart, int minimumLeadHours)
    {
        if (!RespectsLeadTime(localNow, requestedStart, minimumLeadHours))
            throw new BusinessRuleException("RG4_DELAI",
                $"RG4 : une demande doit être faite au moins {minimumLeadHours} heures avant la date souhaitée.");
    }

    /// <summary>RG2 : capacité suffisante.</summary>
    public static bool HasCapacity(Classroom room, int participants) => room.Capacity >= participants;

    /// <summary>La salle dispose des équipements demandés.</summary>
    public static bool HasEquipment(Classroom room, bool projector, bool computers, bool internet, ClassroomType? type)
        => (!projector || room.HasProjector)
           && (!computers || room.HasComputers)
           && (!internet || room.HasInternet)
           && (type is null || room.Type == type);

    /// <summary>Seules les demandes non traitées sont modifiables par l'enseignant (BF-F4).</summary>
    public static bool TeacherCanEdit(TrainingRequestStatus status) => status == TrainingRequestStatus.EnAttente;

    public static bool TeacherCanCancel(TrainingRequestStatus status)
        => status is TrainingRequestStatus.EnAttente or TrainingRequestStatus.CreneauPropose;
}
