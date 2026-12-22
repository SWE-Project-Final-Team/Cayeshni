using Cayeshni.Domain.Enums;

namespace Cayeshni.Application.Features.Settlements;

/// <param name="Id">Chosen by the app that sends it, so the same payment sent twice is saved once.</param>
public record CreateSettlementDto(
    Guid GroupId,
    Guid PayerUserId,
    Guid PayeeUserId,
    decimal Amount,
    Currency Currency,
    string? Note = null,
    Guid? Id = null
);

public record SettlementResponseDto(
    Guid Id,
    Guid GroupId,
    Guid PayerUserId,
    Guid PayeeUserId,
    decimal Amount,
    Currency Currency,
    DateTime CreatedAt,
    string? Note
);
