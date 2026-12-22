using Cayeshni.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Cayeshni.Infrastructure.Services;

/// <summary>
/// Once a day, deletes old unconfirmed accounts and sessions that have ended.
/// </summary>
public class UnverifiedUserCleanupService : BackgroundService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<UnverifiedUserCleanupService> _logger;

    public UnverifiedUserCleanupService(IServiceProvider serviceProvider, ILogger<UnverifiedUserCleanupService> logger)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await CleanUpAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                // An error that leaves this method stops the whole API, so wait for the next run instead.
                _logger.LogError(ex, "Deleting old accounts and sessions failed. Trying again in 24 hours");
            }

            await Task.Delay(TimeSpan.FromHours(24), stoppingToken);
        }
    }

    public async Task CleanUpAsync(CancellationToken ct)
    {
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var now = DateTime.UtcNow;
        var cutoff = now.AddDays(-3);

        await db.Users
            .Where(u => !u.EmailConfirmed && u.CreatedAt < cutoff)
            .ExecuteDeleteAsync(ct);

        await db.UserSessions
            .Where(s => s.ExpiresAt < now)
            .ExecuteDeleteAsync(ct);
    }
}

