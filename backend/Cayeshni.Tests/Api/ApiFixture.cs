using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Cayeshni.Application.Common.Interfaces;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Testcontainers.PostgreSql;

namespace Cayeshni.Tests.Api;

[CollectionDefinition(Name)]
public class ApiCollection : ICollectionFixture<ApiFixture>
{
    public const string Name = "Api";
}

/// <summary>
/// The real API on a real, temporary PostgreSQL. Needs Docker, and removes the database at the end.
/// Every test makes its own people and groups, so the order of the tests does not matter.
/// </summary>
public sealed class ApiFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _database = new PostgreSqlBuilder("postgres:16-alpine").Build();
    private readonly string _keys = Path.Combine(Path.GetTempPath(), "cayeshni-tests-" + Guid.NewGuid().ToString("N"));
    private int _people;

    public WebApplicationFactory<Program> App { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        await _database.StartAsync();

        // UseSetting wins over appsettings, .env and environment variables,
        // so the tests can never reach another database or send a real email.
        App = new WebApplicationFactory<Program>().WithWebHostBuilder(host => host
            .UseEnvironment("Production")
            .UseSetting("Database:Host", "")
            .UseSetting("ConnectionStrings:DefaultConnection", _database.GetConnectionString())
            .UseSetting("Jwt:Secret", "only-for-tests-only-for-tests-only-for-tests-only-for-tests")
            .UseSetting("Jwt:Issuer", "tests")
            .UseSetting("Jwt:Audience", "tests")
            .UseSetting("Jwt:Expiry", "00:15:00")
            .UseSetting("Jwt:RefreshExpiry", "30.00:00:00")
            .UseSetting("Brevo:ApiKey", "none")
            .UseSetting("FileStorage:Provider", "Local")
            .UseSetting("DataProtection:KeysPath", _keys)
            .UseSetting("RequireEmailConfirmation", "false")
            .UseSetting("RateLimiting:ClientIpHeader", "X-Real-IP")
            .ConfigureTestServices(services => services.Replace(ServiceDescriptor.Scoped<IEmailService, NoEmail>())));

        _ = App.Services; // starts the app and runs the migrations
    }

    public async Task DisposeAsync()
    {
        await App.DisposeAsync();
        await _database.DisposeAsync();
        if (Directory.Exists(_keys))
            Directory.Delete(_keys, recursive: true);
    }

    /// <summary>For a test with its own fixture. Never stop the shared database.</summary>
    public Task StopDatabaseAsync() => _database.StopAsync();

    /// <summary>A client with its own address, so the limits of one test never touch another.</summary>
    public HttpClient NewVisitor()
    {
        var number = Interlocked.Increment(ref _people);
        var client = App.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        client.DefaultRequestHeaders.Add("X-Real-IP", $"10.{number >> 16 & 255}.{number >> 8 & 255}.{number & 255}");
        return client;
    }

    public async Task<Person> NewPersonAsync(string name = "Test Person")
    {
        var http = NewVisitor();
        var email = $"{Guid.NewGuid():N}@test.local";
        var response = await http.PostAsJsonAsync("/api/auth/register",
            new { email, name, password = Person.Password, preferredCurrency = "EGP" });
        response.EnsureSuccessStatusCode();

        var token = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;
        var cookie = response.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("refreshToken=")).Split(';')[0];
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var me = await http.GetFromJsonAsync<JsonElement>("/api/users/me");
        return new Person(http, me.GetProperty("id").GetGuid(), email, token, cookie["refreshToken=".Length..]);
    }

    private sealed class NoEmail : IEmailService
    {
        public Task SendAsync(string to, string subject, string htmlBody) => Task.CompletedTask;
    }
}

public sealed record Person(HttpClient Http, Guid Id, string Email, string AccessToken, string RefreshToken)
{
    public const string Password = "Test12345";

    public async Task<(int Status, JsonElement Body)> SendAsync(string method, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (body is not null)
            request.Content = JsonContent.Create(body);

        using var response = await Http.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        var isJson = response.Content.Headers.ContentType?.MediaType?.EndsWith("json") == true && text.Length > 0;
        return ((int)response.StatusCode, isJson ? JsonSerializer.Deserialize<JsonElement>(text) : default);
    }

    public async Task<int> StatusAsync(string method, string path, object? body = null) =>
        (await SendAsync(method, path, body)).Status;

    public async Task<JsonElement> GetAsync(string path)
    {
        var (status, body) = await SendAsync("GET", path);
        Assert.Equal(200, status);
        return body;
    }
}
