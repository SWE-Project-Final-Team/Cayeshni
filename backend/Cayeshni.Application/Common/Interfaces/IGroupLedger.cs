using Cayeshni.Domain.Utilities;

namespace Cayeshni.Application.Common.Interfaces;

/// <summary>Balances of groups, and the one safe way to change something that affects them.</summary>
public interface IGroupLedger
{
    Task<GroupBalances> GetBalancesAsync(Guid groupId);

    /// <summary>Has an entry for every group that was asked for.</summary>
    Task<Dictionary<Guid, GroupBalances>> GetBalancesAsync(IReadOnlyCollection<Guid> groupIds);

    /// <summary>
    /// Runs the change in one database transaction, while other changes to the same group wait.
    /// Load everything inside the change. It may run again after a lost connection.
    /// </summary>
    Task<T> ChangeAsync<T>(Guid groupId, Func<Task<T>> change);

    Task ChangeAsync(Guid groupId, Func<Task> change);
}
