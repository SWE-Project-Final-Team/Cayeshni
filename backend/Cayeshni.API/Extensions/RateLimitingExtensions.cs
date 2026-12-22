using System.Net;
using System.Net.Sockets;
using System.Threading.RateLimiting;
using Cayeshni.API.Services;

namespace Cayeshni.API.Extensions;

/// <summary>Names of the per-visitor limits. Each visitor has their own count for each name.</summary>
public static class RateLimits
{
    public const string SignIn = "sign-in";
    public const string Register = "register";
    public const string Email = "email";
    public const string JoinGroup = "join-group";
}

public static class RateLimitingExtensions
{
    /// <summary>
    /// Setting with the name of the header that holds the visitor's address.
    /// Set it only where the hosting proxy always writes that header itself.
    /// </summary>
    public const string ClientIpHeaderSetting = "RateLimiting:ClientIpHeader";

    private static readonly TimeSpan Window = TimeSpan.FromMinutes(10);

    public static IServiceCollection AddApiRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        var clientIpHeader = configuration[ClientIpHeaderSetting];

        services.AddSingleton<AccountLimits>();

        services.AddRateLimiter(options =>
        {
            options.OnRejected = async (context, ct) =>
            {
                var response = context.HttpContext.Response;
                response.StatusCode = StatusCodes.Status429TooManyRequests;
                response.Headers.RetryAfter = ((int)Window.TotalSeconds).ToString();
                await response.WriteAsJsonAsync(new
                {
                    status = StatusCodes.Status429TooManyRequests,
                    message = "Too many attempts. Please wait a few minutes and try again.",
                    traceId = context.HttpContext.TraceIdentifier
                }, ct);
            };

            // Many people can share one address (Wi-Fi, mobile networks), so these are generous.
            // AccountLimits holds the strict limits for one account.
            AddLimit(RateLimits.SignIn, 100);
            AddLimit(RateLimits.Register, 30);
            AddLimit(RateLimits.Email, 20);
            AddLimit(RateLimits.JoinGroup, 60);

            void AddLimit(string name, int permits) =>
                options.AddPolicy(name, context => RateLimitPartition.GetFixedWindowLimiter(
                    GetVisitor(context, clientIpHeader),
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = permits,
                        Window = Window,
                        QueueLimit = 0
                    }));
        });

        return services;
    }

    public static string GetVisitor(HttpContext context, string? clientIpHeader)
    {
        var address = context.Connection.RemoteIpAddress;

        if (!string.IsNullOrWhiteSpace(clientIpHeader) &&
            IPAddress.TryParse(context.Request.Headers[clientIpHeader].ToString(), out var fromProxy))
            address = fromProxy;

        if (address is null)
            return "unknown";

        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();

        if (address.AddressFamily != AddressFamily.InterNetworkV6)
            return address.ToString();

        // One home or phone gets a whole /64 block of IPv6 addresses, so count the block.
        var bytes = address.GetAddressBytes();
        Array.Clear(bytes, 8, 8);
        return new IPAddress(bytes).ToString();
    }
}
