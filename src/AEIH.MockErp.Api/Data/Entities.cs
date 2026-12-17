namespace AEIH.MockErp.Api.Data;

public sealed class Supplier
{
    public required string PartnerCode { get; set; }
    public required string DisplayName { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
}

public sealed class SupplierInventory
{
    public long InventoryId { get; set; }
    public required string PartnerCode { get; set; }
    public required string Sku { get; set; }
    public required string WarehouseCode { get; set; }
    public int AvailableQuantity { get; set; }
    public string? Description { get; set; }
    public decimal? UnitPrice { get; set; }
    public string? CurrencyCode { get; set; }
    public DateTimeOffset? SourceUpdatedAtUtc { get; set; }
    public DateTimeOffset ObservedAtUtc { get; set; }
    public Guid LastSyncId { get; set; }
    public Guid LastDeliveryId { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

public sealed class DeliveryReceipt
{
    public Guid DeliveryId { get; set; }
    public required string PartnerCode { get; set; }
    public Guid SyncId { get; set; }
    public Guid CorrelationId { get; set; }
    public required string PayloadHash { get; set; }
    public required string Status { get; set; }
    public int Received { get; set; }
    public int Inserted { get; set; }
    public int Updated { get; set; }
    public int Unchanged { get; set; }
    public int Stale { get; set; }
    public DateTimeOffset CompletedAtUtc { get; set; }
}
