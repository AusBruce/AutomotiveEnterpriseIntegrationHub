using System.Text.Json;
using AEIH.Core.Inventory;

namespace AEIH.Infrastructure.Oem;

internal sealed class OemRowReader
{
    private readonly List<OemWireError> _errors = [];

    public IReadOnlyList<OemWireError> Errors => _errors.AsReadOnly();

    public void AddError(string field, OemWireErrorCode code) => _errors.Add(new OemWireError(field, code));

    public string? ReadString(JsonElement token, string field)
    {
        if (token.ValueKind == JsonValueKind.String)
        {
            if (TryDecodeString(token, out var value))
            {
                return value;
            }

            AddError(field, OemWireErrorCode.InvalidString);
        }
        else if (!IsAbsent(token))
        {
            AddError(field, OemWireErrorCode.InvalidType);
        }

        return null;
    }

    public static bool TryDecodeString(JsonElement token, out string? value)
    {
        value = null;
        if (token.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        try
        {
            value = token.GetString();
            return true;
        }
        catch (InvalidOperationException)
        {
            // String tokens can contain unpaired surrogate escapes that fail on access.
            return false;
        }
    }

    public int ReadQuantity(JsonElement token, string field)
    {
        if (token.ValueKind == JsonValueKind.Number)
        {
            if (token.TryGetInt32(out var quantity))
            {
                return quantity;
            }

            AddError(field, OemWireErrorCode.InvalidNumber);
        }
        else
        {
            AddError(field, IsAbsent(token) ? OemWireErrorCode.MissingRequiredValue : OemWireErrorCode.InvalidType);
        }

        // Retain the other fields for Core validation and duplicate-key checks.
        // Any wire error prevents publication of this row's canonical item.
        return 0;
    }

    public decimal? ReadPrice(JsonElement token, string field)
    {
        if (token.ValueKind == JsonValueKind.Number)
        {
            if (ExactDecimal.TryRead(token.GetRawText(), out var value))
            {
                return value;
            }

            AddError(field, OemWireErrorCode.InvalidNumber);
        }
        else if (!IsAbsent(token))
        {
            AddError(field, OemWireErrorCode.InvalidType);
        }

        return null;
    }

    public T? ReadObject<T>(JsonElement token, string field, bool required) where T : class
    {
        if (token.ValueKind == JsonValueKind.Object)
        {
            return token.Deserialize<T>();
        }

        if (!IsAbsent(token))
        {
            AddError(field, OemWireErrorCode.InvalidType);
        }
        else if (required)
        {
            AddError(field, OemWireErrorCode.MissingRequiredValue);
        }

        return null;
    }

    private static bool IsAbsent(JsonElement token) => token.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null;
}
