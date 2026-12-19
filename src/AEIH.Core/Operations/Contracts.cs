using AEIH.Core.Integration;

namespace AEIH.Core.Operations;

public sealed class OperationFault(int status, string code, int? retryAfter = null) : Exception(code)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
    public int? RetryAfter { get; } = retryAfter;
    public static OperationFault Invalid() => new(400, "invalid_request");
    public static OperationFault Missing() => new(404, "not_found");
    public static OperationFault Corrupt() => new(502, "invalid_evidence");
    public static OperationFault TooLarge() => new(422, "evidence_too_large");
}

public sealed record RunEvidence(IntegrationRun Run, DeliveryRecord? Delivery)
{
    public string IngestionStatus => Run.Result switch
    {
        null => "in_progress",
        { StatusCode: 200 } result => result.Code,
        _ => "failed"
    };
    public string DeliveryState => Delivery is null
        ? Run.Result?.StatusCode == 200 ? "not_recorded" : "not_applicable"
        : System.Text.Json.JsonNamingPolicy.SnakeCaseLower.ConvertName(Delivery.State.ToString());
}

public sealed record Inspection(VerifiedInventorySnapshot Snapshot, IReadOnlyList<InventoryRejection> Rejections);

public interface IOperationHistory
{
    Task<DeliveryRecord> ReloadAsync(DeliveryRecord expected, CancellationToken token);
    Task<IReadOnlyList<RunEvidence>> ReadAsync(IReadOnlyList<string> partners, CancellationToken token);
    Task<ReadOnlyMemory<byte>> RawAsync(IntegrationRun run, CancellationToken token);
    Task<Inspection> InspectAsync(IntegrationRun run, CancellationToken token);
}

public sealed record SupplierName(string PartnerCode, string DisplayName);
public sealed record Availability(long InventoryId, string PartnerCode, string Sku, string WarehouseCode,
    int AvailableQuantity, string? Description, decimal? UnitPrice, string? UnitPriceText, string? CurrencyCode,
    DateTime? SourceUpdatedAtUtc, DateTime ObservedAtUtc, DateTime UpdatedAtUtc);
public sealed record InventoryFilter(int Page, int PageSize, string Sort, bool Descending,
    string? Search, string? WarehouseCode, int? MinQuantity, int? MaxQuantity);
public sealed record AvailabilityPage(Availability[] Items, int Page, int PageSize, long TotalCount, long TotalPages);

public interface IErpQueries
{
    Task<SupplierName?> SupplierAsync(string partner, string? search, Guid correlation, CancellationToken token);
    Task<AvailabilityPage> InventoryAsync(IReadOnlyList<string> partners, InventoryFilter filter,
        Guid correlation, CancellationToken token);
}
