using System.Security.Cryptography;
using FluentValidation;
using ITBS.Application.Abstractions;
using ITBS.Application.Validators;
using ITBS.Contracts;
using ITBS.Domain.Entities;
using ITBS.Domain.Rules;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ITBS.Application.Services;

/// <summary>Création de compte avec OTP, connexion, mot de passe oublié (BF-E1, BF-E2, BF-A1).</summary>
public class AuthService
{
    private readonly IAppDbContext _db;
    private readonly IPasswordHasher _hasher;
    private readonly ITokenService _tokens;
    private readonly IEmailSender _email;
    private readonly ISmsSender _sms;
    private readonly IClock _clock;
    private readonly AuditService _audit;
    private readonly AppOptions _options;
    private readonly ILogger<AuthService> _logger;

    public AuthService(IAppDbContext db, IPasswordHasher hasher, ITokenService tokens, IEmailSender email,
        ISmsSender sms, IClock clock, AuditService audit, IOptions<AppOptions> options, ILogger<AuthService> logger)
    {
        _db = db; _hasher = hasher; _tokens = tokens; _email = email; _sms = sms;
        _clock = clock; _audit = audit; _options = options.Value; _logger = logger;
    }

    public async Task<OtpSentResponse> RegisterAsync(RegisterRequest request, CancellationToken ct = default)
    {
        await new RegisterRequestValidator().ValidateAndThrowAsync(request, ct);
        var cin = request.Cin.Trim();
        var email = string.IsNullOrWhiteSpace(request.Email) ? null : request.Email.Trim().ToLowerInvariant();
        var phone = string.IsNullOrWhiteSpace(request.Phone) ? null : Rules.NormalizePhone(request.Phone);

        if (await _db.Students.AnyAsync(s => s.Cin == cin, ct))
            throw new BusinessRuleException("CIN_EXISTANT", "Un compte existe déjà avec ce numéro CIN. Connectez-vous ou utilisez « Mot de passe oublié ».");
        if (email is not null && await _db.Users.AnyAsync(u => u.Email == email, ct))
            throw new BusinessRuleException("EMAIL_EXISTANT", "Cette adresse e-mail est déjà utilisée.");
        if (phone is not null && await _db.Users.AnyAsync(u => u.Phone == phone, ct))
            throw new BusinessRuleException("TELEPHONE_EXISTANT", "Ce numéro de téléphone est déjà utilisé.");

        var now = _clock.UtcNow;
        var user = new User
        {
            Email = email,
            Phone = phone,
            PasswordHash = _hasher.Hash(request.Password),
            Role = UserRole.Student,
            IsActive = true,
            IsVerified = false,
            PreferredOtpChannel = request.OtpChannel,
            CreatedAtUtc = now
        };
        user.Student = new Student
        {
            Cin = cin,
            FirstName = request.FirstName.Trim(),
            LastName = request.LastName.Trim().ToUpperInvariant(),
            ContactEmail = email,
            Phone = phone,
            Nationality = "Tunisienne",
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };
        _db.Users.Add(user);
        await _db.SaveChangesAsync(ct);
        _audit.Log("Création de compte étudiant", "User", user.Id, $"CIN {Mask(cin)}", user.Id);
        return await IssueOtpAsync(user, OtpPurpose.AccountVerification, ct);
    }

    public async Task<AuthResponse> VerifyAccountAsync(VerifyOtpRequest request, CancellationToken ct = default)
    {
        var user = await FindByIdentifierAsync(request.Identifier, ct)
                   ?? throw new BusinessRuleException("CODE_INVALIDE", "Code invalide ou expiré.");
        await ConsumeOtpAsync(user, OtpPurpose.AccountVerification, request.Code, ct);
        user.IsVerified = true;
        user.LastLoginAtUtc = _clock.UtcNow;
        _audit.Log("Compte vérifié par OTP", "User", user.Id, null, user.Id);
        await _db.SaveChangesAsync(ct);
        return await BuildAuthResponseAsync(user, ct);
    }

    public async Task<OtpSentResponse> ResendVerificationAsync(ResendOtpRequest request, CancellationToken ct = default)
    {
        var user = await FindByIdentifierAsync(request.Identifier, ct)
                   ?? throw new BusinessRuleException("COMPTE_INTROUVABLE", "Aucun compte ne correspond à cet identifiant.");
        if (user.IsVerified)
            throw new BusinessRuleException("DEJA_VERIFIE", "Ce compte est déjà vérifié. Vous pouvez vous connecter.");
        return await IssueOtpAsync(user, OtpPurpose.AccountVerification, ct);
    }

