using System.Text.Json;
using Cayeshni.Domain.Entities;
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
        public object Payment(Person from, Person to, decimal amount, Guid? id = null) =>
            MoneyApiTests.Payment(Group, from.Id, to.Id, amount, id);
    }

    private static object Payment(Guid group, Guid from, Guid to, decimal amount, Guid? id = null) => new
    {
        id,
        groupId = group,
        payerUserId = from,
        payeeUserId = to,
        amount,
        currency = "EGP"
    };

    private static object Expense(Guid group, decimal total, params (Guid Person, decimal Amount)[] shares) =>
        ExpenseWithId(null, group, total, shares);

    private static object ExpenseWithId(Guid? id, Guid group, decimal total, params (Guid Person, decimal Amount)[] shares) => new
    {
        id,
        groupId = group,
        totalAmount = total,
        currency = "EGP",
        category = "Food",
        members = shares.Select(s => new { userId = s.Person, amountOwed = s.Amount })
    };

    /// <summary>Ali paid 90 for Ali, Bob and Cat.</summary>
    private async Task<Trip> NewTripAsync()
    {
        var (id, people) = await NewGroupAsync(3);
        var (ali, bob, cat) = (people[0], people[1], people[2]);

        var (status, expense) = await ali.SendAsync("POST", "/api/transactions",
            Expense(id, 90, (ali.Id, 30), (bob.Id, 30), (cat.Id, 30)));
        Assert.Equal(200, status);
        return new Trip(ali, bob, cat, id, expense.GetProperty("id").GetGuid());
    }

    private async Task<(Guid Group, List<Person> People)> NewGroupAsync(int size)
    {
        var people = new List<Person>();
        for (var i = 0; i < size; i++)
            people.Add(await _api.NewPersonAsync());

        var (_, group) = await people[0].SendAsync("POST", "/api/groups", new { name = "Trip", defaultCurrency = "EGP" });
        foreach (var friend in people.Skip(1))
            Assert.Equal(200, await friend.StatusAsync("POST", "/api/groups/join",
                new { inviteToken = group.GetProperty("inviteToken").GetString() }));

        return (group.GetProperty("id").GetGuid(), people);
    }

    /// <summary>What a member sends to rename the group, change its currency or delete it.</summary>
    private static async Task<object> GroupBodyAsync(Person member, Guid group, string name = "Changed", string currency = "EGP")
    {
        var details = await member.GetAsync("/api/groups/" + group);
        return new
        {
            id = group,
            name,
            inviteToken = details.GetProperty("inviteToken").GetString(),
            createdById = details.GetProperty("createdById").GetGuid(),
            defaultCurrency = currency
        };
    }

    /// <summary>Older payments are linked to expenses. The app no longer adds such links.</summary>
    private async Task LinkToExpenseAsync(Guid payment, Trip trip, decimal amount)
    {
        using var scope = _api.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.SettlementAllocations.Add(new SettlementAllocation
        {
            SettlementId = payment,
            TransactionId = trip.Expense,
            DebtorUserId = trip.Bob.Id,
            AllocatedAmount = amount
        });
        await db.SaveChangesAsync();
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
            trip.Payment(trip.Bob, trip.Ali, 10.01m));
        Assert.Equal(200, status);
        await AssertBalancesAsync(trip, 49.99m, -19.99m, -30);

        Assert.Equal(200, await trip.Bob.StatusAsync("POST", "/api/settlements",
            trip.Payment(trip.Bob, trip.Ali, 19.99m)));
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
            ["receiver is not owed"] = trip.Payment(bob, cat, 20),
            ["payer does not owe"] = trip.Payment(ali, bob, 20),
            ["other people"] = trip.Payment(cat, ali, 20),
            ["to themselves"] = trip.Payment(bob, bob, 20),
            ["person outside the group"] = Payment(trip.Group, bob.Id, Guid.NewGuid(), 20),
            ["negative"] = trip.Payment(bob, ali, -5),
            ["zero"] = trip.Payment(bob, ali, 0),
            ["three decimals"] = trip.Payment(bob, ali, 1.005m),
            ["more than owed"] = trip.Payment(bob, ali, 30.01m),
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
        var (_, saved) = await trip.Bob.SendAsync("POST", "/api/settlements", trip.Payment(trip.Bob, trip.Ali, 10));
        await LinkToExpenseAsync(saved.GetProperty("id").GetGuid(), trip, 10);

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
            trip.Payment(trip.Bob, trip.Ali, 10));
        var renamed = await GroupBodyAsync(trip.Ali, group);

        var outsider = await _api.NewPersonAsync();
        var formerMember = trip.Cat;
        var requests = new (string Method, string Path, object? Body)[]
        {
            ("GET", $"/api/groups/{group}", null),
            ("GET", $"/api/transactions/group/{group}", null),
            ("GET", $"/api/groups/{group}/balances", null),
            ("GET", $"/api/transactions/{expense}", null),
            ("GET", $"/api/settlements/{group}", null),
            ("PUT", "/api/groups", renamed),
            ("DELETE", "/api/groups", renamed),
            ("POST", $"/api/groups/exit?groupId={group}", null),
            ("POST", $"/api/groups/{group}/invite-friend", new { friendUserId = trip.Ali.Id }),
            ("POST", "/api/transactions", Expense(group, 5, (trip.Ali.Id, 5))),
            ("PUT", "/api/transactions", new { id = expense, description = "Changed" }),
            ("DELETE", $"/api/transactions/{expense}", null),
            ("POST", "/api/settlements", trip.Payment(outsider, trip.Ali, 5)),
            ("PUT", "/api/settlements", payment),
            ("DELETE", "/api/settlements", payment),
        };

        foreach (var (method, path, body) in requests)
            Assert.Equal((method, path, 404), (method, path, await outsider.StatusAsync(method, path, body)));

        Assert.Equal(200, await formerMember.StatusAsync("POST", "/api/settlements", trip.Payment(trip.Cat, trip.Ali, 30)));
        Assert.Equal(200, await formerMember.StatusAsync("POST", $"/api/groups/exit?groupId={group}"));
        foreach (var (method, path, body) in requests.Where(r => r.Method == "GET"))
            Assert.Equal((path, 404), (path, await formerMember.StatusAsync(method, path, body)));

        Assert.Equal("Trip", (await trip.Ali.GetAsync("/api/groups/" + group)).GetProperty("name").GetString());
        Assert.Equal(20, await BalanceAsync(trip.Ali, group));
        Assert.Equal(-20, await BalanceAsync(trip.Bob, group));
    }

    /// <summary>Bob paid for Ali and Cat paid for Bob, so Ali should pay Cat, although they never shared an expense.</summary>
    [Fact]
    public async Task SuggestedPayment_BetweenPeopleWithoutACommonExpense_CanBeRecorded()
    {
        var (group, people) = await NewGroupAsync(3);
        var (ali, bob, cat) = (people[0], people[1], people[2]);
        Assert.Equal(200, await bob.StatusAsync("POST", "/api/transactions", Expense(group, 100, (ali.Id, 100))));
        Assert.Equal(200, await cat.StatusAsync("POST", "/api/transactions", Expense(group, 100, (bob.Id, 100))));

        var balances = await ali.GetAsync($"/api/groups/{group}/balances");
        var suggestion = Assert.Single(balances.GetProperty("suggestedPayments").EnumerateArray());
        Assert.Equal((ali.Id, cat.Id, 100m), (
            suggestion.GetProperty("payerUserId").GetGuid(),
            suggestion.GetProperty("payeeUserId").GetGuid(),
            suggestion.GetProperty("amount").GetDecimal()));

        var bobsRow = balances.GetProperty("members").EnumerateArray().Single(m => m.GetProperty("userId").GetGuid() == bob.Id);
        Assert.Equal((100m, 100m, 0m, 0m, 0m), (
            bobsRow.GetProperty("paid").GetDecimal(),
            bobsRow.GetProperty("share").GetDecimal(),
            bobsRow.GetProperty("sent").GetDecimal(),
            bobsRow.GetProperty("received").GetDecimal(),
            bobsRow.GetProperty("balance").GetDecimal()));

        Assert.Equal(200, await ali.StatusAsync("POST", "/api/settlements", Payment(group, ali.Id, cat.Id, 100)));
        balances = await ali.GetAsync($"/api/groups/{group}/balances");
        Assert.Equal(0, balances.GetProperty("suggestedPayments").GetArrayLength());
        Assert.All(balances.GetProperty("members").EnumerateArray(), m => Assert.Equal(0, m.GetProperty("balance").GetDecimal()));
    }

    [Fact]
    public async Task Receiver_CanRecordThePaymentToo()
    {
        var trip = await NewTripAsync();

        Assert.Equal(200, await trip.Ali.StatusAsync("POST", "/api/settlements", trip.Payment(trip.Bob, trip.Ali, 30)));

        await AssertBalancesAsync(trip, 30, 0, -30);
    }

    [Fact]
    public async Task PaymentsAtTheSameMoment_NeverPayMoreThanTheDebt()
    {
        for (var round = 0; round < 5; round++)
        {
            var trip = await NewTripAsync();

            // Both sides record it, three payments of 10 fit
            var answers = await Task.WhenAll(Enumerable.Range(0, 12).Select(i => (i % 2 == 0 ? trip.Bob : trip.Ali)
                .StatusAsync("POST", "/api/settlements", trip.Payment(trip.Bob, trip.Ali, 10))));

            Assert.Equal(3, answers.Count(status => status == 200));
            Assert.Equal(9, answers.Count(status => status == 400));
            await AssertBalancesAsync(trip, 30, 0, -30);
        }
    }

    [Fact]
    public async Task SameRequestTwice_IsSavedOnce()
    {
        var trip = await NewTripAsync();
        var payment = trip.Payment(trip.Bob, trip.Ali, 10, Guid.NewGuid());
        var expense = ExpenseWithId(Guid.NewGuid(), trip.Group, 40, (trip.Ali.Id, 20), (trip.Bob.Id, 20));

        var payments = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => trip.Bob.StatusAsync("POST", "/api/settlements", payment)));
        var expenses = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => trip.Bob.StatusAsync("POST", "/api/transactions", expense)));

        Assert.All(payments.Concat(expenses), status => Assert.Equal(200, status));
        Assert.Equal(1, (await trip.Bob.GetAsync("/api/settlements/" + trip.Group)).GetArrayLength());
        await AssertBalancesAsync(trip, 30, 0, -30);
    }

    [Fact]
    public async Task SameIdWithOtherDetails_IsRefused()
    {
        var trip = await NewTripAsync();
        var id = Guid.NewGuid();
        Assert.Equal(200, await trip.Bob.StatusAsync("POST", "/api/settlements", trip.Payment(trip.Bob, trip.Ali, 10, id)));

        Assert.Equal(400, await trip.Bob.StatusAsync("POST", "/api/settlements", trip.Payment(trip.Bob, trip.Ali, 11, id)));
        Assert.Equal(400, await trip.Bob.StatusAsync("POST", "/api/transactions",
            ExpenseWithId(trip.Expense, trip.Group, 90, (trip.Ali.Id, 90))));

        await AssertBalancesAsync(trip, 50, -20, -30);
    }

    [Fact]
    public async Task DeletingAnExpenseAfterAPayment_ReturnsTheDebt()
    {
        var trip = await NewTripAsync();
        var (_, payment) = await trip.Bob.SendAsync("POST", "/api/settlements", trip.Payment(trip.Bob, trip.Ali, 30));
        await LinkToExpenseAsync(payment.GetProperty("id").GetGuid(), trip, 30);

        Assert.Equal(200, await trip.Ali.StatusAsync("DELETE", "/api/transactions/" + trip.Expense));

        await AssertBalancesAsync(trip, -30, 30, 0);
        Assert.Equal(200, await trip.Ali.StatusAsync("POST", "/api/settlements", trip.Payment(trip.Ali, trip.Bob, 30)));
        await AssertBalancesAsync(trip, 0, 0, 0);
    }

    [Fact]
    public async Task OpenBalances_BlockLeavingAndDeleting()
    {
        var trip = await NewTripAsync();
        var (group, exit) = (await GroupBodyAsync(trip.Ali, trip.Group), $"/api/groups/exit?groupId={trip.Group}");

        Assert.Equal(400, await trip.Ali.StatusAsync("POST", exit));
        Assert.Equal(400, await trip.Bob.StatusAsync("POST", exit));
        Assert.Equal(400, await trip.Ali.StatusAsync("DELETE", "/api/groups", group));

        var (_, payment) = await trip.Bob.SendAsync("POST", "/api/settlements", trip.Payment(trip.Bob, trip.Ali, 30));
        Assert.Equal(200, await trip.Bob.StatusAsync("POST", exit));

        // Bob would get his debt back without knowing
        Assert.Equal(400, await trip.Ali.StatusAsync("DELETE", "/api/settlements", payment));
        Assert.Equal(400, await trip.Ali.StatusAsync("DELETE", "/api/transactions/" + trip.Expense));
        Assert.Equal((30, -30), (await BalanceAsync(trip.Ali, trip.Group), await BalanceAsync(trip.Cat, trip.Group)));

        Assert.Equal(200, await trip.Cat.StatusAsync("POST", "/api/settlements", trip.Payment(trip.Cat, trip.Ali, 30)));
        Assert.Equal(200, await trip.Ali.StatusAsync("DELETE", "/api/groups", group));
        Assert.Equal(404, await trip.Ali.StatusAsync("GET", "/api/groups/" + trip.Group));
    }

    [Fact]
    public async Task LeavingWhileAnExpenseIsAdded_NeverLeavesADebtBehind()
    {
        for (var round = 0; round < 5; round++)
        {
            var (group, people) = await NewGroupAsync(2);
            var (ali, bob) = (people[0], people[1]);

            var answers = await Task.WhenAll(
                ali.StatusAsync("POST", "/api/transactions", Expense(group, 10, (bob.Id, 10))),
                bob.StatusAsync("POST", $"/api/groups/exit?groupId={group}"));

            Assert.Equal([200, 400], answers.Order());
        }
    }

    [Fact]
    public async Task Currency_CanChangeOnlyBeforeTheFirstExpense()
    {
        var (group, people) = await NewGroupAsync(1);
        var ali = people[0];

        Assert.Equal(200, await ali.StatusAsync("PUT", "/api/groups", await GroupBodyAsync(ali, group, "Trip", "USD")));
        Assert.Equal(200, await ali.StatusAsync("PUT", "/api/groups", await GroupBodyAsync(ali, group, "Trip", "EGP")));
        Assert.Equal(200, await ali.StatusAsync("POST", "/api/transactions", Expense(group, 10, (ali.Id, 10))));

        Assert.Equal(400, await ali.StatusAsync("PUT", "/api/groups", await GroupBodyAsync(ali, group, "Trip", "USD")));
        Assert.Equal(200, await ali.StatusAsync("PUT", "/api/groups", await GroupBodyAsync(ali, group, " New name ")));

        var details = await ali.GetAsync("/api/groups/" + group);
        Assert.Equal(("New name", "EGP"), (details.GetProperty("name").GetString(), details.GetProperty("defaultCurrency").GetString()));
    }

    [Theory]
    [InlineData("  ")]
    [InlineData("ab")]
    [InlineData(null)]
    public async Task WrongGroupNames_AreRefused(string? name)
    {
        name ??= new string('a', 121);
        var (group, people) = await NewGroupAsync(1);

        Assert.Equal(400, await people[0].StatusAsync("PUT", "/api/groups", await GroupBodyAsync(people[0], group, name)));
        Assert.Equal(400, await people[0].StatusAsync("POST", "/api/groups", new { name, defaultCurrency = "EGP" }));
    }

    /// <summary>The test keeps its own cents, so it does not trust the formula it checks.</summary>
    [Fact]
    public async Task RandomExpensesAndPayments_AlwaysAddUp()
    {
        var random = new Random(51);
        var (group, people) = await NewGroupAsync(5);
        var expected = people.ToDictionary(p => p.Id, _ => 0L);

        async Task<JsonElement> CheckAsync()
        {
            var balances = await people[0].GetAsync($"/api/groups/{group}/balances");
            Assert.Equal(expected, balances.GetProperty("members").EnumerateArray().ToDictionary(
                m => m.GetProperty("userId").GetGuid(), m => (long)(m.GetProperty("balance").GetDecimal() * 100)));
            Assert.Equal(0, expected.Values.Sum());
            return balances;
        }

        for (var step = 0; step < 40; step++)
        {
            var payer = people[random.Next(people.Count)];
            var shares = people.Where(_ => random.Next(3) > 0).Append(payer).Distinct()
                .Select(p => (p.Id, Cents: random.Next(1, 100_000))).ToArray();
            Assert.Equal(200, await payer.StatusAsync("POST", "/api/transactions",
                Expense(group, shares.Sum(s => s.Cents) / 100m, shares.Select(s => (s.Id, s.Cents / 100m)).ToArray())));

            expected[payer.Id] += shares.Sum(s => s.Cents);
            foreach (var (id, cents) in shares)
                expected[id] -= cents;
            var balances = await CheckAsync();

            var suggestion = balances.GetProperty("suggestedPayments").EnumerateArray().FirstOrDefault();
            if (step % 2 == 1 || suggestion.ValueKind == JsonValueKind.Undefined)
                continue;
            var (from, to, amount) = Read(suggestion);
            Assert.Equal(200, await people.Single(p => p.Id == to).StatusAsync("POST", "/api/settlements", Payment(group, from, to, amount)));
            expected[from] += (long)(amount * 100);
            expected[to] -= (long)(amount * 100);
        }

        foreach (var suggestion in (await CheckAsync()).GetProperty("suggestedPayments").EnumerateArray())
        {
            var (from, to, amount) = Read(suggestion);
            Assert.Equal(200, await people.Single(p => p.Id == from).StatusAsync("POST", "/api/settlements", Payment(group, from, to, amount)));
        }
        foreach (var id in expected.Keys)
            expected[id] = 0;
        await CheckAsync();

        static (Guid From, Guid To, decimal Amount) Read(JsonElement payment) => (
            payment.GetProperty("payerUserId").GetGuid(),
            payment.GetProperty("payeeUserId").GetGuid(),
            payment.GetProperty("amount").GetDecimal());
    }
}
