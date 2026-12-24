using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using ITBS.Application.Abstractions;
using ITBS.Domain.Entities;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace ITBS.Infrastructure.Security;

public class BCryptPasswordHasher : IPasswordHasher
{
    private const int WorkFactor = 11;
    public string Hash(string secret) => BCrypt.Net.BCrypt.HashPassword(secret, WorkFactor);

    public bool Verify(string secret, string hash)
    {
        try { return BCrypt.Net.BCrypt.Verify(secret, hash); }
        catch (BCrypt.Net.SaltParseException) { return false; }
    }
}

public class JwtOptions
{
    public const string Section = "Jwt";
    public string Issuer { get; set; } = "ITBS.API";
    public string Audience { get; set; } = "ITBS.Desktop";
    /// <summary>Clé de signature HMAC-SHA256 (≥ 32 caractères) – à fournir hors du code source.</summary>
    public string SigningKey { get; set; } = "";
    public int ExpirationMinutes { get; set; } = 480;
}

public static class AppClaims
{
    public const string SecurityStamp = "itbs:stamp";
}

public class JwtTokenService : ITokenService
{
    private readonly JwtOptions _options;
    private readonly IClock _clock;

    public JwtTokenService(IOptions<JwtOptions> options, IClock clock)
    {
        _options = options.Value; _clock = clock;
    }

    public (string Token, DateTime ExpiresAtUtc) CreateToken(User user)
    {
        var expires = _clock.UtcNow.AddMinutes(_options.ExpirationMinutes);
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTypes.Role, user.Role.ToString()),
            new(AppClaims.SecurityStamp, user.SecurityStamp.ToString())
        };
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_options.SigningKey));
        var token = new JwtSecurityToken(_options.Issuer, _options.Audience, claims,
            notBefore: _clock.UtcNow.AddSeconds(-5), expires: expires,
            signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
        return (new JwtSecurityTokenHandler().WriteToken(token), expires);
    }
}

public class SystemClock : IClock
{
    private readonly TimeZoneInfo _zone;

    public SystemClock(IOptions<AppOptions> options)
    {
        _zone = Resolve(options.Value.TimeZoneId);
    }

    public DateTime UtcNow => DateTime.UtcNow;
    public DateTime LocalNow => DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, _zone), DateTimeKind.Unspecified);

    private static TimeZoneInfo Resolve(string id)
    {
        foreach (var candidate in new[] { id, "W. Central Africa Standard Time", "Africa/Tunis" })
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(candidate); }
            catch (TimeZoneNotFoundException) { }
            catch (InvalidTimeZoneException) { }
        }
        return TimeZoneInfo.Local;
    }
}
