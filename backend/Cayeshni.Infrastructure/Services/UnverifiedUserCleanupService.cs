using Cayeshni.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Cayeshni.Infrastructure.Services;

/// <summary>
/// Periodically deletes unconfirmed accounts older than the cutoff (matches backend_ref behavior).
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
                await DeleteOldAccountsAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                // An error that leaves this method stops the whole API, so wait for the next run instead.
                _logger.LogError(ex, "Deleting old unconfirmed accounts failed. Trying again in 24 hours");
            }

            await Task.Delay(TimeSpan.FromHours(24), stoppingToken);
        }
    }

    private async Task DeleteOldAccountsAsync(CancellationToken ct)
    {
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var cutoff = DateTime.UtcNow.AddDays(-3);

        await db.Users
            .Where(u => !u.EmailConfirmed && u.CreatedAt < cutoff)
            .ExecuteDeleteAsync(ct);
    }
}