    public async Task<AuthResponse> LoginAsync(LoginRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Identifier) || string.IsNullOrEmpty(request.Password))
            throw new BusinessRuleException("IDENTIFIANTS_REQUIS", "Saisissez votre identifiant et votre mot de passe.");

        var user = await FindByIdentifierAsync(request.Identifier, ct);
        const string invalid = "Identifiant ou mot de passe incorrect.";
        if (user is null)
            throw new BusinessRuleException("IDENTIFIANTS_INVALIDES", invalid);

        var now = _clock.UtcNow;
        if (user.LockoutUntilUtc is { } until && until > now)
            throw new BusinessRuleException("COMPTE_VERROUILLE",
                $"Compte temporairement verrouillé après plusieurs tentatives infructueuses. Réessayez dans {Math.Ceiling((until - now).TotalMinutes)} minute(s).");

        if (!_hasher.Verify(request.Password, user.PasswordHash))
        {
            user.FailedLoginCount++;
            if (user.FailedLoginCount >= _options.MaxFailedLogins)
            {
                user.LockoutUntilUtc = now.AddMinutes(_options.LockoutMinutes);
                user.FailedLoginCount = 0;
                _audit.Log("Compte verrouillé (échecs de connexion)", "User", user.Id, null, user.Id);
            }
            await _db.SaveChangesAsync(ct);
            throw new BusinessRuleException("IDENTIFIANTS_INVALIDES", invalid);
        }

        if (!user.IsActive)
            throw new BusinessRuleException("COMPTE_DESACTIVE", "Ce compte est désactivé. Contactez l'administration d'ITBS.");
        if (!user.IsVerified)
            throw new BusinessRuleException("COMPTE_NON_VERIFIE", "Votre compte n'est pas encore vérifié. Saisissez le code reçu.");

        user.FailedLoginCount = 0;
        user.LockoutUntilUtc = null;
        user.LastLoginAtUtc = now;
        _audit.Log("Connexion", "User", user.Id, null, user.Id);
        await _db.SaveChangesAsync(ct);
        return await BuildAuthResponseAsync(user, ct);
    }

    public async Task<OtpSentResponse> ForgotPasswordAsync(ForgotPasswordRequest request, CancellationToken ct = default)
    {
        var user = await FindByIdentifierAsync(request.Identifier, ct);
        if (user is null || !user.IsActive)
        {
            // Réponse neutre : ne révèle pas l'existence d'un compte.
            return new OtpSentResponse
            {
                Channel = OtpChannel.Email,
                MaskedDestination = "",
                ExpiresInMinutes = _options.OtpLifetimeMinutes,
                Message = "Si un compte correspond à cet identifiant, un code de réinitialisation vient d'être envoyé."
            };
        }
        return await IssueOtpAsync(user, OtpPurpose.PasswordReset, ct);
    }

    public async Task ResetPasswordAsync(ResetPasswordRequest request, CancellationToken ct = default)
    {
        await new ResetPasswordRequestValidator().ValidateAndThrowAsync(request, ct);
        var user = await FindByIdentifierAsync(request.Identifier, ct)
                   ?? throw new BusinessRuleException("CODE_INVALIDE", "Code invalide ou expiré.");
        await ConsumeOtpAsync(user, OtpPurpose.PasswordReset, request.Code, ct);
        user.PasswordHash = _hasher.Hash(request.NewPassword);
        user.SecurityStamp++;
        user.FailedLoginCount = 0;
        user.LockoutUntilUtc = null;
        if (user.Role == UserRole.Student) user.IsVerified = true; // le code prouve la possession du canal
        _audit.Log("Réinitialisation du mot de passe", "User", user.Id, null, user.Id);
        await _db.SaveChangesAsync(ct);
    }

    public async Task<AuthResponse> ChangePasswordAsync(int userId, ChangePasswordRequest request, CancellationToken ct = default)
    {
        await new ChangePasswordRequestValidator().ValidateAndThrowAsync(request, ct);
        var user = await _db.Users.FirstAsync(u => u.Id == userId, ct);
        if (!_hasher.Verify(request.CurrentPassword, user.PasswordHash))
            throw new BusinessRuleException("MOT_DE_PASSE_INCORRECT", "Le mot de passe actuel est incorrect.");
        user.PasswordHash = _hasher.Hash(request.NewPassword);
        user.SecurityStamp++;
        _audit.Log("Changement du mot de passe", "User", user.Id, null, user.Id);
        await _db.SaveChangesAsync(ct);
        return await BuildAuthResponseAsync(user, ct);
    }

    public async Task<UserInfoDto> GetMeAsync(int userId, CancellationToken ct = default)
    {
        var user = await _db.Users.AsNoTracking()
            .Include(u => u.Student).Include(u => u.Teacher).Include(u => u.Administrator)
            .FirstOrDefaultAsync(u => u.Id == userId, ct) ?? throw new NotFoundException("Utilisateur introuvable.");
        return ToUserInfo(user);
    }

    public async Task<UserInfoDto> UpdateMeAsync(int userId, UpdateMyProfileRequest request, CancellationToken ct = default)
    {
        var user = await _db.Users.Include(u => u.Student).Include(u => u.Teacher).Include(u => u.Administrator)
            .FirstAsync(u => u.Id == userId, ct);
        if (!string.IsNullOrWhiteSpace(request.Phone))
        {
            if (!Rules.PhoneRegex.IsMatch(request.Phone))
                throw new BusinessRuleException("TELEPHONE_INVALIDE", "Le numéro de téléphone n'est pas valide.");
            var phone = Rules.NormalizePhone(request.Phone);
            if (await _db.Users.AnyAsync(u => u.Phone == phone && u.Id != userId, ct))
                throw new BusinessRuleException("TELEPHONE_EXISTANT", "Ce numéro de téléphone est déjà utilisé.");
            user.Phone = phone;
            if (user.Student is not null) user.Student.Phone = phone;
        }
        // Le nom des étudiants provient du dossier d'inscription ; le personnel peut le corriger.
        if (user.Teacher is not null)
        {
            if (!string.IsNullOrWhiteSpace(request.FirstName)) user.Teacher.FirstName = request.FirstName.Trim();
            if (!string.IsNullOrWhiteSpace(request.LastName)) user.Teacher.LastName = request.LastName.Trim();
        }
        if (user.Administrator is not null)
        {
            if (!string.IsNullOrWhiteSpace(request.FirstName)) user.Administrator.FirstName = request.FirstName.Trim();
            if (!string.IsNullOrWhiteSpace(request.LastName)) user.Administrator.LastName = request.LastName.Trim();
        }
        _audit.Log("Mise à jour du profil", "User", user.Id);
        await _db.SaveChangesAsync(ct);
        return ToUserInfo(user);
    }

    // ---------------------------------------------------------------- helpers

    internal async Task<User?> FindByIdentifierAsync(string identifier, CancellationToken ct)
    {
        var id = (identifier ?? "").Trim();
        if (id.Length == 0) return null;
        if (id.Contains('@'))
        {
            var email = id.ToLowerInvariant();
            return await _db.Users.Include(u => u.Student).FirstOrDefaultAsync(u => u.Email == email, ct);
        }
        if (Rules.CinRegex.IsMatch(id))
            return await _db.Users.Include(u => u.Student).FirstOrDefaultAsync(u => u.Student != null && u.Student.Cin == id, ct);
        return null;
    }

    private async Task<OtpSentResponse> IssueOtpAsync(User user, OtpPurpose purpose, CancellationToken ct)
    {
        var now = _clock.UtcNow;
        var recent = await _db.OtpCodes.Where(o => o.UserId == user.Id && o.Purpose == purpose && o.ConsumedAtUtc == null)
            .ToListAsync(ct);
        if (recent.Any(o => o.CreatedAtUtc > now.AddSeconds(-30)))
            throw new BusinessRuleException("OTP_TROP_FREQUENT", "Un code vient d'être envoyé. Patientez 30 secondes avant d'en demander un nouveau.");
        foreach (var old in recent) old.ConsumedAtUtc = now; // invalide les anciens codes

        var channel = user.PreferredOtpChannel;
        if (channel == OtpChannel.Sms && string.IsNullOrEmpty(user.Phone)) channel = OtpChannel.Email;
        if (channel == OtpChannel.Email && string.IsNullOrEmpty(user.Email)) channel = OtpChannel.Sms;

        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        _db.OtpCodes.Add(new OtpCode
        {
            UserId = user.Id,
            Purpose = purpose,
            Channel = channel,
            CodeHash = _hasher.Hash(code),
            ExpiresAtUtc = now.AddMinutes(_options.OtpLifetimeMinutes),
            CreatedAtUtc = now
        });
        await _db.SaveChangesAsync(ct);

        var title = purpose == OtpPurpose.AccountVerification ? "Code de vérification de votre compte" : "Code de réinitialisation du mot de passe";
        var text = $"Votre code ITBS est : {code}\nIl est valable {_options.OtpLifetimeMinutes} minutes. Ne le communiquez à personne.";
        bool providerConfigured;
        string destination;
        if (channel == OtpChannel.Email)
        {
            destination = MaskEmail(user.Email!);
            providerConfigured = _email.IsConfigured;
            await _email.SendAsync(user.Email!, $"ITBS – {title}", NotificationService.BuildEmail(title, text), ct);
        }
        else
        {
            destination = MaskPhone(user.Phone!);
            providerConfigured = _sms.IsConfigured;
            await _sms.SendAsync(user.Phone!, $"ITBS : {text}", ct);
        }
        _logger.LogInformation("Code OTP ({Purpose}) émis pour l'utilisateur {UserId} via {Channel}", purpose, user.Id, channel);

        return new OtpSentResponse
        {
            Channel = channel,
            MaskedDestination = destination,
            ExpiresInMinutes = _options.OtpLifetimeMinutes,
            DevelopmentCode = !providerConfigured && _options.ExposeOtpInDevelopment ? code : null,
            Message = providerConfigured
                ? $"Un code à 6 chiffres a été envoyé par {channel.ToLabel()} à {destination}."
                : $"Mode développement : aucun fournisseur {channel.ToLabel()} n'est configuré, le message a été enregistré localement."
        };
    }

    private async Task ConsumeOtpAsync(User user, OtpPurpose purpose, string code, CancellationToken ct)
    {
        var now = _clock.UtcNow;
        var otp = await _db.OtpCodes
            .Where(o => o.UserId == user.Id && o.Purpose == purpose && o.ConsumedAtUtc == null)
            .OrderByDescending(o => o.CreatedAtUtc).FirstOrDefaultAsync(ct);
        if (otp is null || otp.ExpiresAtUtc < now)
            throw new BusinessRuleException("CODE_EXPIRE", "Code invalide ou expiré. Demandez un nouveau code.");
        if (otp.Attempts >= _options.OtpMaxAttempts)
            throw new BusinessRuleException("CODE_BLOQUE", "Nombre maximal d'essais atteint. Demandez un nouveau code.");
        if (!_hasher.Verify((code ?? "").Trim(), otp.CodeHash))
        {
            otp.Attempts++;
            await _db.SaveChangesAsync(ct);
            var left = _options.OtpMaxAttempts - otp.Attempts;
            throw new BusinessRuleException("CODE_INVALIDE", $"Code incorrect. Il vous reste {left} essai(s).");
        }
        otp.ConsumedAtUtc = now;
    }

    private async Task<AuthResponse> BuildAuthResponseAsync(User user, CancellationToken ct)
    {
        var full = await _db.Users.AsNoTracking()
            .Include(u => u.Student).Include(u => u.Teacher).Include(u => u.Administrator)
            .FirstAsync(u => u.Id == user.Id, ct);
        var (token, expires) = _tokens.CreateToken(full);
        return new AuthResponse { Token = token, ExpiresAtUtc = expires, User = ToUserInfo(full) };
    }

    public static UserInfoDto ToUserInfo(User user)
    {
        var info = new UserInfoDto { Id = user.Id, Role = user.Role, Email = user.Email, Phone = user.Phone };
        if (user.Student is { } s) { info.FirstName = s.FirstName; info.LastName = s.LastName; info.ProfileId = s.Id; info.Cin = s.Cin; }
        else if (user.Teacher is { } t) { info.FirstName = t.FirstName; info.LastName = t.LastName; info.ProfileId = t.Id; info.Department = t.Department; }
        else if (user.Administrator is { } a) { info.FirstName = a.FirstName; info.LastName = a.LastName; info.ProfileId = a.Id; info.Department = a.Position; }
        return info;
    }

    private static string Mask(string value) => value.Length <= 3 ? "***" : new string('*', value.Length - 3) + value[^3..];

    public static string MaskEmail(string email)
    {
        var at = email.IndexOf('@');
        if (at <= 1) return "***" + email[Math.Max(at, 0)..];
        return email[0] + new string('*', Math.Max(1, at - 2)) + email[at - 1] + email[at..];
    }

    public static string MaskPhone(string phone) => phone.Length <= 3 ? "***" : new string('*', phone.Length - 3) + phone[^3..];
}
