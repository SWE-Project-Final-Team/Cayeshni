using System.Text.Json;
using Cayeshni.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Cayeshni.Tests.Api;

/// <summary>The main money path and its rules, through the real API and PostgreSQL.</summary>
[Collection(ApiCollection.Name)]
public class MoneyApiTests
{
    private readonly ApiFixture _api;

    public MoneyApiTests(ApiFixture api)
    {
        _api = api;
    }

    private sealed record Trip(Person Ali, Person Bob, Person Cat, Guid Group, Guid Expense)
    {
        public object Payment(Person from, Person to, decimal amount, params (Guid Debtor, decimal Amount)[] parts) => new
        {
            groupId = Group,
            payerUserId = from.Id,
            payeeUserId = to.Id,
            amount,
            currency = "EGP",
            allocations = parts.Select(p => new { transactionId = Expense, debtorUserId = p.Debtor, allocatedAmount = p.Amount })
        };
    }

    private static object Expense(Guid group, decimal total, params (Guid Person, decimal Amount)[] shares) => new
    {
        groupId = group,
        totalAmount = total,
        currency = "EGP",
        category = "Food",
        members = shares.Select(s => new { userId = s.Person, amountOwed = s.Amount })
    };

    /// <summary>Ali paid 90 for Ali, Bob and Cat.</summary>
    private async Task<Trip> NewTripAsync()
    {
        var (ali, bob, cat) = (await _api.NewPersonAsync(), await _api.NewPersonAsync(), await _api.NewPersonAsync());
        var (_, group) = await ali.SendAsync("POST", "/api/groups", new { name = "Trip", defaultCurrency = "EGP" });
        var id = group.GetProperty("id").GetGuid();
        foreach (var friend in new[] { bob, cat })
            Assert.Equal(200, await friend.StatusAsync("POST", "/api/groups/join",
                new { inviteToken = group.GetProperty("inviteToken").GetString() }));

        var (status, expense) = await ali.SendAsync("POST", "/api/transactions",
            Expense(id, 90, (ali.Id, 30), (bob.Id, 30), (cat.Id, 30)));
        Assert.Equal(200, status);
        return new Trip(ali, bob, cat, id, expense.GetProperty("id").GetGuid());
    }

    private static async Task<decimal> BalanceAsync(Person person, Guid group)
    {
        var row = (await person.GetAsync("/api/dashboard/group-balances")).EnumerateArray()
            .Single(g => g.GetProperty("groupId").GetGuid() == group);
        return row.GetProperty("youAreOwed").GetDecimal() - row.GetProperty("youOwe").GetDecimal();
    }

    private static async Task AssertBalancesAsync(Trip trip, decimal ali, decimal bob, decimal cat)
    {
        Assert.Equal(0, ali + bob + cat);
        Assert.Equal((ali, bob, cat), (
            await BalanceAsync(trip.Ali, trip.Group),
            await BalanceAsync(trip.Bob, trip.Group),
            await BalanceAsync(trip.Cat, trip.Group)));
    }

    [Fact]
    public async Task ExpenseThenPayments_KeepTheBalancesExact()
    {
        var trip = await NewTripAsync();
        await AssertBalancesAsync(trip, 60, -30, -30);

        var (status, payment) = await trip.Bob.SendAsync("POST", "/api/settlements",
            trip.Payment(trip.Bob, trip.Ali, 10.01m, (trip.Bob.Id, 10.01m)));
        Assert.Equal(200, status);
        await AssertBalancesAsync(trip, 49.99m, -19.99m, -30);

        Assert.Equal(200, await trip.Bob.StatusAsync("POST", "/api/settlements",
            trip.Payment(trip.Bob, trip.Ali, 19.99m, (trip.Bob.Id, 19.99m))));
        await AssertBalancesAsync(trip, 30, 0, -30);

        Assert.Equal(200, await trip.Bob.StatusAsync("DELETE", "/api/settlements", payment));
        await AssertBalancesAsync(trip, 40.01m, -10.01m, -30);
    }

