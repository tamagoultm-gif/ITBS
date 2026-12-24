using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ITBS.Contracts;
using ITBS.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ITBS.IntegrationTests;

/// <summary>API complète (pipeline, JWT, politiques, middleware d'erreurs) sur une base SQLite temporaire.</summary>
public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "itbs-api-tests", Guid.NewGuid().ToString("N"));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        Directory.CreateDirectory(_dir);
        builder.UseEnvironment("Testing");
        builder.UseSetting("Database:Provider", "Sqlite");
        builder.UseSetting("ConnectionStrings:Default", $"Data Source={Path.Combine(_dir, "itbs.db")}");
        builder.UseSetting("Storage:RootPath", Path.Combine(_dir, "documents"));
        builder.UseSetting("Jwt:SigningKey", Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(48)));
        builder.UseSetting("RateLimiting:AuthPerMinute", "1000");
        builder.UseSetting("App:ExposeOtpInDevelopment", "true");
        builder.UseSetting("App:PublicBaseUrl", "http://localhost");
        builder.UseSetting("Smtp:DevOutboxPath", Path.Combine(_dir, "outbox"));
        builder.UseSetting("Sms:DevOutboxPath", Path.Combine(_dir, "outbox"));
        builder.ConfigureServices(s => s.AddTransient<IStartupFilter, ResponseBodyCompatFilter>());
    }

    /// <summary>
    /// Le serveur de test (package Microsoft.AspNetCore.TestHost 8) ne fournit pas PipeWriter.UnflushedBytes,
    /// exigé par System.Text.Json lorsque les tests s'exécutent sur un runtime plus récent (RollForward, ex. .NET 10
    /// installé seul avec Visual Studio 2026). On intercale un PipeWriter standard au-dessus du flux de réponse :
    /// sans effet sur le comportement testé, et sans incidence en production (Kestrel n'est pas concerné).
    /// </summary>
    private sealed class ResponseBodyCompatFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, nextMiddleware) =>
            {
                var original = context.Features.Get<IHttpResponseBodyFeature>()!;
                var compat = new StreamResponseBodyFeature(original.Stream, original);
                context.Features.Set<IHttpResponseBodyFeature>(compat);
                try
                {
                    await nextMiddleware();
                    await compat.CompleteAsync();
                }
                finally
                {
                    context.Features.Set(original);
                }
            });
            next(app);
        };
    }

    public async Task InitializeAsync()
    {
        var logger = Services.GetRequiredService<ILoggerFactory>().CreateLogger("tests");
        await DbInitializer.InitializeAsync(Services, seedDemo: true, logger);
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }
}

