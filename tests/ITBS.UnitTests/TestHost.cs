using ITBS.Application;
using ITBS.Application.Abstractions;
using ITBS.Application.Services;
using ITBS.Contracts;
using ITBS.Domain.Entities;
using ITBS.Infrastructure.Data;
using ITBS.Infrastructure.FileStorage;
using ITBS.Infrastructure.Pdf;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ITBS.UnitTests;

/// <summary>
/// Hôte de test : vraie base SQLite (fichier temporaire), vrais services applicatifs, vrai stockage
/// chiffré, jeu de démonstration complet. Seuls l'horloge, le hachage (pour la vitesse) et l'envoi
/// d'e-mails sont remplacés.
/// </summary>
public sealed class TestHost : IAsyncDisposable
{
    /// <summary>Lundi 7 décembre 2026, 10h00 (heure locale de l'établissement).</summary>
    public static readonly DateTime Now = new(2026, 12, 7, 10, 0, 0, DateTimeKind.Unspecified);

    private readonly string _dir;
    public ServiceProvider Services { get; }
    public FixedClock Clock { get; } = new(Now);
    public TestCurrentUser CurrentUser { get; } = new();
    public FakeEmailQueue Emails { get; } = new();

    private TestHost(string dir, ServiceProvider services)
    {
        _dir = dir;
        Services = services;
    }

    public static async Task<TestHost> CreateAsync(bool demo = true)
    {
        var dir = Path.Combine(Path.GetTempPath(), "itbs-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var services = new ServiceCollection();
        TestHost? host = null;
        services.AddLogging(b => b.SetMinimumLevel(LogLevel.Warning));
        services.AddDbContext<AppDbContext>(o => o.UseSqlite($"Data Source={Path.Combine(dir, "itbs.db")};Default Timeout=60"));
        services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());
        services.AddSingleton<IClock>(_ => host!.Clock);
        services.AddSingleton<ICurrentUser>(_ => host!.CurrentUser);
        services.AddSingleton<IEmailQueue>(_ => host!.Emails);
        services.AddSingleton<IPasswordHasher, FastHasher>();
        services.AddSingleton<ITokenService, FakeTokenService>();
        services.AddSingleton<IOptions<StorageOptions>>(Options.Create(new StorageOptions
        {
            RootPath = Path.Combine(dir, "documents"),
            EncryptionKey = Convert.ToBase64String(new byte[32].Select((_, i) => (byte)(i * 7 + 3)).ToArray())
        }));
        services.AddSingleton<IFileStorage, EncryptedFileStorage>();
        services.AddSingleton<ICertificateGenerator, PdfCertificateGenerator>();
        services.AddScoped<IEmailSender, NullEmailSender>();
        services.AddScoped<ISmsSender, NullSmsSender>();
        services.AddScoped<IBookingLock, BookingLock>();
        services.AddSingleton(Options.Create(new AppOptions { PublicBaseUrl = "http://test.local", ExposeOtpInDevelopment = true }));
        services.AddApplicationServices();

        host = new TestHost(dir, services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true }));
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
        await SeedData.SeedReferenceAsync(db, hasher, host.Clock);
        if (demo)
            await SeedData.SeedDemoAsync(db, hasher, scope.ServiceProvider.GetRequiredService<IFileStorage>(), host.Clock);
        return host;
    }

    public Scope NewScope() => new(Services.CreateScope());

    /// <summary>Exécute une action dans une portée DI neuve (= une requête HTTP).</summary>
    public async Task<T> RunAsync<TService, T>(Func<TService, Task<T>> action) where TService : notnull
    {
        using var scope = Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<TService>());
    }

    public async Task RunAsync<TService>(Func<TService, Task> action) where TService : notnull
    {
        using var scope = Services.CreateScope();
        await action(scope.ServiceProvider.GetRequiredService<TService>());
    }

    public async Task<T> QueryAsync<T>(Func<AppDbContext, Task<T>> query)
    {
        using var scope = Services.CreateScope();
        return await query(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    public Task<int> UserIdAsync(string email) =>
        QueryAsync(db => db.Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync());

    public Task<int> UserIdByCinAsync(string cin) =>
        QueryAsync(db => db.Students.Where(s => s.Cin == cin).Select(s => s.UserId).SingleAsync());

    public Task<int> AdminIdAsync() => UserIdAsync("admin@itbs.tn");

    public Task<TrainingRequest> RequestByTitleAsync(string titleStart) =>
        QueryAsync(db => db.TrainingRequests.Include(r => r.Groups).Include(r => r.Slots)
            .AsNoTracking().SingleAsync(r => r.Title.StartsWith(titleStart)));

    public Task<Classroom> RoomAsync(string nameStart) =>
        QueryAsync(db => db.Classrooms.AsNoTracking().SingleAsync(c => c.Name.StartsWith(nameStart)));

    public Task<AcademicGroup> GroupAsync(string name) =>
        QueryAsync(db => db.Groups.AsNoTracking().SingleAsync(g => g.Name == name));

    public Task<RegistrationApplication> ApplicationOfAsync(string cin) =>
        QueryAsync(db => db.Applications.Include(a => a.Documents).ThenInclude(d => d.DocumentType)
            .AsNoTracking().Where(a => a.Student.Cin == cin).OrderByDescending(a => a.Id).FirstAsync());

    public async ValueTask DisposeAsync()
    {
        await Services.DisposeAsync();
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); }
        catch (IOException) { /* fichier encore verrouillé par l'OS : le dossier temporaire sera nettoyé plus tard */ }
    }

    public sealed class Scope : IDisposable
    {
        private readonly IServiceScope _scope;
        public Scope(IServiceScope scope) => _scope = scope;
        public T Get<T>() where T : notnull => _scope.ServiceProvider.GetRequiredService<T>();
        public void Dispose() => _scope.Dispose();
    }
}

public sealed class FixedClock : IClock
{
    public FixedClock(DateTime localNow) => LocalNow = localNow;
    public DateTime LocalNow { get; set; }
    /// <summary>Tunisie : UTC+1 toute l'année.</summary>
    public DateTime UtcNow => DateTime.SpecifyKind(LocalNow.AddHours(-1), DateTimeKind.Utc);
}

public sealed class TestCurrentUser : ICurrentUser
{
    public int? UserId { get; set; }
    public UserRole? Role { get; set; }
}

public sealed class FakeEmailQueue : IEmailQueue
{
    public List<EmailMessage> Sent { get; } = new();
    public void Enqueue(EmailMessage message) { lock (Sent) Sent.Add(message); }
}

/// <summary>Hachage rapide pour les tests (BCrypt est testé séparément).</summary>
public sealed class FastHasher : IPasswordHasher
{
    public string Hash(string secret) => "test$" + secret;
    public bool Verify(string secret, string hash) => hash == "test$" + secret;
}

public sealed class FakeTokenService : ITokenService
{
    public (string Token, DateTime ExpiresAtUtc) CreateToken(User user) => ($"token-{user.Id}-{user.SecurityStamp}", DateTime.UtcNow.AddHours(1));
}

public sealed class NullEmailSender : IEmailSender
{
    public bool IsConfigured => false;
    public Task SendAsync(string to, string subject, string htmlBody, CancellationToken ct = default) => Task.CompletedTask;
}

public sealed class NullSmsSender : ISmsSender
{
    public bool IsConfigured => false;
    public Task SendAsync(string phone, string message, CancellationToken ct = default) => Task.CompletedTask;
}
