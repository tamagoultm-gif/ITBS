using System.Text.RegularExpressions;
using FluentValidation;
using ITBS.Contracts;

namespace ITBS.Application.Validators;

/// <summary>Règles de saisie partagées (messages en français).</summary>
public static class Rules
{
    public static readonly Regex CinRegex = new(@"^\d{8}$", RegexOptions.Compiled);
    public static readonly Regex PhoneRegex = new(@"^(\+216)?\s?\d{2}\s?\d{3}\s?\d{3}$", RegexOptions.Compiled);
    public static readonly Regex EmailRegex = new(@"^[^@\s]+@[^@\s]+\.[^@\s]{2,}$", RegexOptions.Compiled);

    public static IRuleBuilderOptions<T, string> StrongPassword<T>(this IRuleBuilder<T, string> rule) =>
        rule.NotEmpty().WithMessage("Le mot de passe est obligatoire.")
            .MinimumLength(8).WithMessage("Le mot de passe doit contenir au moins 8 caractères.")
            .Matches("[A-Z]").WithMessage("Le mot de passe doit contenir au moins une majuscule.")
            .Matches("[a-z]").WithMessage("Le mot de passe doit contenir au moins une minuscule.")
            .Matches("[0-9]").WithMessage("Le mot de passe doit contenir au moins un chiffre.");

    public static string NormalizePhone(string phone)
    {
        var digits = new string(phone.Where(char.IsDigit).ToArray());
        if (digits.StartsWith("00216") && digits.Length == 13) digits = digits[2..];
        if (digits.StartsWith("216") && digits.Length == 11) digits = digits[3..];
        return "+216" + digits;
    }
}

public class RegisterRequestValidator : AbstractValidator<RegisterRequest>
{
    public RegisterRequestValidator()
    {
        RuleFor(x => x.Cin).NotEmpty().WithMessage("Le numéro CIN est obligatoire.")
            .Matches(Rules.CinRegex).WithMessage("Le numéro CIN doit comporter exactement 8 chiffres.");
        RuleFor(x => x.FirstName).NotEmpty().WithMessage("Le prénom est obligatoire.").MaximumLength(80);
        RuleFor(x => x.LastName).NotEmpty().WithMessage("Le nom est obligatoire.").MaximumLength(80);
        RuleFor(x => x.Email).Matches(Rules.EmailRegex).When(x => !string.IsNullOrWhiteSpace(x.Email))
            .WithMessage("L'adresse e-mail n'est pas valide.");
        RuleFor(x => x.Phone).Matches(Rules.PhoneRegex).When(x => !string.IsNullOrWhiteSpace(x.Phone))
            .WithMessage("Le numéro de téléphone doit comporter 8 chiffres (ex. 22 123 456).");
        RuleFor(x => x).Must(x => !string.IsNullOrWhiteSpace(x.Email) || !string.IsNullOrWhiteSpace(x.Phone))
            .WithName("Email").WithMessage("Indiquez une adresse e-mail ou un numéro de téléphone pour recevoir le code de vérification.");
        RuleFor(x => x.Email).NotEmpty().When(x => x.OtpChannel == OtpChannel.Email)
            .WithMessage("L'adresse e-mail est obligatoire pour recevoir le code par e-mail.");
        RuleFor(x => x.Phone).NotEmpty().When(x => x.OtpChannel == OtpChannel.Sms)
            .WithMessage("Le numéro de téléphone est obligatoire pour recevoir le code par SMS.");
        RuleFor(x => x.Password).StrongPassword();
        RuleFor(x => x.ConfirmPassword).Equal(x => x.Password).WithMessage("Les mots de passe ne correspondent pas.");
    }
}

public class ResetPasswordRequestValidator : AbstractValidator<ResetPasswordRequest>
{
    public ResetPasswordRequestValidator()
    {
        RuleFor(x => x.Identifier).NotEmpty().WithMessage("L'identifiant est obligatoire.");
        RuleFor(x => x.Code).NotEmpty().WithMessage("Le code est obligatoire.").Length(6).WithMessage("Le code comporte 6 chiffres.");
        RuleFor(x => x.NewPassword).StrongPassword();
        RuleFor(x => x.ConfirmPassword).Equal(x => x.NewPassword).WithMessage("Les mots de passe ne correspondent pas.");
    }
}

public class ChangePasswordRequestValidator : AbstractValidator<ChangePasswordRequest>
{
    public ChangePasswordRequestValidator()
    {
        RuleFor(x => x.CurrentPassword).NotEmpty().WithMessage("Le mot de passe actuel est obligatoire.");
        RuleFor(x => x.NewPassword).StrongPassword();
        RuleFor(x => x.ConfirmPassword).Equal(x => x.NewPassword).WithMessage("Les mots de passe ne correspondent pas.");
    }
}

