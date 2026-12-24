using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;
using ITBS.API.Configuration;
using ITBS.Application.Abstractions;
using ITBS.Contracts;
using ITBS.Infrastructure;
using ITBS.Infrastructure.Data;
using ITBS.Infrastructure.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;

var fr = CultureInfo.GetCultureInfo("fr-FR");
CultureInfo.DefaultThreadCurrentCulture = fr;
CultureInfo.DefaultThreadCurrentUICulture = fr;

var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: false);

// ------------------------------------------------------------ Clé JWT (hors du code source)
var jwtSection = builder.Configuration.GetSection(JwtOptions.Section);
if (string.IsNullOrWhiteSpace(jwtSection["SigningKey"]))
{
    if (!builder.Environment.IsDevelopment() && !builder.Environment.IsEnvironment("Testing"))
        throw new InvalidOperationException("Jwt:SigningKey doit être fourni (variable d'environnement Jwt__SigningKey ou secrets utilisateur).");
    var keyFile = Path.Combine(builder.Configuration["Storage:RootPath"] is { } root ? Path.GetDirectoryName(Path.GetFullPath(root))! : "storage", "keys", "jwt.key");
    Directory.CreateDirectory(Path.GetDirectoryName(keyFile)!);
    if (!File.Exists(keyFile)) File.WriteAllText(keyFile, Convert.ToBase64String(RandomNumberGenerator.GetBytes(48)));
    builder.Configuration["Jwt:SigningKey"] = File.ReadAllText(keyFile).Trim();
}
var jwt = jwtSection.Get<JwtOptions>()!;
jwt.SigningKey = builder.Configuration["Jwt:SigningKey"]!;
if (jwt.SigningKey.Length < 32) throw new InvalidOperationException("Jwt:SigningKey doit comporter au moins 32 caractères.");

// ------------------------------------------------------------ Services
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.MapInboundClaims = false;
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true, ValidIssuer = jwt.Issuer,
            ValidateAudience = true, ValidAudience = jwt.Audience,
            ValidateIssuerSigningKey = true, IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey)),
            ValidateLifetime = true, ClockSkew = TimeSpan.FromMinutes(1),
            NameClaimType = ClaimTypes.NameIdentifier, RoleClaimType = ClaimTypes.Role
        };
        o.Events = new JwtBearerEvents
        {
            // Compte désactivé ou mot de passe changé : le jeton est immédiatement invalide.
            OnTokenValidated = async ctx =>
            {
                var id = ctx.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
                var stamp = ctx.Principal?.FindFirstValue(AppClaims.SecurityStamp);
                var db = ctx.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
                var user = int.TryParse(id, out var uid)
                    ? await db.Users.AsNoTracking().Where(u => u.Id == uid).Select(u => new { u.IsActive, u.SecurityStamp, u.Role }).FirstOrDefaultAsync()
                    : null;
                if (user is null || !user.IsActive || user.SecurityStamp.ToString() != stamp || user.Role.ToString() != ctx.Principal?.FindFirstValue(ClaimTypes.Role))
                    ctx.Fail("Jeton révoqué.");
            }
        };
    });

builder.Services.AddAuthorization(o =>
{
    o.AddPolicy(Policies.Student, p => p.RequireRole(nameof(UserRole.Student)));
    o.AddPolicy(Policies.Teacher, p => p.RequireRole(nameof(UserRole.Teacher)));
    o.AddPolicy(Policies.Staff, p => p.RequireRole(nameof(UserRole.Admin), nameof(UserRole.SuperAdmin)));
    o.AddPolicy(Policies.SuperAdmin, p => p.RequireRole(nameof(UserRole.SuperAdmin)));
    o.AddPolicy(Policies.StudentOrStaff, p => p.RequireRole(nameof(UserRole.Student), nameof(UserRole.Admin), nameof(UserRole.SuperAdmin)));
    o.AddPolicy(Policies.TeacherOrStaff, p => p.RequireRole(nameof(UserRole.Teacher), nameof(UserRole.Admin), nameof(UserRole.SuperAdmin)));
});

