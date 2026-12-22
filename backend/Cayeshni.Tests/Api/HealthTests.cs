using System.Net;

namespace Cayeshni.Tests.Api;

/// <summary>Has its own API and database, because it stops the database.</summary>
public class HealthTests : IAsyncLifetime
{
    private readonly ApiFixture _api = new();

    public Task InitializeAsync() => _api.InitializeAsync();

    public Task DisposeAsync() => _api.DisposeAsync();

    [Fact]
    public async Task Ready_TellsWhenTheDatabaseIsDown_AndHealthStaysUp()
    {
        var visitor = _api.NewVisitor();

        async Task<HttpStatusCode> StatusAsync(HttpMethod method, string path)
        {
            using var response = await visitor.SendAsync(new HttpRequestMessage(method, path));
            return response.StatusCode;
        }

        foreach (var method in new[] { HttpMethod.Get, HttpMethod.Head })
        {
            Assert.Equal(HttpStatusCode.OK, await StatusAsync(method, "/health"));
            Assert.Equal(HttpStatusCode.OK, await StatusAsync(method, "/health/ready"));
        }

        await _api.StopDatabaseAsync();

        foreach (var method in new[] { HttpMethod.Get, HttpMethod.Head })
        {
            Assert.Equal(HttpStatusCode.OK, await StatusAsync(method, "/health"));
            Assert.Equal(HttpStatusCode.ServiceUnavailable, await StatusAsync(method, "/health/ready"));
        }
    }
}