/// <summary>Validation légère du brouillon : formats uniquement, champs vides autorisés.</summary>
public class UpdateApplicationRequestValidator : AbstractValidator<UpdateApplicationRequest>
{
    public UpdateApplicationRequestValidator()
    {
        RuleFor(x => x.Personal.Email).Matches(Rules.EmailRegex).When(x => !string.IsNullOrWhiteSpace(x.Personal.Email))
            .WithName("Email").WithMessage("L'adresse e-mail n'est pas valide.");
        RuleFor(x => x.Personal.Phone).Matches(Rules.PhoneRegex).When(x => !string.IsNullOrWhiteSpace(x.Personal.Phone))
            .WithName("Téléphone").WithMessage("Le numéro de téléphone n'est pas valide.");
        RuleFor(x => x.Personal.EmergencyContactPhone).Matches(Rules.PhoneRegex).When(x => !string.IsNullOrWhiteSpace(x.Personal.EmergencyContactPhone))
            .WithName("Téléphone d'urgence").WithMessage("Le numéro du contact d'urgence n'est pas valide.");
        RuleFor(x => x.Personal.BirthDate).Must(d => d is null || (d.Value.Year > 1940 && d.Value <= DateTime.Today.AddYears(-15)))
            .WithName("Date de naissance").WithMessage("La date de naissance n'est pas valide (âge minimum 15 ans).");
        RuleFor(x => x.Personal.PostalCode).Matches(@"^\d{4}$").When(x => !string.IsNullOrWhiteSpace(x.Personal.PostalCode))
            .WithName("Code postal").WithMessage("Le code postal comporte 4 chiffres.");
        RuleFor(x => x.Academic.BacAverage).InclusiveBetween(0, 20).When(x => x.Academic.BacAverage.HasValue)
            .WithName("Moyenne du bac").WithMessage("La moyenne du bac doit être comprise entre 0 et 20.");
        RuleFor(x => x.Academic.BacYear).InclusiveBetween(1980, DateTime.Today.Year).When(x => x.Academic.BacYear.HasValue)
            .WithName("Année du bac").WithMessage($"L'année du bac doit être comprise entre 1980 et {DateTime.Today.Year}.");
        RuleForEach(x => x.Diplomas).ChildRules(d =>
        {
            d.RuleFor(x => x.Title).NotEmpty().WithMessage("L'intitulé du diplôme est obligatoire.");
            d.RuleFor(x => x.Institution).NotEmpty().WithMessage("L'établissement du diplôme est obligatoire.");
            d.RuleFor(x => x.Year).InclusiveBetween(1980, DateTime.Today.Year).WithMessage("L'année du diplôme n'est pas valide.");
        });
        RuleFor(x => x.Diplomas.Count).LessThanOrEqualTo(10).WithMessage("10 diplômes au maximum.");
    }
}

public class TrainingRequestSaveValidator : AbstractValidator<TrainingRequestSaveRequest>
{
    public TrainingRequestSaveValidator()
    {
        RuleFor(x => x.Title).NotEmpty().WithMessage("Le titre est obligatoire.").MaximumLength(150);
        RuleFor(x => x.Description).MaximumLength(2000);
        RuleFor(x => x.DurationMinutes).InclusiveBetween(30, 480).WithMessage("La durée doit être comprise entre 30 minutes et 8 heures.");
        RuleFor(x => x.ParticipantCount).InclusiveBetween(1, 1000).WithMessage("Le nombre de participants doit être d'au moins 1.");
        RuleFor(x => x.GroupIds).NotEmpty().WithMessage("Sélectionnez au moins un groupe concerné.");
        RuleFor(x => x.AlternativeSlots.Count).LessThanOrEqualTo(2).WithMessage("Deux créneaux de remplacement au maximum.");
        RuleFor(x => x.OtherNeeds).MaximumLength(500);
    }
}

public class ClassroomSaveValidator : AbstractValidator<ClassroomSaveRequest>
{
    public ClassroomSaveValidator()
    {
        RuleFor(x => x.Name).NotEmpty().WithMessage("Le nom de la salle est obligatoire.").MaximumLength(60);
        RuleFor(x => x.Building).NotEmpty().WithMessage("Le bloc est obligatoire.").MaximumLength(30);
        RuleFor(x => x.Capacity).InclusiveBetween(1, 1000).WithMessage("La capacité doit être comprise entre 1 et 1000.");
        RuleFor(x => x.ComputerCount).GreaterThanOrEqualTo(0);
        RuleFor(x => x.ComputerCount).GreaterThan(0).When(x => x.HasComputers)
            .WithMessage("Indiquez le nombre d'ordinateurs.");
    }
}

