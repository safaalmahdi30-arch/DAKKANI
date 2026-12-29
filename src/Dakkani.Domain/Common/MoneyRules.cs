namespace Dakkani.Domain.Common;

/// <summary>
/// Central monetary constants and rounding helpers.
/// All financial calculations in DAKKANI strictly use <see cref="decimal"/> — never floating-point.
/// </summary>
public static class MoneyRules
{
    public const string DefaultCurrencyCode = "YER";
    public const string DefaultCurrencySymbol = "ر.ي";
    public const int AmountDecimals = 2;
    public const int CostDecimals = 4;
    public const int QuantityDecimals = 4;

    public static decimal RoundAmount(decimal value)
        => decimal.Round(value, AmountDecimals, MidpointRounding.AwayFromZero);

    public static decimal RoundCost(decimal value)
        => decimal.Round(value, CostDecimals, MidpointRounding.AwayFromZero);

    public static decimal RoundQuantity(decimal value)
        => decimal.Round(value, QuantityDecimals, MidpointRounding.AwayFromZero);

    public static string Format(decimal value, string symbol = DefaultCurrencySymbol)
        => $"{RoundAmount(value):N2} {symbol}";
}
