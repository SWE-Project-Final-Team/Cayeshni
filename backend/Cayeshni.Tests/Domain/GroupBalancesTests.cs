using Cayeshni.Domain.Utilities;

namespace Cayeshni.Tests.Domain;

public class GroupBalancesTests
{
    private readonly Guid _ali = Guid.NewGuid();
    private readonly Guid _bob = Guid.NewGuid();
    private readonly Guid _cat = Guid.NewGuid();

    private static PersonBalance Person(Guid id, decimal balance) =>
        balance > 0 ? new(id, balance, 0, 0, 0) : new(id, 0, -balance, 0, 0);

    [Fact]
    public void Balance_IsPaidMinusShare_PlusSent_MinusReceived() =>
        Assert.Equal(58.5m, new PersonBalance(_ali, Paid: 90, Share: 30, Sent: 5.5m, Received: 7).Balance);

    [Fact]
    public void MostPayable_IsTheSmallerOfWhatIsOwedAndWhatIsDue()
    {
        var balances = new GroupBalances([Person(_ali, 70), Person(_bob, -100), Person(_cat, 30)]);

        Assert.Equal(70, balances.MostPayable(_bob, _ali));
        Assert.Equal(30, balances.MostPayable(_bob, _cat));
        Assert.Equal(0, balances.MostPayable(_ali, _bob));
        Assert.Equal(0, balances.MostPayable(_cat, _ali));
        Assert.Equal(0, balances.MostPayable(Guid.NewGuid(), _ali));
    }

    [Fact]
    public void NoExpenses_IsSettledWithoutRecords()
    {
        var balances = new GroupBalances([]);

        Assert.True(balances.IsSettled);
        Assert.False(balances.HasRecords);
        Assert.Equal(0, balances.Of(_ali).Balance);
        Assert.Empty(balances.SuggestPayments());
    }

    [Fact]
    public void Suggestions_CanAllBePaid_AndSettleEveryGroup()
    {
        var random = new Random(5);
        for (var round = 0; round < 1000; round++)
        {
            var people = Enumerable.Range(0, 2 + random.Next(9)).Select(_ => Guid.NewGuid()).ToList();
            var cents = people.Skip(1).Select(_ => random.Next(-500_000, 500_000)).ToList();
            var left = people.Zip(cents.Prepend(-cents.Sum()), (id, c) => (id, Balance: c / 100m))
                .ToDictionary(p => p.id, p => p.Balance);

            var payments = new GroupBalances(left.Select(p => Person(p.Key, p.Value))).SuggestPayments();

            Assert.True(payments.Count < people.Count);
            foreach (var (payer, payee, amount) in payments)
            {
                var now = new GroupBalances(left.Select(p => Person(p.Key, p.Value)));
                Assert.InRange(amount, 0.01m, now.MostPayable(payer, payee));
                left[payer] += amount;
                left[payee] -= amount;
            }
            Assert.All(left.Values, balance => Assert.Equal(0, balance));
        }
    }

    [Fact]
    public void Suggestions_AreTheSame_InAnyOrder()
    {
        PersonBalance[] people = [Person(_ali, 10), Person(_bob, -10), Person(_cat, 10), Person(Guid.NewGuid(), -10)];

        Assert.Equal(new GroupBalances(people).SuggestPayments(), new GroupBalances(people.Reverse()).SuggestPayments());
    }
}
