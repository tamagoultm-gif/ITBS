namespace ITBS.Contracts;

public class RegisterRequest
{
    public string Cin { get; set; } = "";
    public string FirstName { get; set; } = "";
    public string LastName { get; set; } = "";
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public string Password { get; set; } = "";
    public string ConfirmPassword { get; set; } = "";
    /// <summary>Canal choisi pour recevoir le code OTP.</summary>
    public OtpChannel OtpChannel { get; set; } = OtpChannel.Email;
}

/// <summary>Réponse après l'envoi d'un code OTP.</summary>
public class OtpSentResponse
{
    public OtpChannel Channel { get; set; }
    public string MaskedDestination { get; set; } = "";
    public int ExpiresInMinutes { get; set; }
    /// <summary>
    /// Renseigné uniquement en mode développement (aucun fournisseur e-mail/SMS configuré)
    /// afin de pouvoir tester le parcours. Toujours null en production.
    /// </summary>
    public string? DevelopmentCode { get; set; }
    public string Message { get; set; } = "";
}

public class VerifyOtpRequest
{
    /// <summary>E-mail ou CIN.</summary>
    public string Identifier { get; set; } = "";
    public string Code { get; set; } = "";
}

public class ResendOtpRequest
{
    public string Identifier { get; set; } = "";
}

public class LoginRequest
{
    /// <summary>E-mail ou CIN (étudiants), e-mail (personnel).</summary>
    public string Identifier { get; set; } = "";
    public string Password { get; set; } = "";
}

public class AuthResponse
{
    public string Token { get; set; } = "";
    public DateTime ExpiresAtUtc { get; set; }
    public UserInfoDto User { get; set; } = new();
}

public class UserInfoDto
{
    public int Id { get; set; }
    public UserRole Role { get; set; }
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public string FirstName { get; set; } = "";
    public string LastName { get; set; } = "";
    public string FullName => $"{FirstName} {LastName}".Trim();
    public string Initials => (FirstName.Length > 0 ? FirstName[..1] : "") + (LastName.Length > 0 ? LastName[..1] : "");
    /// <summary>Identifiant de l'étudiant, de l'enseignant ou de l'administrateur lié.</summary>
    public int? ProfileId { get; set; }
    public string? Cin { get; set; }
    public string? Department { get; set; }
}

public class ForgotPasswordRequest
{
    public string Identifier { get; set; } = "";
}

public class ResetPasswordRequest
{
    public string Identifier { get; set; } = "";
    public string Code { get; set; } = "";
    public string NewPassword { get; set; } = "";
    public string ConfirmPassword { get; set; } = "";
}

public class ChangePasswordRequest
{
    public string CurrentPassword { get; set; } = "";
    public string NewPassword { get; set; } = "";
    public string ConfirmPassword { get; set; } = "";
}

public class UpdateMyProfileRequest
{
    public string? Phone { get; set; }
    public string? FirstName { get; set; }
    public string? LastName { get; set; }
}
