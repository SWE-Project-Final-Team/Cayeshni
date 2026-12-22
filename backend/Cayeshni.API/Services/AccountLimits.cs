using Cayeshni.Application.Common.Exceptions;
using Microsoft.Extensions.Caching.Memory;

namespace Cayeshni.API.Services;

/// <summary>
/// Limits per email address, on top of the limits per visitor. They count the same way whether
/// or not the account exists, so the reply says nothing about who is registered.
/// Counts are kept in memory, which is enough while the API runs as one instance.
/// </summary>
public sealed class AccountLimits : IDisposable
{
    public const int SignInAttempts = 10;
    public const int Emails = 5;
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(10);

    private readonly MemoryCache _counts = new(new MemoryCacheOptions());
    private readonly Lock _lock = new();

    /// <summary>Call before checking the password, so tries sent at the same moment all count.</summary>
    public void CountSignIn(string? email) => Count("sign-in", email, SignInAttempts);

    /// <summary>A correct password starts the count again, so signing in and out is never limited.</summary>
    public void ClearSignIn(string? email)
    {
        lock (_lock)
            _counts.Remove(Key("sign-in", email));
    }

    public void CountEmail(string? email) => Count("email", email, Emails);

    private void Count(string action, string? email, int limit)
    {
        lock (_lock)
        {
            var counter = _counts.GetOrCreate(Key(action, email), entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = Window;
                return new Counter();
            })!;

            if (counter.Value >= limit)
                throw new TooManyRequestsException(Window);

            counter.Value++;
        }
    }

    private static (string, string) Key(string action, string? email) =>
        (action, (email ?? "").Trim().ToUpperInvariant());

    public void Dispose() => _counts.Dispose();

    private sealed class Counter
    {
        public int Value;
    }
}