public class StaffUserSaveValidator : AbstractValidator<StaffUserSaveRequest>
{
    public StaffUserSaveValidator()
    {
        RuleFor(x => x.Role).Must(r => r is UserRole.Teacher or UserRole.Admin or UserRole.SuperAdmin)
            .WithMessage("Rôle invalide pour un compte du personnel.");
        RuleFor(x => x.Email).NotEmpty().WithMessage("L'adresse e-mail est obligatoire.")
            .Matches(Rules.EmailRegex).WithMessage("L'adresse e-mail n'est pas valide.");
        RuleFor(x => x.FirstName).NotEmpty().WithMessage("Le prénom est obligatoire.");
        RuleFor(x => x.LastName).NotEmpty().WithMessage("Le nom est obligatoire.");
        RuleFor(x => x.Phone).Matches(Rules.PhoneRegex).When(x => !string.IsNullOrWhiteSpace(x.Phone))
            .WithMessage("Le numéro de téléphone n'est pas valide.");
        RuleFor(x => x.Password!).StrongPassword().When(x => !string.IsNullOrEmpty(x.Password));
    }
}

public class PeriodSaveValidator : AbstractValidator<PeriodSaveRequest>
{
    public PeriodSaveValidator()
    {
        RuleFor(x => x.AcademicYear).NotEmpty().Matches(@"^\d{4}-\d{4}$")
            .WithMessage("L'année universitaire doit être au format 2026-2027.");
        RuleFor(x => x.Name).NotEmpty().WithMessage("Le libellé est obligatoire.");
        RuleFor(x => x.ClosesAt).GreaterThan(x => x.OpensAt).WithMessage("La date de clôture doit suivre la date d'ouverture.");
    }
}

public class ProgramSaveValidator : AbstractValidator<ProgramSaveRequest>
{
    public ProgramSaveValidator()
    {
        RuleFor(x => x.Code).NotEmpty().WithMessage("Le code est obligatoire.").MaximumLength(20);
        RuleFor(x => x.Name).NotEmpty().WithMessage("Le libellé est obligatoire.").MaximumLength(150);
        RuleFor(x => x.LevelIds).NotEmpty().WithMessage("Sélectionnez au moins un niveau proposé.");
    }
}

public class LevelSaveValidator : AbstractValidator<LevelSaveRequest>
{
    public LevelSaveValidator()
    {
        RuleFor(x => x.Code).NotEmpty().WithMessage("Le code est obligatoire.").MaximumLength(10);
        RuleFor(x => x.Name).NotEmpty().WithMessage("Le libellé est obligatoire.");
    }
}

public class GroupSaveValidator : AbstractValidator<GroupSaveRequest>
{
    public GroupSaveValidator()
    {
        RuleFor(x => x.Name).NotEmpty().WithMessage("Le nom du groupe est obligatoire.");
        RuleFor(x => x.ProgramId).GreaterThan(0).WithMessage("La filière est obligatoire.");
        RuleFor(x => x.LevelId).GreaterThan(0).WithMessage("Le niveau est obligatoire.");
        RuleFor(x => x.AcademicYear).Matches(@"^\d{4}-\d{4}$").WithMessage("L'année universitaire doit être au format 2026-2027.");
        RuleFor(x => x.Capacity).InclusiveBetween(1, 500);
    }
}

public class DocumentTypeSaveValidator : AbstractValidator<DocumentTypeSaveRequest>
{
    private static readonly string[] Allowed = { "pdf", "jpg", "jpeg", "png" };

    public DocumentTypeSaveValidator()
    {
        RuleFor(x => x.Code).NotEmpty().WithMessage("Le code est obligatoire.").MaximumLength(30);
        RuleFor(x => x.Name).NotEmpty().WithMessage("Le libellé est obligatoire.");
        RuleFor(x => x.MaxSizeMb).InclusiveBetween(1, 20).WithMessage("La taille maximale doit être comprise entre 1 et 20 Mo.");
        RuleFor(x => x.AcceptedFormats).NotEmpty().Must(f => f.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .All(e => Allowed.Contains(e.TrimStart('.').ToLowerInvariant())))
            .WithMessage("Formats autorisés : pdf, jpg, jpeg, png.");
    }
}

public class SystemSettingsValidator : AbstractValidator<SystemSettingsDto>
{
    public SystemSettingsValidator()
    {
        RuleFor(x => x.InstitutionName).NotEmpty();
        RuleFor(x => x.MinimumLeadHours).InclusiveBetween(0, 720).WithMessage("Le délai RG4 doit être compris entre 0 et 720 heures.");
        RuleFor(x => x.MaxUploadSizeMb).InclusiveBetween(1, 20);
        RuleFor(x => x.MinImageWidth).InclusiveBetween(200, 5000);
        RuleFor(x => x.MinImageHeight).InclusiveBetween(200, 5000);
        RuleFor(x => x.SessionEndHour).GreaterThan(x => x.SessionStartHour).WithMessage("L'heure de fin de journée doit suivre l'heure de début.");
        RuleFor(x => x.RegistrationNumberPrefix).NotEmpty().MaximumLength(10);
    }
}
