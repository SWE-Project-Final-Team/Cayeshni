namespace Cayeshni.Domain.Utilities;

/// <summary>One person's money in one group. This is the only place where a balance is calculated.</summary>
public record PersonBalance(Guid UserId, decimal Paid, decimal Share, decimal Sent, decimal Received)
{
    /// <summary>More than zero: the group owes them. Less than zero: they owe the group.</summary>
    public decimal Balance => Paid - Share + Sent - Received;
}

public record SuggestedPayment(Guid PayerUserId, Guid PayeeUserId, decimal Amount);

/// <summary>Who owes and who is owed in one group. The balances of a group always add up to zero.</summary>
public class GroupBalances
{
    private readonly Dictionary<Guid, PersonBalance> _people;

    /// <param name="people">Everyone who is part of an expense or a payment, also after they left.</param>
    public GroupBalances(IEnumerable<PersonBalance> people)
    {
        _people = people.ToDictionary(p => p.UserId);
    }

    public bool HasRecords => _people.Count > 0;

    public bool IsSettled => _people.Values.All(p => p.Balance == 0);

    public PersonBalance Of(Guid userId) =>
        _people.GetValueOrDefault(userId) ?? new PersonBalance(userId, 0, 0, 0, 0);

    /// <summary>The most one person can pay another: what the payer owes or what the receiver is owed, whichever is less.</summary>
    public decimal MostPayable(Guid payerUserId, Guid payeeUserId) =>
        Math.Max(0, Math.Min(-Of(payerUserId).Balance, Of(payeeUserId).Balance));

    /// <summary>
    /// Payments that settle the whole group. Always matches the person who owes the most
    /// with the person who is owed the most, so there is at least one payment fewer than people.
    /// </summary>
    public List<SuggestedPayment> SuggestPayments()
    {
        var left = _people.Values.ToDictionary(p => p.UserId, p => p.Balance);
        var payments = new List<SuggestedPayment>();

        while (true)
        {
            // The id decides between equal balances, so everyone sees the same suggestions
            var payer = left.OrderBy(p => p.Value).ThenBy(p => p.Key).FirstOrDefault();
            var payee = left.OrderByDescending(p => p.Value).ThenBy(p => p.Key).FirstOrDefault();
            if (payer.Value >= 0 || payee.Value <= 0)
                return payments;

            var amount = Math.Min(-payer.Value, payee.Value);
            payments.Add(new SuggestedPayment(payer.Key, payee.Key, amount));
            left[payer.Key] += amount;
            left[payee.Key] -= amount;
        }
    }
}
