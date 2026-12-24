using ITBS.Application.Services;
using ITBS.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ITBS.API.Controllers;

/// <summary>Création de compte étudiant, vérification OTP, connexion et mot de passe oublié.</summary>
[Route("api/auth")]
public class AuthController : ApiControllerBase
{
    private readonly AuthService _auth;
    public AuthController(AuthService auth) => _auth = auth;

    /// <summary>Crée un compte étudiant (e-mail ou téléphone + CIN) et envoie un code OTP.</summary>
    [HttpPost("register"), AllowAnonymous, EnableRateLimiting("auth")]
    public async Task<ActionResult<OtpSentResponse>> Register(RegisterRequest request, CancellationToken ct)
        => Ok(await _auth.RegisterAsync(request, ct));

    /// <summary>Vérifie le code OTP du compte et connecte l'utilisateur.</summary>
    [HttpPost("verify"), AllowAnonymous, EnableRateLimiting("auth")]
    public async Task<ActionResult<AuthResponse>> Verify(VerifyOtpRequest request, CancellationToken ct)
        => Ok(await _auth.VerifyAccountAsync(request, ct));

    [HttpPost("resend-otp"), AllowAnonymous, EnableRateLimiting("auth")]
    public async Task<ActionResult<OtpSentResponse>> ResendOtp(ResendOtpRequest request, CancellationToken ct)
        => Ok(await _auth.ResendVerificationAsync(request, ct));

    /// <summary>Connexion par e-mail ou CIN. Renvoie un jeton JWT à durée limitée.</summary>
    [HttpPost("login"), AllowAnonymous, EnableRateLimiting("auth")]
    public async Task<ActionResult<AuthResponse>> Login(LoginRequest request, CancellationToken ct)
        => Ok(await _auth.LoginAsync(request, ct));

    [HttpPost("forgot-password"), AllowAnonymous, EnableRateLimiting("auth")]
    public async Task<ActionResult<OtpSentResponse>> ForgotPassword(ForgotPasswordRequest request, CancellationToken ct)
        => Ok(await _auth.ForgotPasswordAsync(request, ct));

    [HttpPost("reset-password"), AllowAnonymous, EnableRateLimiting("auth")]
    public async Task<IActionResult> ResetPassword(ResetPasswordRequest request, CancellationToken ct)
    {
        await _auth.ResetPasswordAsync(request, ct);
        return NoContent();
    }

    [HttpGet("me"), Authorize]
    public async Task<ActionResult<UserInfoDto>> Me(CancellationToken ct) => Ok(await _auth.GetMeAsync(UserId, ct));

    [HttpPut("me"), Authorize]
    public async Task<ActionResult<UserInfoDto>> UpdateMe(UpdateMyProfileRequest request, CancellationToken ct)
        => Ok(await _auth.UpdateMeAsync(UserId, request, ct));

    /// <summary>Change le mot de passe ; renvoie un nouveau jeton (les anciens sont invalidés).</summary>
    [HttpPost("change-password"), Authorize]
    public async Task<ActionResult<AuthResponse>> ChangePassword(ChangePasswordRequest request, CancellationToken ct)
        => Ok(await _auth.ChangePasswordAsync(UserId, request, ct));
}
