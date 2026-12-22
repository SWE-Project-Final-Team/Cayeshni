using System.Net;
using System.Net.Http.Json;
using Cayeshni.API.Services;

namespace Cayeshni.Tests.Api;

/// <summary>Sign-in, friends and search, through the real API and PostgreSQL.</summary>
[Collection(ApiCollection.Name)]
public class PeopleApiTests
{
    private readonly ApiFixture _api;

    public PeopleApiTests(ApiFixture api)
    {
        _api = api;
    }

    private static async Task<int> SignInAsync(HttpClient http, string email, string password) =>
        (int)(await http.PostAsJsonAsync("/api/auth/login", new { email, password })).StatusCode;

    [Fact]
    public async Task WrongPasswords_StopTheAccount_FromEveryAddress()
    {
        var ali = await _api.NewPersonAsync();
        var bob = await _api.NewPersonAsync();

        for (var i = 0; i < AccountLimits.SignInAttempts; i++)
            Assert.Equal(401, await SignInAsync(_api.NewVisitor(), ali.Email, "wrong"));

        Assert.Equal(429, await SignInAsync(_api.NewVisitor(), ali.Email, Person.Password));
        Assert.Equal(200, await SignInAsync(_api.NewVisitor(), bob.Email, Person.Password));
        Assert.Equal(200, await ali.StatusAsync("GET", "/api/users/me")); // already signed in
    }

    [Fact]
    public async Task SigningInAndOut_IsNotLimited()
    {
        var ali = await _api.NewPersonAsync();
        var http = _api.NewVisitor();

        for (var i = 0; i < AccountLimits.SignInAttempts * 2; i++)
            Assert.Equal(200, await SignInAsync(http, ali.Email, Person.Password));
    }

    [Fact]
    public async Task OnlyARefreshToken_RenewsASession()
    {
        var ali = await _api.NewPersonAsync();

        async Task<HttpStatusCode> RefreshAsync(string token)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
            request.Headers.Add("Cookie", "refreshToken=" + token);
            return (await _api.NewVisitor().SendAsync(request)).StatusCode;
        }

        Assert.Equal(HttpStatusCode.OK, await RefreshAsync(ali.RefreshToken));
        Assert.Equal(HttpStatusCode.Unauthorized, await RefreshAsync(ali.AccessToken));
    }

    [Fact]
    public async Task OnlyTheReceiver_AcceptsAFriendRequest()
    {
        var ali = await _api.NewPersonAsync();
        var bob = await _api.NewPersonAsync();
        Assert.Equal(200, await ali.StatusAsync("POST", "/api/friends/request", new { targetUserId = bob.Id }));

        Assert.Equal(404, await ali.StatusAsync("POST", $"/api/friends/accept/{bob.Id}"));
        Assert.Equal(0, (await bob.GetAsync("/api/friends")).GetArrayLength());

        Assert.Equal(200, await bob.StatusAsync("POST", $"/api/friends/accept/{ali.Id}"));
        Assert.Equal(1, (await ali.GetAsync("/api/friends")).GetArrayLength());
    }

    [Fact]
    public async Task Search_FindsByName_WithoutEmails_AndTakesSymbolsLiterally()
    {
        var name = "Zed" + Guid.NewGuid().ToString("N")[..8];
        await _api.NewPersonAsync(name + " 100%_\\");
        var ali = await _api.NewPersonAsync();

        async Task<int> CountAsync(string text) =>
            (await ali.GetAsync("/api/users/search?q=" + Uri.EscapeDataString(text))).GetArrayLength();

        var found = Assert.Single((await ali.GetAsync("/api/users/search?q=" + name.ToLowerInvariant())).EnumerateArray());
        Assert.False(found.TryGetProperty("email", out _));

        Assert.Equal(1, await CountAsync(name + " 100%_\\"));
        Assert.Equal(0, await CountAsync(name[..5] + "%" + name[^2..]));
        Assert.Equal(0, await CountAsync(name[..^1] + "_"));
    }
}
