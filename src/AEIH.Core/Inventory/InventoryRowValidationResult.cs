namespace AEIH.Core.Inventory;

public sealed class InventoryRowValidationResult
{
    internal InventoryRowValidationResult(InventoryItem? item, IReadOnlyList<InventoryValidationCode> errors)
    {
        Item = item;
        Errors = errors;
    }

    public InventoryItem? Item { get; }
    public IReadOnlyList<InventoryValidationCode> Errors { get; }
}

public enum InventoryValidationCode
{
    PartnerCodeRequired,
    SkuRequired,
    LocationCodeRequired,
    NegativeAvailableQuantity,
    NegativeUnitPrice,
    InvalidCurrencyCode,
    IncompletePriceCurrencyPair,
    DuplicateInventoryKey
}
