namespace AEIH.Core.Inventory;

public sealed record InventoryItemInput(
    string? PartnerCode,
    string? Sku,
    string? LocationCode,
    int AvailableQuantity,
    string? Description,
    decimal? UnitPrice,
    string? CurrencyCode,
    DateTimeOffset? SourceUpdatedAt);
