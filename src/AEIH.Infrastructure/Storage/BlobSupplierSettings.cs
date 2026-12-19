using System.Text.Json;
using AEIH.Core.Integration;
using AEIH.Core.Operations;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Blobs.Specialized;

namespace AEIH.Infrastructure.Storage;

public sealed record SupplierSetting(string PartnerCode, bool Enabled, string Version, DateTime? UpdatedAtUtc);

public sealed class BlobSupplierSettings(BlobServiceClient client, IReadOnlyDictionary<string, bool> allowed, TimeProvider clock)
{
    private sealed record Stored(string PartnerCode, bool Enabled, Guid? ActorId, DateTime? UpdatedAtUtc);
    private readonly BlobContainerClient _container = client.GetBlobContainerClient("operations-settings");
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false
    };

    public async Task InitializeAsync(CancellationToken token)
    {
        await _container.CreateIfNotExistsAsync(PublicAccessType.None, cancellationToken: token);
        if ((await _container.GetAccessPolicyAsync(cancellationToken: token)).Value.BlobPublicAccess != PublicAccessType.None)
            throw new IntegrationStorageException("Supplier settings must be private.");
        foreach (var (partner, enabled) in allowed)
        {
            var initial = new Stored(partner, enabled, null, null);
            await InventoryBlobData.TryCreateAsync(Blob(partner), BinaryData.FromObjectAsJson(initial, Json),
                "application/json", null, token);
            await ReadAsync(partner, token);
        }
    }

    private BlobClient Blob(string partner) => allowed.ContainsKey(partner)
        ? _container.GetBlobClient(partner + ".json") : throw OperationFault.Missing();

    public async Task<SupplierSetting> ReadAsync(string partner, CancellationToken token)
    {
        var data = await InventoryBlobData.ReadAsync(Blob(partner), token);
        try
        {
            var value = data?.Content.ToObjectFromJson<Stored>(Json);
            if (value == null || value.PartnerCode != partner || value.ActorId == Guid.Empty ||
                (value.ActorId == null) != (value.UpdatedAtUtc == null) || value.UpdatedAtUtc is { Kind: not DateTimeKind.Utc })
                throw new IntegrationStorageException("Missing or invalid supplier setting.");
            return new(partner, value.Enabled && allowed[partner], data!.Details.ETag.ToString(), value.UpdatedAtUtc);
        }
        catch (JsonException e) { throw new IntegrationStorageException("Invalid supplier setting.", e); }
    }

    public Task<SupplierSetting> UpdateAsync(string partner, bool enabled, string version, Guid actor, CancellationToken token) =>
        UnderLeaseAsync(partner, async (lease, ct) =>
        {
            var setting = await ReadAsync(partner, ct);
            if (version != setting.Version) throw new OperationFault(412, "version_mismatch");
            if (enabled && !allowed[partner]) throw new OperationFault(409, "supplier_locked");
            if (enabled == setting.Enabled) return setting;
            var next = new Stored(partner, enabled, actor, clock.GetUtcNow().UtcDateTime);
            var options = new BlobUploadOptions
            {
                Conditions = new() { IfMatch = new ETag(version), LeaseId = lease },
                HttpHeaders = new() { ContentType = "application/json" }
            };
            var saved = await Blob(partner).UploadAsync(BinaryData.FromObjectAsJson(next, Json), options, ct);
            return new SupplierSetting(partner, enabled, saved.Value.ETag.ToString(), next.UpdatedAtUtc);
        }, token);

    // Hold only while comparing/updating the setting or creating a new run manifest.
    // A short acquisition deadline leaves headroom before the server's fixed lease expires.
    internal async Task<T> UnderLeaseAsync<T>(string partner, Func<string, CancellationToken, Task<T>> work,
        CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(8));
        var lease = Blob(partner).GetBlobLeaseClient(Guid.NewGuid().ToString("D"));
        try
        {
            while (true)
            {
                try
                {
                    await lease.AcquireAsync(TimeSpan.FromSeconds(60), cancellationToken: deadline.Token);
                    break;
                }
                catch (RequestFailedException e) when (e.ErrorCode == "LeaseAlreadyPresent")
                {
                    await Task.Delay(40, deadline.Token);
                }
            }
            try { return await work(lease.LeaseId, deadline.Token); }
            finally
            {
                using var release = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await lease.ReleaseAsync(cancellationToken: release.Token);
            }
        }
        catch (Exception e) when (InventoryBlobData.IsStorageFailure(e, token))
        {
            throw new IntegrationStorageException("Supplier admission unavailable.", e);
        }
    }
}
