namespace AEIH.Core.Integration;

public interface IErpDestination
{
    IFrozenErpBatch Prepare(VerifiedInventorySnapshot snapshot, Guid deliveryId);
    Task<ErpResult> SubmitAsync(IFrozenErpBatch batch, CancellationToken cancellationToken);
    Task<ErpResult> LookupAsync(IFrozenErpBatch batch, CancellationToken cancellationToken);
}

public interface IFrozenErpBatch
{
    Guid DeliveryId { get; }
    Guid SyncId { get; }
    Guid CorrelationId { get; }
    string PartnerCode { get; }
    int Accepted { get; }
    string PayloadHash { get; }
    byte[] CopyBody();
}

public enum ErpOutcome { Confirmed, PermanentRefusal, TransientRefusal, ConfirmationUnknown }

public sealed record ErpReceipt(Guid DeliveryId, Guid SyncId, Guid CorrelationId, string PartnerCode,
    string PayloadHash, string Status, int Received, int Inserted, int Updated, int Unchanged, int Stale,
    DateTimeOffset CompletedAtUtc)
{
    public bool Matches(IFrozenErpBatch batch) =>
        DeliveryId == batch.DeliveryId && SyncId == batch.SyncId && CorrelationId == batch.CorrelationId &&
        PartnerCode == batch.PartnerCode && PayloadHash == batch.PayloadHash && Status == "completed" &&
        Received == batch.Accepted && Inserted >= 0 && Updated >= 0 && Unchanged >= 0 && Stale >= 0 &&
        (long)Inserted + Updated + Unchanged + Stale == Received && CompletedAtUtc.Offset == TimeSpan.Zero;
}

public sealed record ErpResult(ErpOutcome Outcome, string Code, int? StatusCode = null,
    int? RetryAfterSeconds = null, ErpReceipt? Receipt = null);

public sealed class ErpMappingException() : Exception("The verified snapshot cannot be mapped to an ERP batch.");
