using ITBS.Application;
using ITBS.Application.Abstractions;
using ITBS.Application.Services;
using ITBS.Infrastructure.Data;
using ITBS.Infrastructure.FileStorage;
using ITBS.Infrastructure.Messaging;
using ITBS.Infrastructure.Pdf;
using ITBS.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ITBS.Infrastructure;

public class DatabaseOptions
{
    public const string Section = "Database";
    /// <summary>« SqlServer » (cible) ou « Sqlite » (repli de développement sans SQL Server).</summary>
    public string Provider { get; set; } = "SqlServer";
    public bool SeedDemoData { get; set; } = true;
}

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<AppOptions>(configuration.GetSection("App"));
        services.Configure<JwtOptions>(configuration.GetSection(JwtOptions.Section));
        services.Configure<SmtpOptions>(configuration.GetSection(SmtpOptions.Section));
        services.Configure<SmsOptions>(configuration.GetSection(SmsOptions.Section));
        services.Configure<StorageOptions>(configuration.GetSection(StorageOptions.Section));
        services.Configure<DatabaseOptions>(configuration.GetSection(DatabaseOptions.Section));

        var dbOptions = configuration.GetSection(DatabaseOptions.Section).Get<DatabaseOptions>() ?? new DatabaseOptions();
        var connectionString = configuration.GetConnectionString("Default")
                               ?? throw new InvalidOperationException("La chaîne de connexion « ConnectionStrings:Default » est manquante.");
        services.AddDbContext<AppDbContext>(o =>
        {
            if (dbOptions.Provider.Equals("Sqlite", StringComparison.OrdinalIgnoreCase))
                o.UseSqlite(connectionString);
            else
                o.UseSqlServer(connectionString, sql => sql.EnableRetryOnFailure(3).MigrationsAssembly(typeof(AppDbContext).Assembly.FullName));
        });
        services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());

        services.AddSingleton<IClock, SystemClock>();
        services.AddSingleton<IPasswordHasher, BCryptPasswordHasher>();
        services.AddSingleton<ITokenService, JwtTokenService>();
        services.AddSingleton<IFileStorage, EncryptedFileStorage>();
        services.AddSingleton<ICertificateGenerator, PdfCertificateGenerator>();
        services.AddScoped<IEmailSender, MailKitEmailSender>();
        services.AddScoped<ISmsSender, HttpSmsSender>();
        services.AddScoped<IBookingLock, BookingLock>();
        services.AddSingleton<EmailQueue>();
        services.AddSingleton<IEmailQueue>(sp => sp.GetRequiredService<EmailQueue>());
        services.AddHttpClient("sms", c => c.Timeout = TimeSpan.FromSeconds(15));
        services.AddHostedService<EmailBackgroundService>();
        services.AddHostedService<SessionCompletionService>();

        services.AddApplicationServices();
        return services;
    }
}

/// <summary>Création / migration de la base et données initiales.</summary>
public static class DbInitializer
{
    public static async Task InitializeAsync(IServiceProvider services, bool seedDemo, ILogger logger)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (db.Database.IsSqlServer())
        {
            logger.LogInformation("Application des migrations SQL Server…");
            await db.Database.MigrateAsync();
        }
        else
        {
            logger.LogInformation("Base SQLite de développement : création du schéma si nécessaire…");
            await db.Database.EnsureCreatedAsync();
        }

        if (await db.Users.AnyAsync()) return;
        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
        var clock = scope.ServiceProvider.GetRequiredService<IClock>();
        await SeedData.SeedReferenceAsync(db, hasher, clock);
        if (seedDemo)
        {
            logger.LogInformation("Insertion des données de démonstration…");
            await SeedData.SeedDemoAsync(db, hasher, scope.ServiceProvider.GetRequiredService<IFileStorage>(), clock);
        }
        logger.LogInformation("Base initialisée.");
    }
}

/// <summary>Fabrique utilisée par « dotnet ef » pour générer les migrations SQL Server.</summary>
public class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer("Server=(localdb)\\MSSQLLocalDB;Database=ITBS;Trusted_Connection=True;TrustServerCertificate=True")
            .Options;
        return new AppDbContext(options);
    }
}
