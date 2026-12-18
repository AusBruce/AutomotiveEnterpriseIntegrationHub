using System.Globalization;

namespace AEIH.MockErp.Api.Data;

public static class PriceCodec
{
    private const int WholeDigits = 29;
    private const int Scale = 28;

    public static string Encode(decimal price)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(price);
        // Keep the decimal unscaled, even at decimal.MaxValue.
        var parts = price.ToString(CultureInfo.InvariantCulture).Split('.');
        var fraction = parts.Length == 2 ? parts[1] : "";
        return parts[0].PadLeft(WholeDigits, '0') + fraction.PadRight(Scale, '0');
    }

    public static decimal Decode(string digits)
    {
        if (digits.Length != WholeDigits + Scale || !digits.All(char.IsAsciiDigit) ||
            !decimal.TryParse(digits.Insert(WholeDigits, "."), NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out var price) || Encode(price) != digits)
        {
            throw new FormatException("Invalid or inexact stored supplier price.");
        }

        return price;
    }
}
