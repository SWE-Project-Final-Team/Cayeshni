using Cayeshni.Application.Features.Settlements;
using Cayeshni.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Cayeshni.Infrastructure.Persistence.Repositories;

public class SettlementRepository : ISettlementRepository
{
    private readonly AppDbContext _db;

    public SettlementRepository(AppDbContext db)
    {
        _db = db;
    }

    public async Task<Group?> GetGroupWithMembersAsync(Guid groupId)
    {
        return await _db.Groups
            .Include(g => g.Members)
            .FirstOrDefaultAsync(g => g.Id == groupId);
    }

    public async Task AddSettlementAsync(Settlement settlement)
    {
        await _db.Settlements.AddAsync(settlement);
    }

    public Task SaveChangesAsync() => _db.SaveChangesAsync();

    public async Task<Settlement?> GetSettlementAsync(Guid settlementId)
    {
        return await _db.Settlements
            .FirstOrDefaultAsync(s => s.Id == settlementId);
    }

    public Task RemoveSettlementAsync(Settlement settlement)
    {
        _db.Settlements.Remove(settlement);
        return Task.CompletedTask;
    }

    public async Task<List<Settlement>> GetSettlementsByGroupIdAsync(Guid groupId)
    {
        return await _db.Settlements
            .Where(s => s.GroupId == groupId)
            .OrderByDescending(s => s.CreatedAt)
            .ToListAsync();
    }
}

