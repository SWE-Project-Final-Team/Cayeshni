namespace Cayeshni.Domain.Utilities;

/// <summary>Rules every stored amount must follow. Amounts are stored as numeric(18,2).</summary>
public static class MoneyRules
{
    public const decimal MaxAmount = 9_999_999_999_999_999.99m;

    /// <summary>More than zero, for totals and payments.</summary>
    public static bool IsValidAmount(decimal amount) => amount > 0 && IsValidShare(amount);

    /// <summary>Zero or more, for one person's share of an expense.</summary>
    public static bool IsValidShare(decimal amount) =>
        amount >= 0 && amount <= MaxAmount && decimal.Round(amount, 2) == amount;
}
