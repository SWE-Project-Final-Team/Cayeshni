using System.Net;
using System.Reflection;
using Cayeshni.API.Controllers;
using Cayeshni.API.Extensions;
using Cayeshni.API.Services;
using Cayeshni.Application.Common.Exceptions;
using Cayeshni.Application.Features.Auth;
using Cayeshni.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Cayeshni.Tests.Auth;

public class RateLimitTests
{
    [Fact]
    public void SignIn_StopsAfterTheLimit_ForThatAccountOnly()
    {
        using var limits = new AccountLimits();

        for (var i = 0; i < AccountLimits.SignInAttempts; i++)
            limits.CountSignIn("ali@test.com");

        // Spaces and capitals are the same account.
        Assert.Throws<TooManyRequestsException>(() => limits.CountSignIn(" ALI@test.com "));
        limits.CountSignIn("bob@test.com");
    }

    [Fact]
    public async Task SignIn_WithTheRightPassword_IsNeverLimited()
    {
        await using var ctx = AuthTestHelpers.CreateContext();
        var identity = AuthTestHelpers.CreateIdentityService(ctx);
        await identity.RegisterAsync(new RegisterDto("ali@test.com", "Ali", "Secret123!", Currency.USD));
        var controller = AuthTestHelpers.CreateController(identity);

        for (var i = 0; i < AccountLimits.SignInAttempts * 2; i++)
            await controller.Login(new LoginDto("ali@test.com", "Secret123!"));

        // Wrong passwords still count from the start, and then even the right one waits.
        for (var i = 0; i < AccountLimits.SignInAttempts; i++)
            await Assert.ThrowsAsync<UnauthorizedException>(() => controller.Login(new LoginDto("ali@test.com", "wrong")));
        await Assert.ThrowsAsync<TooManyRequestsException>(() => controller.Login(new LoginDto("ali@test.com", "Secret123!")));
    }

    [Fact]
    public void SignIn_CountsTriesSentAtTheSameMoment()
    {
        using var limits = new AccountLimits();
        var allowed = 0;

        Parallel.For(0, 200, _ =>
        {
            try
            {
                limits.CountSignIn("ali@test.com");
                Interlocked.Increment(ref allowed);
            }
            catch (TooManyRequestsException) { }
        });

        Assert.Equal(AccountLimits.SignInAttempts, allowed);
    }

    [Fact]
    public void Emails_StopAfterTheLimit_ForThatAccountOnly()
    {
        using var limits = new AccountLimits();

        for (var i = 0; i < AccountLimits.Emails; i++)
            limits.CountEmail("ali@test.com");

        Assert.Throws<TooManyRequestsException>(() => limits.CountEmail("ali@test.com"));
        limits.CountEmail("bob@test.com");
        limits.CountSignIn("ali@test.com");
    }

    [Fact]
    public async Task EachVisitor_HasTheirOwnLimit()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [RateLimitingExtensions.ClientIpHeaderSetting] = "X-Real-IP"
        });
        builder.Services.AddApiRateLimiting(builder.Configuration);

        await using var app = builder.Build();
        app.UseRateLimiter();
        app.MapGet("/", () => "ok").RequireRateLimiting(RateLimits.Email);
        await app.StartAsync();

        using var http = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        async Task<HttpResponseMessage> From(string address)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/");
            request.Headers.Add("X-Real-IP", address);
            return await http.SendAsync(request);
        }

        for (var i = 0; i < 20; i++)
            Assert.Equal(HttpStatusCode.OK, (await From("203.0.113.1")).StatusCode);

        var refused = await From("203.0.113.1");
        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.NotNull(refused.Headers.RetryAfter);
        Assert.Contains("Too many attempts", await refused.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, (await From("203.0.113.2")).StatusCode);
    }

    [Theory]
    [InlineData(null, "203.0.113.9", "10.0.0.1")]          // not configured, so a sent header is ignored
    [InlineData("X-Real-IP", "203.0.113.9", "203.0.113.9")]
    [InlineData("X-Real-IP", "not an address", "10.0.0.1")]
    [InlineData("X-Real-IP", "", "10.0.0.1")]
    [InlineData("X-Real-IP", "::ffff:203.0.113.9", "203.0.113.9")]
    [InlineData("X-Real-IP", "2001:db8:1:2:3:4:5:6", "2001:db8:1:2::")]
    public void Visitor_ComesFromTheTrustedHeaderOnly(string? setting, string sent, string expected)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse("10.0.0.1");
        context.Request.Headers["X-Real-IP"] = sent;

        Assert.Equal(expected, RateLimitingExtensions.GetVisitor(context, setting));
    }

    [Theory]
    [InlineData("the secret", "the secret", "198.51.100.7")]
    [InlineData("the secret", "a guess", "203.0.113.9")]
    [InlineData("the secret", "", "203.0.113.9")]
    [InlineData("", "", "203.0.113.9")]                    // no secret configured, so nobody is trusted
    [InlineData(null, "the secret", "203.0.113.9")]
    public void VisitorAddressFromTheWebApp_NeedsTheSecret(string? secret, string sent, string expected)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse("10.0.0.1");
        context.Request.Headers["X-Real-IP"] = "203.0.113.9";
        context.Request.Headers["X-Visitor-Address"] = "198.51.100.7";
        context.Request.Headers["X-Proxy-Secret"] = sent;

        Assert.Equal(expected, RateLimitingExtensions.GetVisitor(context, "X-Real-IP", secret));
    }

    [Fact]
    public void EveryPublicAuthEndpoint_HasALimit()
    {
        var missing = typeof(AuthController)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => m.GetCustomAttribute<AllowAnonymousAttribute>() is not null)
            .Where(m => m.GetCustomAttribute<EnableRateLimitingAttribute>() is null)
            .Select(m => m.Name);

        // Refresh needs a long random cookie and Logout only removes one, so there is nothing to guess.
        Assert.Equal(["Refresh", "Logout"], missing);
    }
}
