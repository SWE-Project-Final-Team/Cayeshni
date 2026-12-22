using Cayeshni.Application.Common;
using Cayeshni.Application.Common.Exceptions;
using Cayeshni.Domain.Entities;
using Cayeshni.Domain.Utilities;

namespace Cayeshni.Application.Features.Settlements;

public class SettlementService
{
    private readonly ISettlementRepository _repo;

    public SettlementService(ISettlementRepository repo)
    {
        _repo = repo;
    }

    public async Task<SettlementResponseDto> CreateSettlementAsync(Guid userId, CreateSettlementDto dto)
    {
        var group = (await _repo.GetGroupWithMembersAsync(dto.GroupId))
            .RequireMember(dto.GroupId, userId);

        // People record only their own payments
        if (userId != dto.PayerUserId)
            throw new ValidationException("User can only create settlements as the payer.");

        if (!group.HasMember(dto.PayeeUserId))
            throw new ValidationException("Payer and payee must be members of the group.");

        if (dto.PayerUserId == dto.PayeeUserId)
            throw new ValidationException("Payer and payee must be different users.");

        // Validate currency matches group's default currency
        if (dto.Currency != group.DefaultCurrency)
            throw new ValidationException($"Settlement currency must match group's default currency ({group.DefaultCurrency}).");

        // Validate amounts
        if (!MoneyRules.IsValidAmount(dto.Amount))
            throw new ValidationException("The amount must be more than zero, with at most two decimals.");

        if (dto.Allocations is null || dto.Allocations.Count == 0)
            throw new ValidationException("Choose at least one expense to settle.");

        if (dto.Allocations.Any(a => !MoneyRules.IsValidAmount(a.AllocatedAmount)))
            throw new ValidationException("Each allocated amount must be more than zero, with at most two decimals.");

        if (dto.Allocations.Any(a => a.DebtorUserId != dto.PayerUserId))
            throw new ValidationException("A payment can only settle the payer's own shares.");

        if (dto.Allocations.Select(a => a.TransactionId).Distinct().Count() != dto.Allocations.Count)
            throw new ValidationException("Each expense can be listed only once.");

        // Validate that total amount equals sum of allocations
        var totalAllocated = dto.Allocations.Sum(a => a.AllocatedAmount);
        if (totalAllocated != dto.Amount)
            throw new ValidationException($"Settlement amount ({dto.Amount}) must equal sum of allocations ({totalAllocated}).");

        // Load transactions for this group to validate allocations
        var transactions = await _repo.GetTransactionsByGroupIdAsync(dto.GroupId);

        foreach (var allocation in dto.Allocations)
        {
            var transaction = transactions.FirstOrDefault(t => t.Id == allocation.TransactionId)
                ?? throw new NotFoundException(nameof(Transaction), allocation.TransactionId);

            if (transaction.GroupId != dto.GroupId)
                throw new ValidationException($"Transaction {allocation.TransactionId} does not belong to this group.");

            if (transaction.PaidByUserId != dto.PayeeUserId)
                throw new ValidationException("A payment can only settle expenses that the receiver paid for.");

            var transactionMember = transaction.TransactionMembers
                .FirstOrDefault(tm => tm.UserId == allocation.DebtorUserId)
                ?? throw new ValidationException($"User {allocation.DebtorUserId} is not part of transaction {allocation.TransactionId}.");

            // Calculate remaining amount owed
            var alreadySettled = await _repo.SumExistingAllocationsForTransactionAndDebtorAsync(allocation.TransactionId, allocation.DebtorUserId);

            var remainingOwed = transactionMember.AmountOwed - alreadySettled;
            if (allocation.AllocatedAmount > remainingOwed)
                throw new ValidationException(
                    $"Allocated amount ({allocation.AllocatedAmount}) exceeds remaining amount owed ({remainingOwed}) for user {allocation.DebtorUserId} in transaction {allocation.TransactionId}.");
        }

        // Create the settlement
        var settlement = new Settlement
        {
            GroupId = dto.GroupId,
            PayerUserId = dto.PayerUserId,
            PayeeUserId = dto.PayeeUserId,
            Amount = dto.Amount,
            Currency = dto.Currency,
            note = dto.Note,
            CreatedAt = DateTime.UtcNow
        };

        await _repo.AddSettlementAsync(settlement);
        await _repo.SaveChangesAsync();

        // Create allocation records
        var allocations = dto.Allocations.Select(allocation => new SettlementAllocation
        {
            SettlementId = settlement.Id,
            TransactionId = allocation.TransactionId,
            DebtorUserId = allocation.DebtorUserId,
            AllocatedAmount = allocation.AllocatedAmount
        }).ToList();

        await _repo.AddSettlementAllocationsAsync(allocations);
        await _repo.SaveChangesAsync();

        return new SettlementResponseDto(
            settlement.Id,
            settlement.GroupId,
            settlement.PayerUserId,
            settlement.PayeeUserId,
            settlement.Amount,
            settlement.Currency,
            settlement.CreatedAt,
            settlement.note,
            dto.Allocations
        );
    }

    public async Task DeleteSettlementAsync(Guid userId, SettlementResponseDto settlement)
    {
        var entity = await GetSettlementForMemberAsync(userId, settlement.Id);

        // Authorization: only payer or payee can delete
        if (userId != entity.PayerUserId && userId != entity.PayeeUserId)
            throw new ValidationException("Only payer or payee can delete this settlement.");

        await _repo.RemoveSettlementAsync(entity);
        await _repo.SaveChangesAsync();
    }

    public async Task UpdateSettlementAsync(Guid userId, SettlementResponseDto settlement)
    {
        var entity = await GetSettlementForMemberAsync(userId, settlement.Id);

        // Authorization: only payer can update
        if (userId != entity.PayerUserId)
            throw new ValidationException("Only the payer can update a settlement.");

        // For now, allow updating the note only
        entity.note = settlement.Note;

        await _repo.SaveChangesAsync();
    }

    public async Task<List<SettlementResponseDto>> GetGroupSettlementsAsync(Guid userId, Guid groupId)
    {
        (await _repo.GetGroupWithMembersAsync(groupId)).RequireMember(groupId, userId);

        var settlements = await _repo.GetSettlementsByGroupIdAsync(groupId);

        return settlements.Select(s => new SettlementResponseDto(
            s.Id,
            s.GroupId,
            s.PayerUserId,
            s.PayeeUserId,
            s.Amount,
            s.Currency,
            s.CreatedAt,
            s.note,
            s.Allocations.Select(a => new SettlementAllocationDto(
                a.TransactionId,
                a.DebtorUserId,
                a.AllocatedAmount
            )).ToList()
        )).ToList();
    }

    private async Task<Settlement> GetSettlementForMemberAsync(Guid userId, Guid settlementId)
    {
        var settlement = await _repo.GetSettlementWithAllocationsAsync(settlementId);
        var group = settlement is null ? null : await _repo.GetGroupWithMembersAsync(settlement.GroupId);

        if (settlement is null || group is null || !group.HasMember(userId))
            throw new NotFoundException(nameof(Settlement), settlementId);

        return settlement;
    }
}

