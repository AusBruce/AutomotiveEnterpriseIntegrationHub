using System.Globalization;

namespace AEIH.Infrastructure.Oem;

internal static class ExactDecimal
{
    public static bool TryRead(ReadOnlySpan<char> number, out decimal value)
    {
        value = 0;
        if (!TryNormalize(number, out var source))
        {
            return false;
        }

        if (source.Digits.Length == 0)
        {
            return true;
        }

        if (source.Digits.Length > 29)
        {
            return false;
        }

        // decimal.TryParse can round at the precision limit. Compare the normalized
        // decimal representation with the original JSON number to detect rounding.
        return decimal.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
            && TryNormalize(value.ToString("G29", CultureInfo.InvariantCulture), out var parsed)
            && source == parsed;
    }

    private static bool TryNormalize(ReadOnlySpan<char> number, out (string Digits, long Exponent) normalized)
    {
        if (number[0] == '-')
        {
            number = number[1..];
        }

        var exponentIndex = number.IndexOfAny('e', 'E');
        var mantissa = exponentIndex < 0 ? number : number[..exponentIndex];
        var point = mantissa.IndexOf('.');
        var integer = point < 0 ? mantissa : mantissa[..point];
        var fraction = point < 0 ? ReadOnlySpan<char>.Empty : mantissa[(point + 1)..];
        var digits = string.Concat(integer, fraction).AsSpan().TrimStart('0');
        if (digits.IsEmpty)
        {
            normalized = ("", 0);
            return true;
        }

        var exponent = 0;
        if (exponentIndex >= 0 && !int.TryParse(number[(exponentIndex + 1)..],
            NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out exponent))
        {
            normalized = default;
            return false;
        }

        var significant = digits.TrimEnd('0');
        normalized = (significant.ToString(), (long)exponent - fraction.Length + digits.Length - significant.Length);
        return true;
    }
}
