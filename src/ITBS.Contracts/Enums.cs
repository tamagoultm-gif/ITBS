namespace ITBS.Contracts;

/// <summary>Rôles applicatifs (contrôle d'accès côté API et côté logiciel).</summary>
public enum UserRole
{
    Student = 1,
    Teacher = 2,
    Admin = 3,
    SuperAdmin = 4
}

public enum ApplicationType
{
    NouvelleInscription = 1,
    Reinscription = 2
}

/// <summary>Cycle de vie d'un dossier d'inscription (cahier des charges §5.3, 6 états).</summary>
public enum ApplicationStatus
{
    Brouillon = 0,
    Soumis = 1,
    EnVerification = 2,
    ComplementDemande = 3,
    Valide = 4,
    Rejete = 5
}

public enum DocumentStatus
{
    Manquante = 0,
    Envoye = 1,
    Accepte = 2,
    Refuse = 3
}

public enum DecisionAction
{
    Validation = 1,
    Rejet = 2,
    DemandeComplement = 3
}

public enum Gender
{
    Masculin = 1,
    Feminin = 2
}

public enum ClassroomType
{
    Cours = 1,
    Laboratoire = 2,
    Amphitheatre = 3
}

/// <summary>États d'une demande de formation (cahier des charges §5.5).</summary>
public enum TrainingRequestStatus
{
    EnAttente = 0,
    CreneauPropose = 1,
    Planifiee = 2,
    Refusee = 3,
    Annulee = 4,
    Realisee = 5
}

public enum TrainingSessionStatus
{
    Planifiee = 0,
    Annulee = 1,
    Realisee = 2
}

public enum SlotOrigin
{
    Enseignant = 1,
    Administration = 2
}

public enum SlotStatus
{
    Propose = 0,
    Accepte = 1,
    Decline = 2,
    Remplace = 3
}

public enum NotificationKind
{
    Info = 0,
    Success = 1,
    Warning = 2,
    Error = 3
}

public enum OtpChannel
{
    Email = 1,
    Sms = 2
}

public enum OtpPurpose
{
    AccountVerification = 1,
    PasswordReset = 2
}

public enum ConflictKind
{
    Salle = 1,
    Enseignant = 2,
    Groupe = 3,
    Indisponibilite = 4,
    Capacite = 5,
    Equipement = 6
}
