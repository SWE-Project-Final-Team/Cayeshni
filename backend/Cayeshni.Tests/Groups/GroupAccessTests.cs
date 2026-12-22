using System.Reflection;
using Cayeshni.API.Controllers;
using Cayeshni.Application.Common.Exceptions;
using Cayeshni.Application.Features.Groups;
using Cayeshni.Application.Features.Settlements;
using Cayeshni.Application.Features.Transactions;
using Cayeshni.Domain.Entities;
using Cayeshni.Domain.Enums;
using Cayeshni.Infrastructure.Persistence;
using Cayeshni.Tests.TestDoubles;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.EntityFrameworkCore;

namespace Cayeshni.Tests.Groups;

/// <summary>
/// Every endpoint that touches one group must answer "not found" to people outside it.
/// A new controller action fails <see cref="EveryEndpointIsClassified"/> until it is listed here.
/// </summary>
public class GroupAccessTests
{
    private sealed record Scenario(
        TransactionService Transactions,
        SettlementService Settlements,
        GroupService Groups,
        Guid Payer,
        Guid Debtor,
        Group Group,
        Guid TransactionId,
        SettlementResponseDto Settlement)
    {
        public GroupResponseDto GroupDto => new(Group.Id, "Renamed", Group.InviteToken, Payer, Currency.EGP);
    }

    private static readonly Dictionary<string, Func<Scenario, Guid, Task>> GroupScoped = new()
    {
        ["TransactionController.CreateTransaction"] = (s, caller) => s.Transactions.CreateTransactionAsync(caller,
            new CreateTransactionDto(s.Group.Id, 10m, Currency.EGP, Members: [new(s.Debtor, 10m)])),
        ["TransactionController.GetGroupTransactions"] = (s, caller) => s.Transactions.GetGroupTransactionsAsync(caller, s.Group.Id),
        ["TransactionController.GetTransactionDetail"] = (s, caller) => s.Transactions.GetTransactionWithBalancesAsync(caller, s.TransactionId),
        ["TransactionController.DeleteTransaction"] = (s, caller) => s.Transactions.DeleteTransactionAsync(caller, s.TransactionId),
        ["TransactionController.UpdateTransaction"] = (s, caller) => s.Transactions.UpdateTransactionAsync(caller,
            new UpdateTransactionDto(s.TransactionId, "Changed")),
        ["TransactionController.GetGroupDebts"] = (s, caller) => s.Transactions.GetGroupDebtsAsync(caller, s.Group.Id),

        ["SettlementController.CreateSettlement"] = (s, caller) => s.Settlements.CreateSettlementAsync(caller,
            new CreateSettlementDto(s.Group.Id, caller, s.Payer, 10m, Currency.EGP, null, [new(s.TransactionId, caller, 10m)])),
        ["SettlementController.GetGroupSettlements"] = (s, caller) => s.Settlements.GetGroupSettlementsAsync(caller, s.Group.Id),
        ["SettlementController.DeleteSettlement"] = (s, caller) => s.Settlements.DeleteSettlementAsync(caller, s.Settlement),
        ["SettlementController.UpdateSettlement"] = (s, caller) => s.Settlements.UpdateSettlementAsync(caller, s.Settlement),

        ["GroupController.GetGroup"] = (s, caller) => s.Groups.GetGroupDetailAsync(caller, s.Group.Id),
        ["GroupController.ExitGroup"] = (s, caller) => s.Groups.ExitGroupAsync(caller, s.Group.Id),
        ["GroupController.DeleteGroup"] = (s, caller) => s.Groups.DeleteGroupAsync(caller, s.GroupDto),
        ["GroupController.UpdateGroup"] = (s, caller) => s.Groups.UpdateGroupAsync(caller, s.GroupDto),
        ["GroupController.InviteFriend"] = (s, caller) => s.Groups.SendGroupInviteToFriendAsync(caller, s.Group.Id, new InviteFriendToGroupDto(s.Debtor)),
    };

    /// <summary>These work on the caller's own data, or are how someone gets into a group.</summary>
    private static readonly HashSet<string> NotGroupScoped =
    [
        "GroupController.CreateGroup",
        "GroupController.JoinGroup",
        "GroupController.GetMyGroups",
        "GroupController.GetPendingInvites",
        "GroupController.DismissInvite",
    ];

