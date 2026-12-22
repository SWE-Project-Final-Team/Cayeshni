using Cayeshni.Domain.Entities;

namespace Cayeshni.Application.Features.Settlements;

public interface ISettlementRepository
{
    Task<Group?> GetGroupWithMembersAsync(Guid groupId);
    Task AddSettlementAsync(Settlement settlement);
    Task SaveChangesAsync();
    Task<Settlement?> GetSettlementAsync(Guid settlementId);
    Task RemoveSettlementAsync(Settlement settlement);
    Task<List<Settlement>> GetSettlementsByGroupIdAsync(Guid groupId);
}

