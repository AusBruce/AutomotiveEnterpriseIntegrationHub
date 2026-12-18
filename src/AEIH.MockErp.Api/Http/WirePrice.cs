using System.Globalization;
using System.Text.Json;
using AEIH.MockErp.Api.Data;

namespace AEIH.MockErp.Api.Http;

internal static class WirePrice
{
    public static string Display(decimal price) => price.ToString("0.############################", CultureInfo.InvariantCulture);

    public static decimal? Parse(JsonElement token)
    {
        if (token.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
            return null;
        if (token.ValueKind != JsonValueKind.Number)
            throw ApiError.BadRequest();

        // Build the exact base-10 expansion from JSON digits. TryGetDecimal alone can round.
        var number = token.GetRawText().AsSpan();
        var exponentIndex = number.IndexOfAny('e', 'E');
        var mantissa = exponentIndex < 0 ? number : number[..exponentIndex];
        var dot = mantissa.IndexOf('.');
        var fractionLength = dot < 0 ? 0 : mantissa.Length - dot - 1;
        var digits = mantissa.ToString().TrimStart('-').Replace(".", "").AsSpan().TrimStart('0');
        if (digits.IsEmpty)
            return 0m;
        var exponent = 0;
        if (number[0] == '-' || (exponentIndex >= 0 &&
            !int.TryParse(number[(exponentIndex + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out exponent)))
            throw ApiError.Invalid();

        var significant = digits.TrimEnd('0');
        var zeros = 28L + exponent - fractionLength + (digits.Length - significant.Length);
        if (zeros < 0 || significant.Length > 29 || significant.Length + zeros > 57)
            throw ApiError.Invalid();
        try
        {
            return PriceCodec.Decode((significant.ToString() + new string('0', (int)zeros)).PadLeft(57, '0'));
        }
        catch (FormatException)
        {
            throw ApiError.Invalid();
        }
    }
}
