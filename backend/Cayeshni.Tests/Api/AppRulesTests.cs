using Cayeshni.Application.Features.Groups;
using Cayeshni.Domain.Entities;
using Cayeshni.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Cayeshni.Tests.Api;

/// <summary>Rules for the whole app. They fail when new code forgets one.</summary>
[Collection(ApiCollection.Name)]
public class AppRulesTests
{
    private readonly ApiFixture _api;

    public AppRulesTests(ApiFixture api)
    {
        _api = api;
    }

    [Fact]
    public void EveryEndpoint_NeedsSignIn_UnlessItIsListedHere()
    {
        var open = _api.App.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .Where(e => e.Metadata.GetMetadata<IAllowAnonymous>() is not null
                        || e.Metadata.GetMetadata<IAuthorizeData>() is null)
            .Select(e => e.Metadata.GetMetadata<ControllerActionDescriptor>() is { } action
                ? action.ControllerName + "." + action.ActionName
                : ((RouteEndpoint)e).RoutePattern.RawText!)
            .Order(StringComparer.Ordinal);

        Assert.Equal(
        [
            "/", "/health", "/health/ready",
            "Auth.ConfirmEmail", "Auth.ForgotPassword", "Auth.Login", "Auth.Logout", "Auth.Refresh",
            "Auth.Register", "Auth.ResendConfirmation", "Auth.ResetPassword"
        ], open);
    }

    [Fact]
    public async Task Answers_AreNeverStoredOnTheWay()
    {
        var person = await _api.NewPersonAsync();

        foreach (var path in new[] { "/api/users/me", "/api/groups/" + Guid.NewGuid() })
        {
            using var response = await person.Http.GetAsync(path);
            Assert.True(response.Headers.CacheControl?.NoStore, path);
        }
    }

    [Fact]
    public async Task Migrations_MatchTheModel()
    {
        using var scope = _api.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>().Database;

        Assert.False(db.HasPendingModelChanges(), "The model changed without a migration. Run create-migration.");
        Assert.Empty(await db.GetPendingMigrationsAsync());
    }
}

public class ArchitectureTests
{
    [Fact]
    public void InnerLayers_DoNotUseOuterOnes()
    {
        static string[] Uses(Type type, params string[] forbidden) => type.Assembly.GetReferencedAssemblies()
            .Select(a => a.Name!)
            .Where(name => forbidden.Any(name.StartsWith))
            .ToArray();

        Assert.Empty(Uses(typeof(Group), "Cayeshni.", "Microsoft.EntityFrameworkCore", "Microsoft.AspNetCore", "Npgsql"));
        Assert.Empty(Uses(typeof(GroupService), "Cayeshni.Infrastructure", "Cayeshni.API",
            "Microsoft.EntityFrameworkCore", "Microsoft.AspNetCore", "Npgsql"));
    }
}
