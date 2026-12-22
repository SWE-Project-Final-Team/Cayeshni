using Cayeshni.Application.Common.Interfaces;

namespace Cayeshni.Application.Features.Dashboard;

public class DashboardService
{
    private readonly IDashboardRepository _repo;
    private readonly IGroupLedger _ledger;

    public DashboardService(IDashboardRepository repo, IGroupLedger ledger)
    {
        _repo = repo;
        _ledger = ledger;
    }

    public async Task<IReadOnlyList<DashboardGroupBalanceDto>> GetGroupBalancesAsync(Guid userId)
    {
        var memberships = await _repo.GetMembershipsForUserAsync(userId);

        if (memberships.Count == 0)
            return Array.Empty<DashboardGroupBalanceDto>();

        var groupIds = memberships.Select(m => m.GroupId).Distinct().ToList();

        var balances = await _ledger.GetBalancesAsync(groupIds);

        return memberships.Select(m =>
        {
            var balance = balances[m.GroupId].Of(userId).Balance;
            return new DashboardGroupBalanceDto(
                m.GroupId,
                m.Group.Name,
                m.Group.DefaultCurrency,
                YouOwe: Math.Max(0, -balance),
                YouAreOwed: Math.Max(0, balance));
        }).ToList();
    }

    public async Task<IReadOnlyList<DashboardActivityItemDto>> GetRecentActivityAsync(Guid userId, int limit = 20)
    {
        limit = Math.Clamp(limit, 1, 50);

        var groupMemberships = await _repo.GetMembershipsForUserAsync(userId);
        var groupIds = groupMemberships.Select(m => m.GroupId).Distinct().ToList();

        if (groupIds.Count == 0)
            return Array.Empty<DashboardActivityItemDto>();

        var recentTx = await _repo.GetTransactionsByGroupIdsAsync(groupIds);

        var recentSettlements = await _repo.GetSettlementsByGroupIdsAsync(groupIds);

        var userIds = new HashSet<Guid>();
        foreach (var t in recentTx)
            userIds.Add(t.PaidByUserId);
        foreach (var s in recentSettlements)
        {
            userIds.Add(s.PayerUserId);
            userIds.Add(s.PayeeUserId);
        }

        var names = await _repo.GetUserNamesByIdsAsync(userIds);

        var txItems = recentTx.Select(t => new DashboardActivityItemDto(
            Kind: "transaction",
            Id: t.Id,
            GroupId: t.GroupId,
            GroupName: t.Group?.Name ?? "Unknown",
            CreatedAt: t.CreatedAt,
            Currency: t.Currency,
            Amount: t.TotalAmount,
            Description: t.Description,
            ActorUserId: t.PaidByUserId,
            ActorName: names.GetValueOrDefault(t.PaidByUserId) ?? "Someone",
            CounterpartyUserId: null,
            CounterpartyName: null,
            Note: null
        ));

        var settlementItems = recentSettlements.Select(s => new DashboardActivityItemDto(
            Kind: "settlement",
            Id: s.Id,
            GroupId: s.GroupId,
            GroupName: s.Group?.Name ?? "Unknown",
            CreatedAt: s.CreatedAt,
            Currency: s.Currency,
            Amount: s.Amount,
            Description: null,
            ActorUserId: s.PayerUserId,
            ActorName: names.GetValueOrDefault(s.PayerUserId) ?? "Someone",
            CounterpartyUserId: s.PayeeUserId,
            CounterpartyName: names.GetValueOrDefault(s.PayeeUserId) ?? "Someone",
            Note: s.note
        ));

        return txItems
            .Concat(settlementItems)
            .OrderByDescending(x => x.CreatedAt)
            .Take(limit)
            .ToList();
    }
}

