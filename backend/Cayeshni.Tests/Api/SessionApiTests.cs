using System.Net;
using System.Net.Http.Json;
using Cayeshni.Infrastructure.Identity;
using Cayeshni.Infrastructure.Persistence;
using Cayeshni.Infrastructure.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Cayeshni.Tests.Api;

[Collection(ApiCollection.Name)]
public class SessionApiTests
{
    private const string NewPassword = "Another12345";

    private readonly ApiFixture _api;

    public SessionApiTests(ApiFixture api)
    {
        _api = api;
    }

    [Fact]
    public async Task ASession_CanBeRenewedManyTimes_WithTheSameToken()
    {
        var ali = await _api.NewPersonAsync();

        // Two tabs, or an answer that got lost on the way, must not sign anyone out.
        var answers = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => RenewsAsync(ali.RefreshToken)));

        Assert.All(answers, Assert.True);
        Assert.False(await RenewsAsync(ali.AccessToken));
    }

    [Fact]
    public async Task SignOut_EndsOnlyThatDevice()
    {
        var ali = await _api.NewPersonAsync();
        var phone = await SignInAsync(ali);

        Assert.Equal(204, await PostAsync(null, "/api/auth/logout", phone));

        Assert.False(await RenewsAsync(phone));
        Assert.True(await RenewsAsync(ali.RefreshToken));
    }

    [Fact]
    public async Task SignOutOfAllDevices_EndsEverySession_OfThatPersonOnly()
    {
        var ali = await _api.NewPersonAsync();
        var bob = await _api.NewPersonAsync();
        var phone = await SignInAsync(ali);

        Assert.Equal(204, await ali.StatusAsync("POST", "/api/auth/logout-all"));

        Assert.False(await RenewsAsync(ali.RefreshToken));
        Assert.False(await RenewsAsync(phone));
        Assert.True(await RenewsAsync(bob.RefreshToken));
        Assert.True(await RenewsAsync(await SignInAsync(ali)));
    }

    [Fact]
    public async Task NewPassword_EndsTheOtherDevices()
    {
        var ali = await _api.NewPersonAsync();
        var phone = await SignInAsync(ali);
        object Change(string current) => new { currentPassword = current, newPassword = NewPassword };

        Assert.Equal(400, await PostAsync(ali, "/api/auth/change-password", ali.RefreshToken, Change("Wrong12345")));
        Assert.True(await RenewsAsync(phone));

        Assert.Equal(204, await PostAsync(ali, "/api/auth/change-password", ali.RefreshToken, Change(Person.Password)));
        Assert.True(await RenewsAsync(ali.RefreshToken));
        Assert.False(await RenewsAsync(phone));
    }

    [Fact]
    public async Task NewPassword_NeverKeepsTheSessionOfAnotherPerson()
    {
        var ali = await _api.NewPersonAsync();
        var bob = await _api.NewPersonAsync();

        var status = await PostAsync(ali, "/api/auth/change-password", bob.RefreshToken,
            new { currentPassword = Person.Password, newPassword = NewPassword });

        Assert.Equal(204, status);
        Assert.False(await RenewsAsync(ali.RefreshToken));
        Assert.True(await RenewsAsync(bob.RefreshToken));
    }

    [Fact]
    public async Task ResetPassword_EndsEverySession()
    {
        var ali = await _api.NewPersonAsync();
        string token;
        using (var scope = _api.App.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var user = await users.FindByIdAsync(ali.Id.ToString());
            token = await users.GeneratePasswordResetTokenAsync(user!);
        }

        var status = await PostAsync(null, "/api/auth/reset-password", null, new
        {
            email = ali.Email,
            token = Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlEncode(System.Text.Encoding.UTF8.GetBytes(token)),
            newPassword = NewPassword
        });

        Assert.Equal(204, status);
        Assert.False(await RenewsAsync(ali.RefreshToken));
    }

    [Fact]
    public async Task ASession_EndsAfterThirtyDaysWithoutUse_AndIsDeleted()
    {
        var ali = await _api.NewPersonAsync();
        var phone = await SignInAsync(ali);
        using var scope = _api.App.Services.CreateScope();
        var sessions = scope.ServiceProvider.GetRequiredService<AppDbContext>().UserSessions.Where(s => s.UserId == ali.Id);

        // Used on the last day, so the 30 days start again
        await sessions.ExecuteUpdateAsync(s => s.SetProperty(x => x.ExpiresAt, DateTime.UtcNow.AddHours(1)));
        Assert.True(await RenewsAsync(phone));
        Assert.Equal(1, await sessions.CountAsync(s => s.ExpiresAt > DateTime.UtcNow.AddDays(29)));

        await sessions.ExecuteUpdateAsync(s => s.SetProperty(x => x.ExpiresAt, DateTime.UtcNow.AddSeconds(-1)));
        Assert.False(await RenewsAsync(phone));

        using var job = new UnverifiedUserCleanupService(_api.App.Services, NullLogger<UnverifiedUserCleanupService>.Instance);
        await job.CleanUpAsync(CancellationToken.None);
        Assert.Equal(0, await sessions.CountAsync());
    }

    [Fact]
    public async Task TheDatabase_NeverHoldsATokenThatWorks()
    {
        var ali = await _api.NewPersonAsync();
        using var scope = _api.App.Services.CreateScope();
        var stored = await scope.ServiceProvider.GetRequiredService<AppDbContext>().UserSessions
            .SingleAsync(s => s.UserId == ali.Id);

        Assert.NotEqual(ali.RefreshToken, stored.TokenHash);
        Assert.False(await RenewsAsync(stored.TokenHash));
    }

    private async Task<string> SignInAsync(Person person)
    {
        using var response = await _api.NewVisitor()
            .PostAsJsonAsync("/api/auth/login", new { email = person.Email, password = Person.Password });
        response.EnsureSuccessStatusCode();
        return response.Headers.GetValues("Set-Cookie").Single().Split(';')[0]["refreshToken=".Length..];
    }

    private async Task<bool> RenewsAsync(string token)
    {
        var status = await PostAsync(null, "/api/auth/refresh", token);
        Assert.True(status is 200 or 401, $"unexpected answer {status}");
        return status == 200;
    }

    private async Task<int> PostAsync(Person? person, string path, string? cookie, object? body = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path);
        if (cookie is not null)
            request.Headers.Add("Cookie", "refreshToken=" + cookie);
        if (body is not null)
            request.Content = JsonContent.Create(body);

        using var response = await (person?.Http ?? _api.NewVisitor()).SendAsync(request);
        return (int)response.StatusCode;
    }
}
