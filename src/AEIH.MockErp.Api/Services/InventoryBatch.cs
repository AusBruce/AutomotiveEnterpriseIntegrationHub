namespace AEIH.MockErp.Api.Services;

public sealed record InventoryBatch(Guid DeliveryId, Guid SyncId, Guid CorrelationId, string PayloadHash,
    string PartnerCode, DateTimeOffset ObservedAtUtc, IReadOnlyList<InventoryInput> Items);

public sealed record InventoryInput(string Sku, string WarehouseCode, int AvailableQuantity,
    string? Description, decimal? UnitPrice, string? CurrencyCode, DateTimeOffset? SourceUpdatedAtUtc);
