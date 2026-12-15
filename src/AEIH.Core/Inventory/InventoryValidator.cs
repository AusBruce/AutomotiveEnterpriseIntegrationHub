namespace AEIH.Core.Inventory;

public static class InventoryValidator
{
    public static InventoryRowValidationResult ValidateRow(InventoryItemInput input) => ValidateWithKey(input).Result;

    public static IReadOnlyList<InventoryRowValidationResult> ValidateSnapshot(IReadOnlyList<InventoryItemInput> rows)
    {
        var results = new InventoryRowValidationResult[rows.Count];
        var keys = new InventoryKey?[results.Length];
        var seenKeys = new HashSet<InventoryKey>();
        var duplicateKeys = new HashSet<InventoryKey>();

        for (var index = 0; index < results.Length; index++)
        {
            var (key, result) = ValidateWithKey(rows[index]);
            keys[index] = key;
            results[index] = result;

            // A row with a valid key can conflict even if another field is invalid.
            if (key is { } normalizedKey && !seenKeys.Add(normalizedKey))
            {
                duplicateKeys.Add(normalizedKey);
            }
        }

        for (var index = 0; index < results.Length; index++)
        {
            if (keys[index] is { } key && duplicateKeys.Contains(key))
            {
                results[index] = new InventoryRowValidationResult(
                    null, [.. results[index].Errors, InventoryValidationCode.DuplicateInventoryKey]);
            }
        }

        return Array.AsReadOnly(results);
    }

    private static (InventoryKey? Key, InventoryRowValidationResult Result) ValidateWithKey(InventoryItemInput input)
    {
        var errors = new List<InventoryValidationCode>();
        var key = ValidateKey(input, errors);
        var currencyCode = input.CurrencyCode?.Trim();

        if (input.AvailableQuantity < 0)
        {
            errors.Add(InventoryValidationCode.NegativeAvailableQuantity);
        }

        if (input.UnitPrice is < 0m)
        {
            errors.Add(InventoryValidationCode.NegativeUnitPrice);
        }

        if (input.UnitPrice.HasValue != (currencyCode is not null))
        {
            errors.Add(InventoryValidationCode.IncompletePriceCurrencyPair);
        }

        if (currencyCode is not null && (currencyCode.Length != 3 || !currencyCode.All(char.IsAsciiLetter)))
        {
            errors.Add(InventoryValidationCode.InvalidCurrencyCode);
        }

        if (key is not { } validKey || errors.Count != 0)
        {
            return (key, new InventoryRowValidationResult(null, errors.AsReadOnly()));
        }

        var item = new InventoryItem(
            validKey,
            input.AvailableQuantity,
            TrimOrNull(input.Description),
            input.UnitPrice,
            currencyCode?.ToUpperInvariant(),
            input.SourceUpdatedAt?.ToUniversalTime());

        return (key, new InventoryRowValidationResult(item, []));
    }

    private static InventoryKey? ValidateKey(InventoryItemInput input, List<InventoryValidationCode> errors)
    {
        var partnerCode = TrimOrNull(input.PartnerCode);
        var sku = TrimOrNull(input.Sku);
        var locationCode = TrimOrNull(input.LocationCode);

        if (partnerCode is not null && sku is not null && locationCode is not null)
        {
            return new InventoryKey(partnerCode.ToLowerInvariant(), sku, locationCode.ToUpperInvariant());
        }

        if (partnerCode is null)
        {
            errors.Add(InventoryValidationCode.PartnerCodeRequired);
        }

        if (sku is null)
        {
            errors.Add(InventoryValidationCode.SkuRequired);
        }

        if (locationCode is null)
        {
            errors.Add(InventoryValidationCode.LocationCodeRequired);
        }

        return null;
    }

    private static string? TrimOrNull(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }
}