var authPerMinute = builder.Configuration.GetValue("RateLimiting:AuthPerMinute", 20);
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("auth", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "inconnu",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = authPerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    o.OnRejected = async (ctx, ct) =>
    {
        ctx.HttpContext.Response.ContentType = "application/problem+json";
        await ctx.HttpContext.Response.WriteAsJsonAsync(new
        {
            status = 429, title = "Trop de tentatives", detail = "Trop de tentatives. Patientez une minute avant de réessayer.", code = "TROP_DE_REQUETES"
        }, ct);
    };
});

builder.Services.AddControllers();
builder.Services.Configure<Microsoft.AspNetCore.Mvc.ApiBehaviorOptions>(o =>
{
    // Erreurs de liaison (JSON mal formé…) renvoyées en français.
    o.InvalidModelStateResponseFactory = ctx =>
    {
        var errors = ctx.ModelState.Where(m => m.Value?.Errors.Count > 0)
            .ToDictionary(m => m.Key, m => m.Value!.Errors.Select(e => string.IsNullOrEmpty(e.ErrorMessage) ? "Valeur invalide." : e.ErrorMessage).ToArray());
        var problem = new Microsoft.AspNetCore.Mvc.ProblemDetails
        {
            Status = 400, Title = "Données invalides", Detail = "Certaines informations envoyées sont invalides ou mal formées."
        };
        problem.Extensions["code"] = "VALIDATION";
        problem.Extensions["errors"] = errors;
        return new Microsoft.AspNetCore.Mvc.BadRequestObjectResult(problem) { ContentTypes = { "application/problem+json" } };
    };
});
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "ITBS – API Gestion des Inscriptions et des Formations",
        Version = "v1",
        Description = "API REST du logiciel ITBS : comptes, dossiers d'inscription, pièces justificatives, décisions, formations, salles, calendriers et notifications."
    });
    var scheme = new OpenApiSecurityScheme
    {
        Name = "Authorization", Type = SecuritySchemeType.Http, Scheme = "bearer", BearerFormat = "JWT", In = ParameterLocation.Header,
        Description = "Jeton JWT obtenu via POST /api/auth/login",
        Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" }
    };
    c.AddSecurityDefinition("Bearer", scheme);
    c.AddSecurityRequirement(new OpenApiSecurityRequirement { [scheme] = Array.Empty<string>() });
    var xml = Path.Combine(AppContext.BaseDirectory, "ITBS.API.xml");
    if (File.Exists(xml)) c.IncludeXmlComments(xml);
});

var app = builder.Build();

// ------------------------------------------------------------ Base de données
var dbOptions = builder.Configuration.GetSection(DatabaseOptions.Section).Get<DatabaseOptions>() ?? new DatabaseOptions();
if (!app.Environment.IsEnvironment("Testing"))
{
    try
    {
        await DbInitializer.InitializeAsync(app.Services, dbOptions.SeedDemoData, app.Logger);
    }
    catch (Exception ex) when (ex is Microsoft.Data.SqlClient.SqlException or InvalidOperationException && dbOptions.Provider != "Sqlite")
    {
        app.Logger.LogCritical(ex,
            "Impossible de se connecter à SQL Server. Vérifiez « ConnectionStrings:Default » (SQL Server LocalDB doit être installé) " +
            "ou lancez l'API avec le profil « http-sqlite » (Database__Provider=Sqlite) pour un essai sans SQL Server.");
        throw;
    }
}

// ------------------------------------------------------------ Pipeline
app.UseMiddleware<ExceptionHandlingMiddleware>();
if (!app.Environment.IsDevelopment() && !app.Environment.IsEnvironment("Testing"))
{
    app.UseHsts();
    app.UseHttpsRedirection();
}
app.Use(async (ctx, next) =>
{
    ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
    ctx.Response.Headers["X-Frame-Options"] = "DENY";
    ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
    await next();
});
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(c => c.DocumentTitle = "ITBS – Documentation de l'API");
}
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.MapGet("/api/health", () => Results.Ok(new { statut = "OK", version = "1.0.0", horodatage = DateTime.UtcNow })).AllowAnonymous();
app.Run();

public partial class Program { }
