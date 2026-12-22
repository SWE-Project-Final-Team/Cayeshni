using Cayeshni.Application.Common.Interfaces;
using Cayeshni.Domain.Utilities;
using Cayeshni.Infrastructure.Persistence;

namespace Cayeshni.Tests.TestDoubles;

/// <summary>The real balances without the lock, which only PostgreSQL has. MoneyApiTests covers the lock.</summary>
public sealed class FakeGroupLedger : IGroupLedger
{
    private readonly GroupLedger _ledger;
    public FakeGroupLedger(AppDbContext db) => _ledger = new GroupLedger(db);

    public Task<GroupBalances> GetBalancesAsync(Guid groupId) => _ledger.GetBalancesAsync(groupId);

    public Task<Dictionary<Guid, GroupBalances>> GetBalancesAsync(IReadOnlyCollection<Guid> groupIds)
        => _ledger.GetBalancesAsync(groupIds);

    public Task<T> ChangeAsync<T>(Guid groupId, Func<Task<T>> change) => change();

    public Task ChangeAsync(Guid groupId, Func<Task> change) => change();
}
