namespace AEIH.Core.Inventory;

public interface IOemInventoryAdapter
{
    string PartnerCode { get; }
    string ContractRevision { get; }
    string RulesRevision { get; }

    /// <summary>Fetches the complete response body without parsing it so it can be archived first.</summary>
    Task<OemInventoryPayload> FetchAsync(CancellationToken cancellationToken);

    /// <summary>Maps a fetched or archived payload using its original observation time.</summary>
    OemInventorySnapshot Transform(OemInventoryPayload payload, CancellationToken cancellationToken);
}

public interface IOemInventoryAdapterResolver
{
    IOemInventoryAdapter Resolve(string partnerCode);
}
