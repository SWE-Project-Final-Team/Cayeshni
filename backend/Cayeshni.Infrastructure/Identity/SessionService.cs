using System.Security.Cryptography;
using System.Text;
using Cayeshni.Infrastructure.Persistence;
using Cayeshni.Infrastructure.Persistence.Options;
using Microsoft.EntityFrameworkCore;

namespace Cayeshni.Infrastructure.Identity;

public class SessionService
{
    private readonly AppDbContext _context;
    private readonly JwtOptions _jwtOptions;

    public SessionService(AppDbContext context, JwtOptions jwtOptions)
    {
        _context = context;
        _jwtOptions = jwtOptions;
    }

    /// <summary>Returns the refresh token. It is not stored, so it cannot be read again later.</summary>
    public async Task<string> StartAsync(AppUser user)
    {
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

        _context.UserSessions.Add(new UserSession
        {
            UserId = user.Id,
            TokenHash = Hash(token),
            SecurityStamp = user.SecurityStamp ?? string.Empty,
            ExpiresAt = DateTime.UtcNow.Add(_jwtOptions.RefreshExpiry)
        });
        await _context.SaveChangesAsync();

        return token;
    }

    /// <summary>Starts the days without use again. Returns null when the session is over.</summary>
    public async Task<AppUser?> RenewAsync(string token)
    {
        var hash = Hash(token);
        var now = DateTime.UtcNow;

        var user = await _context.UserSessions
            .Where(s => s.TokenHash == hash && s.ExpiresAt > now)
            .Join(_context.Users, s => s.UserId, u => u.Id, (s, u) => new { Session = s, User = u })
            .Where(x => x.Session.SecurityStamp == x.User.SecurityStamp)
            .Select(x => x.User)
            .AsNoTracking()
            .FirstOrDefaultAsync();

        if (user is null)
            return null;

        // Changes nothing when a sign-out removed the session a moment ago
        var renewed = await _context.UserSessions
            .Where(s => s.TokenHash == hash)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.ExpiresAt, now.Add(_jwtOptions.RefreshExpiry)));

        return renewed == 1 ? user : null;
    }

    /// <summary>Keeps this one session after its own user chose a new password.</summary>
    public async Task KeepAsync(AppUser user, string token)
    {
        var hash = Hash(token);
        await _context.UserSessions
            .Where(s => s.TokenHash == hash && s.UserId == user.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.SecurityStamp, user.SecurityStamp));
    }

    public async Task EndAsync(string token)
    {
        var hash = Hash(token);
        await _context.UserSessions.Where(s => s.TokenHash == hash).ExecuteDeleteAsync();
    }

    public async Task EndAllAsync(Guid userId)
    {
        await _context.UserSessions.Where(s => s.UserId == userId).ExecuteDeleteAsync();
    }

    private static string Hash(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