    /// <summary>Controllers that never take a group, expense or settlement.</summary>
    private static readonly HashSet<string> ControllersWithoutGroups =
        ["AuthController", "DashboardController", "FriendsController", "UsersController"];

    public static TheoryData<string> GroupScopedEndpoints()
    {
        var data = new TheoryData<string>();
        foreach (var name in GroupScoped.Keys) data.Add(name);
        return data;
    }

    private static async Task<Scenario> CreateScenarioAsync()
    {
        var context = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

        var payer = Guid.NewGuid();
        var debtor = Guid.NewGuid();
        var group = new Group { Name = "Trip", DefaultCurrency = Currency.EGP, CreatedById = payer };
        group.Members.Add(new GroupMember { GroupId = group.Id, UserId = payer });
        group.Members.Add(new GroupMember { GroupId = group.Id, UserId = debtor });
        context.Groups.Add(group);
        await context.SaveChangesAsync();

        var transactions = new TransactionService(new FakeTransactionRepository(context));
        var settlements = new SettlementService(new FakeSettlementRepository(context));
        var groups = new GroupService(new FakeGroupRepository(context), new FakeFileStorageService());

        var expense = await transactions.CreateTransactionAsync(payer,
            new CreateTransactionDto(group.Id, 100m, Currency.EGP, Members: [new(debtor, 100m)]));
        var settlement = await settlements.CreateSettlementAsync(debtor,
            new CreateSettlementDto(group.Id, debtor, payer, 40m, Currency.EGP, null, [new(expense.Id, debtor, 40m)]));

        return new Scenario(transactions, settlements, groups, payer, debtor, group, expense.Id, settlement);
    }

    [Theory]
    [MemberData(nameof(GroupScopedEndpoints))]
    public async Task Outsider_GetsNotFound(string endpoint)
    {
        var scenario = await CreateScenarioAsync();

        await Assert.ThrowsAsync<NotFoundException>(() => GroupScoped[endpoint](scenario, Guid.NewGuid()));
    }

    [Theory]
    [InlineData("TransactionController.GetGroupTransactions")]
    [InlineData("TransactionController.GetTransactionDetail")]
    [InlineData("TransactionController.GetGroupDebts")]
    [InlineData("SettlementController.GetGroupSettlements")]
    [InlineData("GroupController.GetGroup")]
    public async Task Member_CanRead(string endpoint)
    {
        var scenario = await CreateScenarioAsync();

        await GroupScoped[endpoint](scenario, scenario.Payer);
        await GroupScoped[endpoint](scenario, scenario.Debtor);
    }

    [Fact]
    public async Task FormerMember_GetsNotFound()
    {
        var scenario = await CreateScenarioAsync();
        await scenario.Groups.ExitGroupAsync(scenario.Debtor, scenario.Group.Id);

        await Assert.ThrowsAsync<NotFoundException>(
            () => scenario.Transactions.GetTransactionWithBalancesAsync(scenario.Debtor, scenario.TransactionId));
    }

    [Fact]
    public async Task Outsider_GetsSameMessageAsForMissingExpense()
    {
        var scenario = await CreateScenarioAsync();

        var forOutsider = await Assert.ThrowsAsync<NotFoundException>(
            () => scenario.Transactions.GetTransactionWithBalancesAsync(Guid.NewGuid(), scenario.TransactionId));
        var forMissing = await Assert.ThrowsAsync<NotFoundException>(
            () => scenario.Transactions.GetTransactionWithBalancesAsync(scenario.Payer, Guid.NewGuid()));

        Assert.Equal(forMissing.Message, forOutsider.Message);
        Assert.DoesNotContain(scenario.TransactionId.ToString(), forOutsider.Message);
    }

    [Fact]
    public void EveryEndpointIsClassified()
    {
        var actions = typeof(GroupController).Assembly.GetTypes()
            .Where(t => typeof(ControllerBase).IsAssignableFrom(t) && !t.IsAbstract)
            .Where(t => !ControllersWithoutGroups.Contains(t.Name))
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(m => m.GetCustomAttributes<HttpMethodAttribute>().Any())
                .Select(m => $"{t.Name}.{m.Name}"))
            .Order();

        Assert.Equal(GroupScoped.Keys.Concat(NotGroupScoped).Order(), actions);
    }
}
