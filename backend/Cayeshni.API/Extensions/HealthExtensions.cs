using Cayeshni.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Cayeshni.API.Extensions;

public static class HealthExtensions
{
    // Some uptime services ask with HEAD instead of GET.
    private static readonly string[] Methods = ["GET", "HEAD"];

    public static void MapHealthEndpoints(this WebApplication app)
    {
        // Safe to call often. It leaves the database alone, so a sleeping database stays asleep.
        app.MapMethods("/health", Methods, () => Results.Ok("healthy"));

        // Also asks the database. Call it rarely, because each call wakes the database up.
        app.MapMethods("/health/ready", Methods, async (AppDbContext db, CancellationToken ct) =>
            await CanConnectAsync(db, ct)
                ? Results.Ok("ready")
                : Results.Text("database unavailable", statusCode: StatusCodes.Status503ServiceUnavailable));
    }

    /// <summary>Opens a new connection without retries, so the answer is quick and never comes from an old connection.</summary>
    private static async Task<bool> CanConnectAsync(AppDbContext db, CancellationToken ct)
    {
        var settings = new NpgsqlConnectionStringBuilder(db.Database.GetConnectionString())
        {
            Pooling = false,
            Timeout = 5
        };

        try
        {
            await using var connection = new NpgsqlConnection(settings.ConnectionString);
            await connection.OpenAsync(ct);
            return true;
        }
        catch (NpgsqlException)
        {
            return false;
        }
    }
}
