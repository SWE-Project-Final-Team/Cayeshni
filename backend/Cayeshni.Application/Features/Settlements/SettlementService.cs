using Cayeshni.Application.Common;
using Cayeshni.Application.Common.Exceptions;
using Cayeshni.Application.Common.Interfaces;
using Cayeshni.Domain.Entities;
using Cayeshni.Domain.Utilities;

namespace Cayeshni.Application.Features.Settlements;

public class SettlementService
{
    private readonly ISettlementRepository _repo;
    private readonly IGroupLedger _ledger;

    public SettlementService(ISettlementRepository repo, IGroupLedger ledger)
    {
        _repo = repo;
        _ledger = ledger;
    }

    /// <summary>Either the person who paid or the person who received the money can record it.</summary>
    public async Task<SettlementResponseDto> CreateSettlementAsync(Guid userId, CreateSettlementDto dto)
    {
        var id = dto.Id ?? Guid.NewGuid();

        return await _ledger.ChangeAsync(dto.GroupId, async () =>
        {
            var group = (await _repo.GetGroupWithMembersAsync(dto.GroupId))
                .RequireMember(dto.GroupId, userId);

            if (userId != dto.PayerUserId && userId != dto.PayeeUserId)
                throw new ValidationException("You can only record payments that you made or received.");

            if (!group.HasMember(dto.PayerUserId) || !group.HasMember(dto.PayeeUserId))
                throw new ValidationException("Payer and payee must be members of the group.");

            if (dto.PayerUserId == dto.PayeeUserId)
                throw new ValidationException("Payer and payee must be different users.");

            // The same request sent twice is saved once
            var saved = await _repo.GetSettlementAsync(id);
            if (saved is not null)
            {
                if (saved.GroupId != dto.GroupId || saved.PayerUserId != dto.PayerUserId
                    || saved.PayeeUserId != dto.PayeeUserId || saved.Amount != dto.Amount)
                    throw new ValidationException("This payment was already recorded with other details.");

                return ToDto(saved);
            }

            // Validate currency matches group's default currency
            if (dto.Currency != group.DefaultCurrency)
                throw new ValidationException($"Settlement currency must match group's default currency ({group.DefaultCurrency}).");

            // Validate amount
            if (!MoneyRules.IsValidAmount(dto.Amount))
                throw new ValidationException("The amount must be more than zero, with at most two decimals.");

            var balances = await _ledger.GetBalancesAsync(dto.GroupId);

            if (balances.Of(dto.PayerUserId).Balance >= 0)
                throw new ValidationException("The person paying does not owe anything in this group.");

            if (balances.Of(dto.PayeeUserId).Balance <= 0)
                throw new ValidationException("The person receiving is not owed anything in this group.");

            var most = balances.MostPayable(dto.PayerUserId, dto.PayeeUserId);
            if (dto.Amount > most)
                throw new ValidationException(FormattableString.Invariant($"This payment can be {most:0.00} at most."));

            // Create the settlement
            var settlement = new Settlement
            {
                Id = id,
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

            return ToDto(settlement);
        });
    }

    public async Task DeleteSettlementAsync(Guid userId, SettlementResponseDto settlement)
    {
        var groupId = (await GetSettlementForMemberAsync(userId, settlement.Id)).GroupId;

        await _ledger.ChangeAsync(groupId, async () =>
        {
            var entity = await GetSettlementForMemberAsync(userId, settlement.Id);

            // Authorization: only payer or payee can delete
            if (userId != entity.PayerUserId && userId != entity.PayeeUserId)
                throw new ValidationException("Only payer or payee can delete this settlement.");

            // Someone who left would owe money again without knowing
            var group = await _repo.GetGroupWithMembersAsync(groupId);
            if (!group!.HasMember(entity.PayerUserId) || !group.HasMember(entity.PayeeUserId))
                throw new ValidationException("This payment cannot be deleted, because one of the two people has left the group.");

            await _repo.RemoveSettlementAsync(entity);
            await _repo.SaveChangesAsync();
        });
    }

    public async Task UpdateSettlementAsync(Guid userId, SettlementResponseDto settlement)
    {
        var entity = await GetSettlementForMemberAsync(userId, settlement.Id);

        // Authorization: either side can have recorded it, so either side can correct the note
        if (userId != entity.PayerUserId && userId != entity.PayeeUserId)
            throw new ValidationException("Only payer or payee can update this settlement.");

        // For now, allow updating the note only
        entity.note = settlement.Note;

        await _repo.SaveChangesAsync();
    }

    public async Task<List<SettlementResponseDto>> GetGroupSettlementsAsync(Guid userId, Guid groupId)
    {
        (await _repo.GetGroupWithMembersAsync(groupId)).RequireMember(groupId, userId);

        var settlements = await _repo.GetSettlementsByGroupIdAsync(groupId);

        return settlements.Select(ToDto).ToList();
    }

    private static SettlementResponseDto ToDto(Settlement s) => new(
        s.Id,
        s.GroupId,
        s.PayerUserId,
        s.PayeeUserId,
        s.Amount,
        s.Currency,
        s.CreatedAt,
        s.note
    );

    private async Task<Settlement> GetSettlementForMemberAsync(Guid userId, Guid settlementId)
    {
        var settlement = await _repo.GetSettlementAsync(settlementId);
        var group = settlement is null ? null : await _repo.GetGroupWithMembersAsync(settlement.GroupId);

        if (settlement is null || group is null || !group.HasMember(userId))
            throw new NotFoundException(nameof(Settlement), settlementId);

        return settlement;
    }
}

