using Cayeshni.Application.Common.Interfaces;
using Cayeshni.Domain.Utilities;
using Microsoft.EntityFrameworkCore;

namespace Cayeshni.Infrastructure.Persistence;

public class GroupLedger : IGroupLedger
{
    private const int Paid = 0;
    private const int Share = 1;
    private const int Sent = 2;
    private const int Received = 3;

    private readonly AppDbContext _db;

    public GroupLedger(AppDbContext db)
    {
        _db = db;
    }

    public async Task<GroupBalances> GetBalancesAsync(Guid groupId)
    {
        return (await GetBalancesAsync([groupId]))[groupId];
    }

    public async Task<Dictionary<Guid, GroupBalances>> GetBalancesAsync(IReadOnlyCollection<Guid> groupIds)
    {
        // One query, so a payment saved in between can never be counted for one person only
        var sums = await _db.Transactions
            .Where(t => groupIds.Contains(t.GroupId))
            .Select(t => new { t.GroupId, UserId = t.PaidByUserId, Kind = Paid, Amount = t.TotalAmount })
            .Concat(_db.TransactionMembers
                .Where(m => groupIds.Contains(m.Transaction.GroupId))
                .Select(m => new { m.Transaction.GroupId, m.UserId, Kind = Share, Amount = m.AmountOwed }))
            .Concat(_db.Settlements
                .Where(s => groupIds.Contains(s.GroupId))
                .Select(s => new { s.GroupId, UserId = s.PayerUserId, Kind = Sent, s.Amount }))
            .Concat(_db.Settlements
                .Where(s => groupIds.Contains(s.GroupId))
                .Select(s => new { s.GroupId, UserId = s.PayeeUserId, Kind = Received, s.Amount }))
            .GroupBy(x => new { x.GroupId, x.UserId, x.Kind })
            .Select(g => new { g.Key.GroupId, g.Key.UserId, g.Key.Kind, Amount = g.Sum(x => x.Amount) })
            .ToListAsync();

        var byGroup = sums.ToLookup(s => s.GroupId);

        return groupIds.Distinct().ToDictionary(id => id, id => new GroupBalances(byGroup[id]
            .GroupBy(s => s.UserId)
            .Select(person =>
            {
                decimal Total(int kind) => person.Where(s => s.Kind == kind).Sum(s => s.Amount);
                return new PersonBalance(person.Key, Total(Paid), Total(Share), Total(Sent), Total(Received));
            })));
    }

    public Task<T> ChangeAsync<T>(Guid groupId, Func<Task<T>> change)
    {
        return _db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            // Nothing read before the lock may be used after it
            _db.ChangeTracker.Clear();

            await using var transaction = await _db.Database.BeginTransactionAsync();
            await _db.Database.ExecuteSqlAsync($"""SELECT 1 FROM "Groups" WHERE "Id" = {groupId} FOR UPDATE""");

            var result = await change();
            await transaction.CommitAsync();
            return result;
        });
    }

    public Task ChangeAsync(Guid groupId, Func<Task> change)
    {
        return ChangeAsync(groupId, async () =>
        {
            await change();
            return true;
        });
    }
}
