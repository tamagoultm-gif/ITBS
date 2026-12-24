namespace ITBS.Contracts;

/// <summary>
/// Libellés français des énumérations. Centralisés ici pour être partagés par l'API
/// (e-mails, PDF, exports) et par le logiciel desktop. Une future traduction arabe
/// passera par ce point unique.
/// </summary>
public static class Labels
{
    public static string ToLabel(this UserRole role) => role switch
    {
        UserRole.Student => "Étudiant",
        UserRole.Teacher => "Enseignant",
        UserRole.Admin => "Administrateur",
        UserRole.SuperAdmin => "Super-administrateur",
        _ => role.ToString()
    };

    public static string ToLabel(this ApplicationType type) => type switch
    {
        ApplicationType.NouvelleInscription => "Nouvelle inscription",
        ApplicationType.Reinscription => "Réinscription",
        _ => type.ToString()
    };

    public static string ToLabel(this ApplicationStatus status) => status switch
    {
        ApplicationStatus.Brouillon => "Brouillon",
        ApplicationStatus.Soumis => "Soumis",
        ApplicationStatus.EnVerification => "En vérification",
        ApplicationStatus.ComplementDemande => "Complément demandé",
        ApplicationStatus.Valide => "Validé",
        ApplicationStatus.Rejete => "Rejeté",
        _ => status.ToString()
    };

    public static string ToLabel(this DocumentStatus status) => status switch
    {
        DocumentStatus.Manquante => "Manquante",
        DocumentStatus.Envoye => "Envoyée",
        DocumentStatus.Accepte => "Acceptée",
        DocumentStatus.Refuse => "Refusée",
        _ => status.ToString()
    };

    public static string ToLabel(this DecisionAction action) => action switch
    {
        DecisionAction.Validation => "Validation",
        DecisionAction.Rejet => "Rejet",
        DecisionAction.DemandeComplement => "Demande de complément",
        _ => action.ToString()
    };

    public static string ToLabel(this Gender gender) => gender switch
    {
        Gender.Masculin => "Masculin",
        Gender.Feminin => "Féminin",
        _ => gender.ToString()
    };

    public static string ToLabel(this ClassroomType type) => type switch
    {
        ClassroomType.Cours => "Salle de cours",
        ClassroomType.Laboratoire => "Laboratoire",
        ClassroomType.Amphitheatre => "Amphithéâtre",
        _ => type.ToString()
    };

    public static string ToLabel(this TrainingRequestStatus status) => status switch
    {
        TrainingRequestStatus.EnAttente => "En attente",
        TrainingRequestStatus.CreneauPropose => "Créneau proposé",
        TrainingRequestStatus.Planifiee => "Planifiée",
        TrainingRequestStatus.Refusee => "Refusée",
        TrainingRequestStatus.Annulee => "Annulée",
        TrainingRequestStatus.Realisee => "Réalisée",
        _ => status.ToString()
    };

    public static string ToLabel(this TrainingSessionStatus status) => status switch
    {
        TrainingSessionStatus.Planifiee => "Planifiée",
        TrainingSessionStatus.Annulee => "Annulée",
        TrainingSessionStatus.Realisee => "Réalisée",
        _ => status.ToString()
    };

    public static string ToLabel(this SlotOrigin origin) => origin switch
    {
        SlotOrigin.Enseignant => "Enseignant",
        SlotOrigin.Administration => "Administration",
        _ => origin.ToString()
    };

    public static string ToLabel(this SlotStatus status) => status switch
    {
        SlotStatus.Propose => "Proposé",
        SlotStatus.Accepte => "Accepté",
        SlotStatus.Decline => "Refusé",
        SlotStatus.Remplace => "Remplacé",
        _ => status.ToString()
    };

    public static string ToLabel(this ConflictKind kind) => kind switch
    {
        ConflictKind.Salle => "Salle occupée",
        ConflictKind.Enseignant => "Enseignant occupé",
        ConflictKind.Groupe => "Groupe occupé",
        ConflictKind.Indisponibilite => "Salle indisponible",
        ConflictKind.Capacite => "Capacité insuffisante",
        ConflictKind.Equipement => "Équipement manquant",
        _ => kind.ToString()
    };

    public static string ToLabel(this OtpChannel channel) => channel switch
    {
        OtpChannel.Email => "e-mail",
        OtpChannel.Sms => "SMS",
        _ => channel.ToString()
    };
}
