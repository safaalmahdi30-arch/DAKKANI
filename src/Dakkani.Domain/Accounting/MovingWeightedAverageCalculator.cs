using Dakkani.Domain.Common;

namespace Dakkani.Domain.Accounting;

/// <summary>
/// Pure domain calculator for Moving Weighted Average Cost (المتوسط المرجح المتحرك).
/// Reusable identically on Windows and future Android clients.
/// </summary>
public static class MovingWeightedAverageCalculator
{
    /// <summary>
    /// Calculates the new moving weighted average unit cost after receiving new inventory.
    /// </summary>
    public static decimal CalculateOnInbound(
        decimal currentQuantity,
        decimal currentAverageCost,
        decimal incomingQuantity,
        decimal incomingUnitCost)
    {
        if (incomingQuantity <= 0m)
            throw new ArgumentOutOfRangeException(nameof(incomingQuantity), "الكمية الواردة يجب أن تكون أكبر من صفر.");
        if (incomingUnitCost < 0m)
            throw new ArgumentOutOfRangeException(nameof(incomingUnitCost), "تكلفة الوحدة لا يمكن أن تكون سالبة.");

        // If stock was zero or negative, new average starts from the incoming batch cost.
        if (currentQuantity <= 0m)
            return MoneyRules.RoundCost(incomingUnitCost);

        var currentValue = currentQuantity * currentAverageCost;
        var incomingValue = incomingQuantity * incomingUnitCost;
        var totalQuantity = currentQuantity + incomingQuantity;

        return MoneyRules.RoundCost((currentValue + incomingValue) / totalQuantity);
    }

    /// <summary>
    /// Calculates net profit strictly per DAKKANI accounting specification:
    /// Net Profit = Net Sales - Cost of Goods Sold - Operating Expenses.
    /// </summary>
    public static decimal CalculateNetProfit(
        decimal netSales,
        decimal costOfGoodsSold,
        decimal operatingExpenses)
        => MoneyRules.RoundAmount(netSales - costOfGoodsSold - operatingExpenses);
}
