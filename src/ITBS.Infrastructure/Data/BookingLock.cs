using ITBS.Application.Abstractions;
using ITBS.Application.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ITBS.Infrastructure.Data;

/// <summary>
/// RG6 – verrou de réservation. Un sémaphore sérialise les acceptations dans le processus ;
/// sous SQL Server, sp_getapplock (portée transaction) les sérialise aussi entre plusieurs
/// instances de l'API. Les règles RG1/RG3 sont ensuite revérifiées dans la même transaction.
/// </summary>
public class BookingLock : IBookingLock
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private readonly AppDbContext _db;

    public BookingLock(AppDbContext db) => _db = db;

    public async Task<IAsyncDisposable> AcquireAsync(CancellationToken ct = default)
    {
        if (!await Gate.WaitAsync(TimeSpan.FromSeconds(30), ct))
            throw new TimeoutException("Le service de réservation est occupé, réessayez dans quelques instants.");
        try
        {
            if (_db.Database.IsSqlServer() && _db.Database.CurrentTransaction is not null)
            {
                await _db.Database.ExecuteSqlRawAsync(
                    "DECLARE @r int; EXEC @r = sp_getapplock @Resource = 'itbs-classroom-booking', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 15000; " +
                    "IF @r < 0 THROW 51000, 'Verrou de réservation indisponible.', 1;", ct);
            }
        }
        catch
        {
            Gate.Release();
            throw;
        }
        return new Releaser();
    }

    private sealed class Releaser : IAsyncDisposable
    {
        private int _released;
        public ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0) Gate.Release();
            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>Tâche périodique : passe les séances terminées en « Réalisée ».</summary>
public class SessionCompletionService : BackgroundService
{
    private readonly IServiceProvider _services;
    private readonly ILogger<SessionCompletionService> _logger;

    public SessionCompletionService(IServiceProvider services, ILogger<SessionCompletionService> logger)
    {
        _services = services; _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _services.CreateScope();
                var count = await scope.ServiceProvider.GetRequiredService<TrainingService>().CompletePastSessionsAsync(stoppingToken);
                if (count > 0) _logger.LogInformation("{Count} séance(s) passée(s) en « Réalisée »", count);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Échec de la mise à jour des séances réalisées");
            }
            try { await Task.Delay(TimeSpan.FromMinutes(10), stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }
}