    [Fact]
    public async Task LargestAmount_IsStoredExactly()
    {
        var trip = await NewTripAsync();

        var (status, saved) = await trip.Ali.SendAsync("POST", "/api/transactions",
            Expense(trip.Group, 9_999_999_999_999_999.99m, (trip.Bob.Id, 9_999_999_999_999_999.99m)));

        Assert.Equal(200, status);
        var read = await trip.Ali.GetAsync("/api/transactions/" + saved.GetProperty("id").GetGuid());
        Assert.Equal(9_999_999_999_999_999.99m, read.GetProperty("totalAmount").GetDecimal());
    }

    [Fact]
    public async Task WrongExpenses_AreRefused_AndNothingIsSaved()
    {
        var trip = await NewTripAsync();
        var (ali, bob, group) = (trip.Ali.Id, trip.Bob.Id, trip.Group);
        var wrong = new Dictionary<string, object>
        {
            ["negative share"] = Expense(group, 100, (bob, 1000), (ali, -900)),
            ["negative total"] = Expense(group, -100, (bob, -100)),
            ["zero total"] = Expense(group, 0, (bob, 0)),
            ["three decimals"] = Expense(group, 10.005m, (bob, 10.005m)),
            ["part of a cent"] = Expense(group, 10.01m, (ali, 3.335m), (bob, 6.675m)),
            ["same person twice"] = Expense(group, 10, (bob, 5), (bob, 5)),
            ["nobody"] = Expense(group, 10),
            ["shares do not add up"] = Expense(group, 10, (ali, 5), (bob, 4.99m)),
            ["too large"] = Expense(group, 100_000_000_000_000_000m, (bob, 100_000_000_000_000_000m)),
            ["person outside the group"] = Expense(group, 10, (Guid.NewGuid(), 10)),
        };

        foreach (var (name, body) in wrong)
            Assert.Equal((name, 400), (name, await trip.Ali.StatusAsync("POST", "/api/transactions", body)));

        Assert.Equal(1, (await trip.Ali.GetAsync("/api/transactions/group/" + group)).GetArrayLength());
        await AssertBalancesAsync(trip, 60, -30, -30);
    }

    [Fact]
    public async Task WrongPayments_AreRefused_AndNothingIsSaved()
    {
        var trip = await NewTripAsync();
        var (ali, bob, cat) = (trip.Ali, trip.Bob, trip.Cat);
        var wrong = new Dictionary<string, object>
        {
            ["receiver did not pay"] = trip.Payment(bob, cat, 20, (bob.Id, 20)),
            ["share of another person"] = trip.Payment(bob, ali, 20, (cat.Id, 20)),
            ["negative"] = trip.Payment(bob, ali, -5, (bob.Id, -5)),
            ["zero"] = trip.Payment(bob, ali, 0, (bob.Id, 0)),
            ["three decimals"] = trip.Payment(bob, ali, 1.005m, (bob.Id, 1.005m)),
            ["same expense twice"] = trip.Payment(bob, ali, 20, (bob.Id, 10), (bob.Id, 10)),
            ["no expense"] = trip.Payment(bob, ali, 20),
            ["more than owed"] = trip.Payment(bob, ali, 30.01m, (bob.Id, 30.01m)),
        };

        foreach (var (name, body) in wrong)
            Assert.Equal((name, 400), (name, await bob.StatusAsync("POST", "/api/settlements", body)));

        Assert.Equal(0, (await ali.GetAsync("/api/settlements/" + trip.Group)).GetArrayLength());
        await AssertBalancesAsync(trip, 60, -30, -30);
    }

