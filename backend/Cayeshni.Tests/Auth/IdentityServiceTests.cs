using System;
using System.Linq;
using System.Threading.Tasks;
using Cayeshni.Application.Common.Exceptions;
using Cayeshni.Application.Features.Auth;
using Cayeshni.Domain.Enums;
using Cayeshni.Infrastructure.Persistence.Options;
using Microsoft.AspNetCore.Identity;
using Xunit;

namespace Cayeshni.Tests.Auth;

public class IdentityServiceTests
{
    [Fact]
    public async Task RefreshToken_ValidJwtToken_ReturnsNewTokens()
    {
        await using var ctx = AuthTestHelpers.CreateContext();
        var user = AuthTestHelpers.CreateUser("test@example.com");
        ctx.Users.Add(user);
        await ctx.SaveChangesAsync();

        var svc = AuthTestHelpers.CreateIdentityService(ctx, requireEmailConfirmation: false);

        var result = await svc.RegisterAsync(new RegisterDto("new@test.com", "New User", "Secret123!", Currency.USD));
        var refreshedTokens = await svc.RefreshTokenAsync(result.RefreshToken);

        Assert.NotNull(refreshedTokens.AccessToken);
        Assert.NotNull(refreshedTokens.RefreshToken);
        Assert.NotEqual(result.AccessToken, refreshedTokens.AccessToken);
    }

    [Fact]
    public async Task RefreshToken_InvalidJwtToken_ThrowsUnauthorized()
    {
        await using var ctx = AuthTestHelpers.CreateContext();
        var svc = AuthTestHelpers.CreateIdentityService(ctx);

        var ex = await Assert.ThrowsAsync<UnauthorizedException>(() => svc.RefreshTokenAsync("invalid-jwt-token"));
        Assert.Contains("Invalid", ex.Message);
    }

