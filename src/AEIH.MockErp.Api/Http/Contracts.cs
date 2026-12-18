using System.Text.Json;
using AEIH.MockErp.Api.Data;

namespace AEIH.MockErp.Api.Http;

// Keep numeric tokens until validation so JSON conversion cannot silently round a price.
internal sealed record BatchRequest(JsonElement SchemaVersion, string? DeliveryId, string? SyncId,
    string? PartnerCode, string? ObservedAtUtc, BatchItem?[]? Items);

internal sealed record BatchItem(string? Sku, string? WarehouseCode, JsonElement AvailableQuantity,
    string? Description, JsonElement UnitPrice, string? CurrencyCode, string? SourceUpdatedAtUtc);

internal sealed record SupplierDto(string PartnerCode, string DisplayName);

internal sealed record InventoryDto(long InventoryId, string PartnerCode, string Sku, string WarehouseCode,
    int AvailableQuantity, string? Description, decimal? UnitPrice, string? CurrencyCode,
    DateTime? SourceUpdatedAtUtc, DateTime ObservedAtUtc, DateTime UpdatedAtUtc)
{
    public string? UnitPriceText => UnitPrice is { } price ? WirePrice.Display(price) : null;
}

internal sealed record Page<T>(IReadOnlyList<T> Items, [property: System.Text.Json.Serialization.JsonPropertyName("page")] int PageNumber, int PageSize, long TotalCount)
{
    public long TotalPages => (TotalCount + PageSize - 1) / PageSize;
}

internal sealed record ReceiptDto(Guid DeliveryId, Guid SyncId, string PartnerCode, Guid CorrelationId,
    string PayloadHash, string Status, int Received, int Inserted, int Updated, int Unchanged, int Stale,
    DateTime CompletedAtUtc)
{
    public static ReceiptDto From(DeliveryReceipt r) => new(r.DeliveryId, r.SyncId, r.PartnerCode,
        r.CorrelationId, r.PayloadHash, r.Status, r.Received, r.Inserted, r.Updated, r.Unchanged,
        r.Stale, r.CompletedAtUtc.UtcDateTime);
}
