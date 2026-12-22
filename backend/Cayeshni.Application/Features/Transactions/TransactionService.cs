using Cayeshni.Application.Common;
using Cayeshni.Application.Common.Exceptions;
using Cayeshni.Application.Common.Interfaces;
using Cayeshni.Domain.Entities;
using Cayeshni.Domain.Utilities;

namespace Cayeshni.Application.Features.Transactions;

public class TransactionService
{
    private readonly ITransactionRepository _repo;
    private readonly IGroupLedger _ledger;

    public TransactionService(ITransactionRepository repo, IGroupLedger ledger)
    {
        _repo = repo;
        _ledger = ledger;
    }

    public async Task<TransactionResponseDto> CreateTransactionAsync(Guid userId, CreateTransactionDto dto)
    {
        var id = dto.Id ?? Guid.NewGuid();

        return await _ledger.ChangeAsync(dto.GroupId, async () =>
        {
            // Verify user is in the group
            var group = (await _repo.GetGroupWithMembersAsync(dto.GroupId))
                .RequireMember(dto.GroupId, userId);

            // The same request sent twice is saved once
            var saved = await _repo.GetTransactionWithIncludesAsync(id);
            if (saved is not null)
            {
                if (saved.GroupId != dto.GroupId || saved.PaidByUserId != userId || saved.TotalAmount != dto.TotalAmount)
                    throw new ValidationException("This expense was already added with other details.");

                return await ToDtoAsync(saved);
            }

            // Validate currency matches group's default currency
            if (dto.Currency != group.DefaultCurrency)
                throw new ValidationException($"Transaction currency must match group's default currency ({group.DefaultCurrency}).");

            // Validate amounts
            if (!MoneyRules.IsValidAmount(dto.TotalAmount))
                throw new ValidationException("The total must be more than zero, with at most two decimals.");

            if (dto.Members is null || dto.Members.Count == 0)
                throw new ValidationException("Choose at least one person to share this expense.");

            if (dto.Members.Any(m => !MoneyRules.IsValidShare(m.AmountOwed)))
                throw new ValidationException("Each share must be zero or more, with at most two decimals.");

            // Validate members are in the group
            var memberIds = dto.Members.Select(m => m.UserId).ToList();
            if (memberIds.Distinct().Count() != memberIds.Count)
                throw new ValidationException("Each person can be listed only once.");

            var invalidMembers = memberIds.Where(id => !group.Members.Any(m => m.UserId == id)).ToList();
            if (invalidMembers.Any())
                throw new ValidationException($"The following users are not members of this group: {string.Join(", ", invalidMembers)}");

            // Validate sum of splits equals total amount
            var totalSplit = dto.Members.Sum(m => m.AmountOwed);
            if (totalSplit != dto.TotalAmount)
                throw new ValidationException($"Sum of member amounts ({totalSplit}) must equal total transaction amount ({dto.TotalAmount}).");

            // Create the transaction
            var transaction = new Transaction
            {
                Id = id,
                GroupId = dto.GroupId,
                PaidByUserId = userId,
                TotalAmount = dto.TotalAmount,
                Currency = dto.Currency,
                Category = dto.Category,
                Description = dto.Description
            };

            // Add transaction members
            foreach (var member in dto.Members)
            {
                transaction.TransactionMembers.Add(new TransactionMember
                {
                    UserId = member.UserId,
                    AmountOwed = member.AmountOwed
                });
            }

            await _repo.AddTransactionAsync(transaction);
            await _repo.SaveChangesAsync();

            return await ToDtoAsync(transaction);
        });
    }

    public async Task<List<TransactionResponseDto>> GetGroupTransactionsAsync(Guid userId, Guid groupId)
    {
        (await _repo.GetGroupWithMembersAsync(groupId)).RequireMember(groupId, userId);

        var transactions = await _repo.GetTransactionsByGroupIdAsync(groupId);

        var payerIds = transactions.Select(t => t.PaidByUserId).Distinct().ToList();
        var payerNames = new Dictionary<Guid, string>();
        foreach (var pid in payerIds)
        {
            payerNames[pid] = await _repo.GetUserNameAsync(pid) ?? string.Empty;
        }

        return transactions.Select(t => ToDto(t, payerNames[t.PaidByUserId])).ToList();
    }

    public async Task<TransactionResponseDto> GetTransactionAsync(Guid userId, Guid transactionId)
    {
        return await ToDtoAsync(await GetTransactionForMemberAsync(userId, transactionId));
    }

    public async Task DeleteTransactionAsync(Guid userId, Guid transactionId)
    {
        var groupId = (await GetTransactionForMemberAsync(userId, transactionId)).GroupId;

        await _ledger.ChangeAsync(groupId, async () =>
        {
            var transaction = await GetTransactionForMemberAsync(userId, transactionId);

            // Only the person who paid can delete
            if (transaction.PaidByUserId != userId)
                throw new ValidationException("Only the person who paid for this transaction can delete it.");

            // Someone who left would owe or be owed money again without knowing
            var group = await _repo.GetGroupWithMembersAsync(groupId);
            if (transaction.TransactionMembers.Any(tm => tm.AmountOwed > 0 && !group!.HasMember(tm.UserId)))
                throw new ValidationException("This expense cannot be deleted, because someone who shared it has left the group.");

            await _repo.RemoveTransactionAsync(transaction);
            await _repo.SaveChangesAsync();
        });
    }

    public async Task<TransactionResponseDto> UpdateTransactionAsync(Guid userId, UpdateTransactionDto dto)
    {
        var transaction = await GetTransactionForMemberAsync(userId, dto.Id);

        // Only the person who paid can edit
        if (transaction.PaidByUserId != userId)
            throw new ValidationException("Only the person who paid for this transaction can edit it.");

        // For now we only allow updating description and category so the balances never change
        if (dto.Description is not null)
            transaction.Description = dto.Description;

        if (dto.Category is not null)
            transaction.Category = dto.Category.Value;

        await _repo.SaveChangesAsync();

        return await ToDtoAsync(transaction);
    }

    private async Task<TransactionResponseDto> ToDtoAsync(Transaction transaction) =>
        ToDto(transaction, await _repo.GetUserNameAsync(transaction.PaidByUserId) ?? string.Empty);

    private static TransactionResponseDto ToDto(Transaction t, string payerName) => new(
        t.Id,
        t.GroupId,
        t.PaidByUserId,
        payerName,
        t.TotalAmount,
        t.Currency,
        t.Category,
        t.Description,
        t.CreatedAt,
        t.TransactionMembers.Select(tm => new TransactionMemberDto(tm.UserId, tm.AmountOwed)).ToList()
    );

    private async Task<Transaction> GetTransactionForMemberAsync(Guid userId, Guid transactionId)
    {
        var transaction = await _repo.GetTransactionWithIncludesAsync(transactionId);
        var group = transaction is null ? null : await _repo.GetGroupWithMembersAsync(transaction.GroupId);

        if (transaction is null || group is null || !group.HasMember(userId))
            throw new NotFoundException(nameof(Transaction), transactionId);

        return transaction;
    }
}

