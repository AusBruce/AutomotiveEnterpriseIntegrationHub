namespace AEIH.Core.Inventory;

public sealed record InventoryItem
{
    internal InventoryItem(
        InventoryKey key,
        int availableQuantity,
        string? description,
        decimal? unitPrice,
        string? currencyCode,
        DateTimeOffset? sourceUpdatedAtUtc)
    {
        Key = key;
        AvailableQuantity = availableQuantity;
        Description = description;
        UnitPrice = unitPrice;
        CurrencyCode = currencyCode;
        SourceUpdatedAtUtc = sourceUpdatedAtUtc;
    }

    public InventoryKey Key { get; }
    public string PartnerCode => Key.PartnerCode;
    public string Sku => Key.Sku;
    public string LocationCode => Key.LocationCode;
    public int AvailableQuantity { get; }
    public string? Description { get; }
    public decimal? UnitPrice { get; }
    public string? CurrencyCode { get; }
    public DateTimeOffset? SourceUpdatedAtUtc { get; }
}