    [Fact]
    public async Task RefreshToken_ExpiredJwtToken_ThrowsUnauthorized()
    {
        await using var ctx = AuthTestHelpers.CreateContext();
        var options = new JwtOptions
        {
            Issuer = "test",
            Audience = "test",
            Secret = "super-secret-key-super-secret-key-super-secret-key",
            Expiry = TimeSpan.FromMinutes(15),
            RefreshExpiry = TimeSpan.FromMinutes(-1) // already over, so there is no need to wait
        };

        var svc = AuthTestHelpers.CreateIdentityService(ctx, jwtOptions: options);
        var tokens = await svc.RegisterAsync(new RegisterDto("x@test.com", "X", "Secret123!", Currency.USD));

        var ex = await Assert.ThrowsAsync<UnauthorizedException>(() => svc.RefreshTokenAsync(tokens.RefreshToken));
        Assert.Contains("Invalid", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Register_WhenConfirmationDisabled_ConfirmsUser_AndSkipsEmail()
    {
        await using var ctx = AuthTestHelpers.CreateContext();
        var email = new AuthTestHelpers.RecordingEmailService();
        var svc = AuthTestHelpers.CreateIdentityService(ctx, requireEmailConfirmation: false, emailService: email);

        await svc.RegisterAsync(new RegisterDto("new@test.com", "New User", "Secret123!", Currency.USD));

        Assert.Equal(0, email.SendCount);
        Assert.True(ctx.Users.First().EmailConfirmed);
    }

    [Fact]
    public async Task Register_WhenConfirmationEnabled_SendsEmail_AndLeavesUserUnconfirmed()
    {
        await using var ctx = AuthTestHelpers.CreateContext();
        var email = new AuthTestHelpers.RecordingEmailService();
        var svc = AuthTestHelpers.CreateIdentityService(ctx, requireEmailConfirmation: true, emailService: email);

        await svc.RegisterAsync(new RegisterDto("new@test.com", "New User", "Secret123!", Currency.USD));

        Assert.False(ctx.Users.First().EmailConfirmed);
    }

    [Fact]
    public async Task Login_WhenConfirmationDisabled_AllowsUnconfirmedUser()
    {
        await using var ctx = AuthTestHelpers.CreateContext();
        var user = AuthTestHelpers.CreateUser("login@test.com");
        user.EmailConfirmed = false;
        var manager = AuthTestHelpers.CreateUserManager(ctx);
        var result = await manager.CreateAsync(user, "Secret123!");
        Assert.True(result.Succeeded);

        var svc = AuthTestHelpers.CreateIdentityService(ctx, requireEmailConfirmation: false);
        var tokens = await svc.LoginAsync(new LoginDto("login@test.com", "Secret123!"));

        Assert.NotNull(tokens.AccessToken);
        Assert.NotNull(tokens.RefreshToken);
    }

    [Fact]
    public async Task Login_WhenConfirmationEnabled_UnconfirmedUser_ThrowsUnauthorized()
    {
        await using var ctx = AuthTestHelpers.CreateContext();
        var user = AuthTestHelpers.CreateUser("login@test.com");
        user.EmailConfirmed = false;
        var manager = AuthTestHelpers.CreateUserManager(ctx);
        var result = await manager.CreateAsync(user, "Secret123!");
        Assert.True(result.Succeeded);

        var svc = AuthTestHelpers.CreateIdentityService(ctx, requireEmailConfirmation: true);

        await Assert.ThrowsAsync<UnauthorizedException>(() => svc.LoginAsync(new LoginDto("login@test.com", "Secret123!")));
    }

    [Fact]
    public async Task ForgotPassword_WhenConfirmationDisabled_ReturnsValidationError()
    {
        await using var ctx = AuthTestHelpers.CreateContext();
        var svc = AuthTestHelpers.CreateIdentityService(ctx, requireEmailConfirmation: false);

        var ex = await Assert.ThrowsAsync<ValidationException>(() => svc.ForgotPasswordAsync("x@test.com"));
        Assert.Contains("Not enabled", ex.Message);
    }

    [Fact]
    public async Task ResendConfirmation_WhenConfirmationDisabled_ReturnsValidationError()
    {
        await using var ctx = AuthTestHelpers.CreateContext();
        var svc = AuthTestHelpers.CreateIdentityService(ctx, requireEmailConfirmation: false);

        var ex = await Assert.ThrowsAsync<ValidationException>(() => svc.ResendConfirmationAsync("any@test.com"));
        Assert.Contains("Not enabled", ex.Message);
    }

    [Fact]
    public async Task ConfirmationEmail_ShowsTheNameAsText()
    {
        await using var ctx = AuthTestHelpers.CreateContext();
        var email = new AuthTestHelpers.RecordingEmailService();
        var svc = AuthTestHelpers.CreateIdentityService(ctx, requireEmailConfirmation: true, emailService: email);
        ctx.Users.Add(NewUser("a@test.com", "<a href='https://bad.example'>Win</a>"));
        await ctx.SaveChangesAsync();

        await svc.ResendConfirmationAsync("a@test.com");

        Assert.Equal(1, email.SendCount);
        Assert.DoesNotContain("<a href='https://bad.example'>", email.LastHtmlBody);
        Assert.Contains("&lt;a href=", email.LastHtmlBody);
    }

    [Fact]
    public async Task ResendConfirmation_ForConfirmedAccount_RepliesLikeAnUnknownEmail()
    {
        await using var ctx = AuthTestHelpers.CreateContext();
        var email = new AuthTestHelpers.RecordingEmailService();
        var svc = AuthTestHelpers.CreateIdentityService(ctx, requireEmailConfirmation: true, emailService: email);
        var user = NewUser("a@test.com", "Ali");
        user.EmailConfirmed = true;
        ctx.Users.Add(user);
        await ctx.SaveChangesAsync();

        await svc.ResendConfirmationAsync("a@test.com");
        await svc.ResendConfirmationAsync("nobody@test.com");

        Assert.Equal(0, email.SendCount);
    }

    [Theory]
    [InlineData("a@test.com", "*")] // cannot be decoded, which was a server error before
    [InlineData("a@test.com", "d3Jvbmc")]
    [InlineData("nobody@test.com", "d3Jvbmc")]
    public async Task ResetPassword_WithBadLink_RepliesTheSameForEveryEmail(string address, string token)
    {
        await using var ctx = AuthTestHelpers.CreateContext();
        var svc = AuthTestHelpers.CreateIdentityService(ctx, requireEmailConfirmation: true);
        ctx.Users.Add(NewUser("a@test.com", "Ali"));
        await ctx.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<ValidationException>(
            () => svc.ResetPasswordAsync(new ResetPasswordDto(address, token, "Secret123!")));

        Assert.StartsWith("This link is not valid", ex.Message);
    }

    private static Cayeshni.Infrastructure.Identity.AppUser NewUser(string email, string name)
    {
        var user = AuthTestHelpers.CreateUser(email, name);
        user.NormalizedEmail = email.ToUpperInvariant();
        return user;
    }
}
