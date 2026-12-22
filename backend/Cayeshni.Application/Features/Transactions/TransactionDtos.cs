using Cayeshni.Domain.Enums;

namespace Cayeshni.Application.Features.Transactions;

public record TransactionMemberDto(
    Guid UserId,
    decimal AmountOwed
);

/// <param name="Id">Chosen by the app that sends it, so the same expense sent twice is saved once.</param>
public record CreateTransactionDto(
    Guid GroupId,
    decimal TotalAmount,
    Currency Currency,
    TransactionCategory Category = TransactionCategory.Other,
    string? Description = null,
    List<TransactionMemberDto>? Members = null,
    Guid? Id = null
);

public record TransactionResponseDto(
    Guid Id,
    Guid GroupId,
    Guid PaidByUserId,
    string PaidByDisplayName,
    decimal TotalAmount,
    Currency Currency,
    TransactionCategory Category,
    string? Description,
    DateTime CreatedAt,
    List<TransactionMemberDto> Members
);

public record UpdateTransactionDto(
    Guid Id,
    string? Description = null,
    TransactionCategory? Category = null
);