    /// <summary>The last guard, for when a mistake in the code gets past the services.</summary>
    [Fact]
    public async Task Database_RefusesWrongAmounts()
    {
        var trip = await NewTripAsync();
        Assert.Equal(200, await trip.Bob.StatusAsync("POST", "/api/settlements",
            trip.Payment(trip.Bob, trip.Ali, 10, (trip.Bob.Id, 10))));

        using var scope = _api.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var expense = await db.Transactions.SingleAsync(t => t.Id == trip.Expense);
        var share = await db.TransactionMembers.FirstAsync(m => m.TransactionId == trip.Expense);
        var payment = await db.Settlements.SingleAsync(s => s.GroupId == trip.Group);
        var part = await db.SettlementAllocations.SingleAsync(a => a.SettlementId == payment.Id);
        var wrong = new (string Rule, Action Change)[]
        {
            ("CK_Transactions_TotalAmount_Positive", () => expense.TotalAmount = 0),
            ("CK_TransactionMembers_AmountOwed_NotNegative", () => share.AmountOwed = -0.01m),
            ("CK_Settlements_Amount_Positive", () => payment.Amount = 0),
            ("CK_Settlements_DifferentPeople", () => payment.PayeeUserId = payment.PayerUserId),
            ("CK_SettlementAllocations_AllocatedAmount_Positive", () => part.AllocatedAmount = 0),
        };

        foreach (var (rule, change) in wrong)
        {
            change();
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            Assert.Equal(rule, Assert.IsType<PostgresException>(error.InnerException).ConstraintName);
            foreach (var entry in db.ChangeTracker.Entries())
                await entry.ReloadAsync();
        }

        await AssertBalancesAsync(trip, 50, -20, -30);
    }

    [Fact]
    public async Task PeopleOutsideTheGroup_SeeAndChangeNothing()
    {
        var trip = await NewTripAsync();
        var (group, expense) = (trip.Group, trip.Expense);
        var (_, payment) = await trip.Bob.SendAsync("POST", "/api/settlements",
            trip.Payment(trip.Bob, trip.Ali, 10, (trip.Bob.Id, 10)));
        var details = await trip.Ali.GetAsync("/api/groups/" + group);
        var renamed = new
        {
            id = group,
            name = "Changed",
            inviteToken = details.GetProperty("inviteToken").GetString(),
            createdById = trip.Ali.Id,
            defaultCurrency = "EGP"
        };

        var outsider = await _api.NewPersonAsync();
        var formerMember = trip.Cat;
        var requests = new (string Method, string Path, object? Body)[]
        {
            ("GET", $"/api/groups/{group}", null),
            ("GET", $"/api/transactions/group/{group}", null),
            ("GET", $"/api/transactions/group/{group}/debts", null),
            ("GET", $"/api/transactions/{expense}", null),
            ("GET", $"/api/settlements/{group}", null),
            ("PUT", "/api/groups", renamed),
            ("DELETE", "/api/groups", renamed),
            ("POST", $"/api/groups/exit?groupId={group}", null),
            ("POST", $"/api/groups/{group}/invite-friend", new { friendUserId = trip.Ali.Id }),
            ("POST", "/api/transactions", Expense(group, 5, (trip.Ali.Id, 5))),
            ("PUT", "/api/transactions", new { id = expense, description = "Changed" }),
            ("DELETE", $"/api/transactions/{expense}", null),
            ("POST", "/api/settlements", trip.Payment(outsider, trip.Ali, 5, (outsider.Id, 5))),
            ("PUT", "/api/settlements", payment),
            ("DELETE", "/api/settlements", payment),
        };

        foreach (var (method, path, body) in requests)
            Assert.Equal((method, path, 404), (method, path, await outsider.StatusAsync(method, path, body)));

        Assert.Equal(200, await formerMember.StatusAsync("POST", $"/api/groups/exit?groupId={group}"));
        foreach (var (method, path, body) in requests.Where(r => r.Method == "GET"))
            Assert.Equal((path, 404), (path, await formerMember.StatusAsync(method, path, body)));

        Assert.Equal("Trip", (await trip.Ali.GetAsync("/api/groups/" + group)).GetProperty("name").GetString());
        Assert.Equal(50, await BalanceAsync(trip.Ali, group));
        Assert.Equal(-20, await BalanceAsync(trip.Bob, group));
    }
}