public class ApiTests : IClassFixture<ApiFactory>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly ApiFactory _factory;
    public ApiTests(ApiFactory factory) => _factory = factory;

    private async Task<(HttpClient Client, AuthResponse Auth)> LoginAsync(string identifier, string password)
    {
        var client = _factory.CreateClient();
        var res = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest { Identifier = identifier, Password = password });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var auth = (await res.Content.ReadFromJsonAsync<AuthResponse>(Json))!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
        return (client, auth);
    }

    [Fact]
    public async Task Health_endpoint_is_public()
    {
        var res = await _factory.CreateClient().GetAsync("/api/health");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
    }

    [Fact]
    public async Task Students_log_in_with_their_cin()
    {
        var (_, auth) = await LoginAsync("55555555", "Etudiant@2026");
        Assert.Equal(UserRole.Student, auth.User.Role);
        Assert.Equal("Sarra AYARI", auth.User.FullName);
    }

    [Fact]
    public async Task Wrong_credentials_return_a_french_problem()
    {
        var res = await _factory.CreateClient().PostAsJsonAsync("/api/auth/login", new LoginRequest { Identifier = "admin@itbs.tn", Password = "faux" });
        Assert.True(res.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.UnprocessableEntity or HttpStatusCode.BadRequest);
        var body = await res.Content.ReadAsStringAsync();
        Assert.Contains("Identifiant ou mot de passe incorrect", body);
        Assert.StartsWith("application/problem+json", res.Content.Headers.ContentType?.MediaType ?? "application/problem+json");
    }

    [Fact]
    public async Task Anonymous_requests_are_rejected()
    {
        var res = await _factory.CreateClient().GetAsync("/api/admin/dossiers");
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Theory]
    [InlineData("55555555", "Etudiant@2026", "/api/admin/dossiers")]
    [InlineData("55555555", "Etudiant@2026", "/api/admin/salles")]
    [InlineData("enseignant@itbs.tn", "Enseignant@2026", "/api/admin/tableau-de-bord")]
    [InlineData("enseignant@itbs.tn", "Enseignant@2026", "/api/dossiers")]
    [InlineData("admin@itbs.tn", "Admin@2026", "/api/superadmin/utilisateurs")]
    public async Task Role_based_access_control(string identifier, string password, string url)
    {
        var (client, _) = await LoginAsync(identifier, password);
        var res = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Theory]
    [InlineData("admin@itbs.tn", "Admin@2026", "/api/admin/tableau-de-bord")]
    [InlineData("superadmin@itbs.tn", "SuperAdmin@2026", "/api/superadmin/utilisateurs")]
    [InlineData("enseignant@itbs.tn", "Enseignant@2026", "/api/enseignant/tableau-de-bord")]
    [InlineData("55555555", "Etudiant@2026", "/api/etudiant/tableau-de-bord")]
    [InlineData("55555555", "Etudiant@2026", "/api/calendrier")]
    public async Task Each_role_reaches_its_own_space(string identifier, string password, string url)
    {
        var (client, _) = await LoginAsync(identifier, password);
        var res = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
    }

    [Fact]
    public async Task A_student_cannot_download_another_students_document()
    {
        var (owner, _) = await LoginAsync("33333333", "Etudiant@2026");
        var app = (await owner.GetFromJsonAsync<ApplicationDto>("/api/dossiers/courant", Json))!;
        var docId = app.Documents.First(d => d.DocumentId is not null).DocumentId!.Value;

        var own = await owner.GetAsync($"/api/documents/{docId}/contenu");
        Assert.Equal(HttpStatusCode.OK, own.StatusCode);
        Assert.Equal("application/pdf", own.Content.Headers.ContentType?.MediaType);
        Assert.Contains("no-store", own.Headers.CacheControl?.ToString() ?? "");

        var (intruder, _) = await LoginAsync("11111111", "Etudiant@2026");
        var res = await intruder.GetAsync($"/api/documents/{docId}/contenu");
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);

        var (teacher, _) = await LoginAsync("enseignant@itbs.tn", "Enseignant@2026");
        Assert.Equal(HttpStatusCode.Forbidden, (await teacher.GetAsync($"/api/documents/{docId}/contenu")).StatusCode);
    }

    [Fact]
    public async Task Changing_the_password_revokes_existing_tokens()
    {
        var (client, auth) = await LoginAsync("s.trabelsi@itbs.tn", "Enseignant@2026");
        var stale = auth.Token;
        var res = await client.PostAsJsonAsync("/api/auth/change-password", new ChangePasswordRequest
        {
            CurrentPassword = "Enseignant@2026", NewPassword = "Nouveau@2027", ConfirmPassword = "Nouveau@2027"
        });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        var old = _factory.CreateClient();
        old.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", stale);
        Assert.Equal(HttpStatusCode.Unauthorized, (await old.GetAsync("/api/enseignant/tableau-de-bord")).StatusCode);

        var (fresh, _) = await LoginAsync("s.trabelsi@itbs.tn", "Nouveau@2027");
        Assert.Equal(HttpStatusCode.OK, (await fresh.GetAsync("/api/enseignant/tableau-de-bord")).StatusCode);
    }

    [Fact]
    public async Task Invalid_input_returns_french_validation_errors()
    {
        var res = await _factory.CreateClient().PostAsJsonAsync("/api/auth/register", new RegisterRequest
        {
            Cin = "12", FirstName = "", LastName = "", Email = "pas-un-email", Password = "x", ConfirmPassword = "y"
        });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        var body = await res.Content.ReadAsStringAsync();
        Assert.Contains("8 chiffres", body);
    }

    [Fact]
    public async Task Rg3_conflict_is_returned_as_409_with_french_message()
    {
        var (admin, _) = await LoginAsync("admin@itbs.tn", "Admin@2026");
        var requests = (await admin.GetFromJsonAsync<List<TrainingRequestDto>>("/api/formations/demandes", Json))!;
        var python = requests.Single(r => r.Title.StartsWith("Python"));
        var rooms = (await admin.GetFromJsonAsync<List<ClassroomDto>>("/api/admin/salles", Json))!;
        var lab = rooms.Single(r => r.Name.StartsWith("B202"));

        var res = await admin.PostAsJsonAsync($"/api/admin/formations/demandes/{python.Id}/accepter", new AcceptTrainingRequest { ClassroomId = lab.Id });
        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
        Assert.Contains("RG3", await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Certificate_is_downloadable_and_publicly_verifiable()
    {
        var (student, _) = await LoginAsync("55555555", "Etudiant@2026");
        var app = (await student.GetFromJsonAsync<ApplicationDto>("/api/dossiers/courant", Json))!;
        Assert.Equal(ApplicationStatus.Valide, app.Status);
        var pdf = await student.GetAsync($"/api/dossiers/{app.Id}/attestation");
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType?.MediaType);

        var unknown = await _factory.CreateClient().GetAsync("/api/public/attestations/INEXISTANT0000000000");
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [Fact]
    public async Task Security_headers_are_present()
    {
        var res = await _factory.CreateClient().GetAsync("/api/health");
        Assert.True(res.Headers.Contains("X-Content-Type-Options"));
    }
}
