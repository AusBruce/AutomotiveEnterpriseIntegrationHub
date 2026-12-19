using System.Text.Json;
using AEIH.Core.Integration;
using AEIH.Core.Operations;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

namespace AEIH.Infrastructure.Storage;

// Query only authorised prefixes. Discovery intentionally omits failed and unfinished runs.
public sealed class BlobOperationHistory(BlobServiceClient service) : IOperationHistory
{
    private const int MiB = 1024 * 1024;
    private sealed class Changed : Exception;
    private sealed class Budget
    {
        public long Remaining = 32 * MiB;
    }

    public async Task<DeliveryRecord> ReloadAsync(DeliveryRecord expected, CancellationToken token)
    {
        var id = expected.Identity;
        var blob = service.GetBlobContainerClient("integration-deliveries")
            .GetBlobClient($"mock-erp/{id.PartnerCode}/{id.SyncId:D}.json");
        try
        {
            var options = new BlobDownloadOptions { Range = new HttpRange(0, MiB + 1) };
            var result = (await blob.DownloadContentAsync(options, token)).Value;
            if (result.Content.ToMemory().Length > MiB) throw new OperationFault(503, "query_limit_exceeded");
            var latest = BlobDeliveryStore.Verify(result, expected with { State = DeliveryState.Pending });
            if (latest.DeliveryId != expected.DeliveryId || latest.Body != expected.Body)
                throw OperationFault.Corrupt();
            ValidateDelivery(latest);
            return latest;
        }
        catch (Exception e) when (e is JsonException or IntegrationStorageException)
        {
            throw OperationFault.Corrupt();
        }
    }

    public async Task<IReadOnlyList<RunEvidence>> ReadAsync(IReadOnlyList<string> partners, CancellationToken token)
    {
        var budget = new Budget();
        for (var retry = 0; ; retry++)
        {
            try
            {
                return await ReadOnceAsync(partners, budget, token);
            }
            catch (Changed)
            {
                if (retry != 0) throw new OperationFault(503, "storage_unavailable");
            }
            catch (RequestFailedException error) when (error.Status == 412 || error.ErrorCode == "BlobNotFound")
            {
                if (retry != 0) throw new OperationFault(503, "storage_unavailable");
            }
            catch (Exception error) when (error is InvalidSnapshotException or JsonException or IntegrationStorageException)
            {
                throw OperationFault.Corrupt();
            }
        }
    }

    private async Task<IReadOnlyList<RunEvidence>> ReadOnceAsync(IReadOnlyList<string> partners, Budget budget,
        CancellationToken token)
    {
        var runs = new Dictionary<(string, Guid), IntegrationRun>();
        var records = new Dictionary<(string, Guid), DeliveryRecord>();
        var ids = new HashSet<Guid>();
        foreach (var partner in partners)
        {
            if (partner is not ("oem-a" or "oem-b")) throw new OperationFault(403, "forbidden");
            var manifests = await PrefixAsync("integration-runs", partner + "/", budget, runs.Count, token);
            foreach (var (name, blob) in manifests)
            {
                var run = SnapshotVerifier.Decode<IntegrationRun>(blob.Content);
                ValidateRun(run, partner, name);
                if (!runs.TryAdd((partner, run.Identity.SyncId), run)) throw OperationFault.Corrupt();
            }
            var deliveries = await PrefixAsync("integration-deliveries", $"mock-erp/{partner}/", budget, records.Count, token);
            foreach (var (name, blob) in deliveries)
            {
                if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(name), "D", out var sync) ||
                    name != $"mock-erp/{partner}/{sync:D}.json") throw OperationFault.Corrupt();
                if (!runs.TryGetValue((partner, sync), out var run) || run.Result == null) throw new Changed();
                if (run.Snapshot == null) throw OperationFault.Corrupt();
                var candidate = DeliveryRecord.Create(new(run.Identity, run.Archive!, run.Snapshot, []));
                var record = BlobDeliveryStore.Verify(blob, candidate);
                ValidateDelivery(record);
                if (!ids.Add(record.DeliveryId) || !records.TryAdd((partner, sync), record)) throw OperationFault.Corrupt();
            }
        }
        return runs.Select(pair => new RunEvidence(pair.Value, records.GetValueOrDefault(pair.Key))).ToArray();
    }

    private async Task<Dictionary<string, BlobDownloadResult>> PrefixAsync(string containerName, string prefix,
        Budget budget, int previous, CancellationToken token)
    {
        var container = service.GetBlobContainerClient(containerName);
        var result = new Dictionary<string, BlobDownloadResult>();
        try
        {
            var pages = container.GetBlobsAsync(new GetBlobsOptions { Prefix = prefix }, token).AsPages(pageSizeHint: 25);
            await foreach (var page in pages)
            {
                if (previous + result.Count + page.Values.Count > 250 ||
                    page.Values.Count == 0 && !string.IsNullOrEmpty(page.ContinuationToken))
                    throw new OperationFault(503, "query_limit_exceeded");
                foreach (var item in page.Values)
                {
                    if (item.Properties.ContentLength is not long length || length < 0 || (budget.Remaining -= length) < 0)
                        throw new OperationFault(503, "query_limit_exceeded");
                }
                foreach (var chunk in page.Values.Chunk(4))
                {
                    var reads = chunk.Select(async item =>
                    {
                        var options = new BlobDownloadOptions { Conditions = new() { IfMatch = item.Properties.ETag } };
                        var data = await container.GetBlobClient(item.Name).DownloadContentAsync(options, token);
                        return (item.Name, data.Value);
                    });
                    foreach (var (name, data) in await Task.WhenAll(reads))
                        if (!result.TryAdd(name, data)) throw new Changed();
                }
            }
        }
        catch (RequestFailedException error) when (containerName == "integration-deliveries" &&
            error.ErrorCode == "ContainerNotFound" && result.Count == 0)
        {
            // The delivery container is created lazily by the first enrolled run.
        }
        return result;
    }

    private static void ValidateRun(IntegrationRun run, string partner, string name)
    {
        if (run.Identity is not { } id || id.PartnerCode != partner ||
            name != $"{partner}/{id.IdempotencyKeyHash}.json" || run.Attempts == null ||
            run.Attempts.Contains(Guid.Empty) || run.Attempts.Distinct().Count() != run.Attempts.Count)
            throw OperationFault.Corrupt();
        SnapshotVerifier.CheckIdentity(id);
        if (run.Result?.StatusCode == 200)
        {
            SnapshotVerifier.CheckManifest(run, id);
            return;
        }
        if (run.Snapshot != null || run.Archive is { } raw && (!run.Attempts.Contains(raw.AttemptId) ||
            raw.Sha256 is not { Length: 64 } || raw.ObservedAtUtc.Offset != TimeSpan.Zero))
            throw OperationFault.Corrupt();
        if (run.Result == null)
        {
            if (run.Rejections != null) throw OperationFault.Corrupt();
            return;
        }
        var result = run.Result;
        if (result.CorrelationId != id.CorrelationId || result.SyncId != id.SyncId || result.PartnerCode != partner ||
            (result.StatusCode, result.Code) is not ((502, "invalid_upstream_payload" or "upstream_throttled" or "upstream_error")
                or (504, "upstream_timeout")) || (result.Counts == null) != (run.Rejections == null) ||
            result.Counts is { } c &&
            (c.Received is <= 0 or > 10000 || c.Received != c.Rejected || c.Accepted != 0 || c.Filtered != 0 ||
             run.Rejections?.Count != c.Rejected))
            throw OperationFault.Corrupt();
        if (run.Rejections is { } rejected &&
            (run.Archive == null || rejected.Any(r => r == null || r.Index < 0 || r.Index >= rejected.Count ||
                r.WireErrors == null || r.ValidationErrors == null ||
                r.WireErrors.Any(e => e == null || string.IsNullOrWhiteSpace(e.Field) || !Enum.IsDefined(e.Code)) ||
                r.ValidationErrors.Any(e => !Enum.IsDefined(e))) ||
             rejected.Select(r => r.Index).Distinct().Count() != rejected.Count))
            throw OperationFault.Corrupt();
    }

    private static void ValidateDelivery(DeliveryRecord record)
    {
        // Only classifications produced by the local processor and adapter can cross the API.
        if (record.Code is not (null or "completed" or "invalid_confirmation" or "receipt_mismatch" or
            "interrupted_attempt" or "invalid_mapping" or "invalid_frozen_body" or "timeout" or "cancelled" or
            "transport_failure" or "unconfirmed_response" or "receipt_absent" or "lookup_unavailable" or
            "invalid_request" or "unauthorized" or "forbidden" or "supplier_not_found" or "write_refused" or
            "idempotency_conflict" or "inventory_version_conflict" or "payload_too_large" or
            "unsupported_media_type" or "validation_failed" or "rate_limited"))
            throw OperationFault.Corrupt();
        if (record.Body is { } frozen && (frozen.Reference != $"bodies/{record.DeliveryId:D}.json" ||
            frozen.Sha256 is not { Length: 64 } || !frozen.Sha256.All(char.IsAsciiHexDigitLower)))
            throw OperationFault.Corrupt();
        var count = record.Snapshot.Counts.Accepted;
        if ((record.State == DeliveryState.NoItems) != (count == 0) ||
            record.Grants?.Any(g => g?.Request == null || g.Request.DeliveryId != record.DeliveryId ||
                g.Request.ActorId == Guid.Empty || g.Request.ActionId == Guid.Empty ||
                g.Request.ExpectedAttempt < 1 || g.Request.ExpectedAttempt >= record.Attempt ||
                g.GrantedAtUtc == default || g.GrantedAtUtc.Offset != TimeSpan.Zero) == true ||
            record.Grants?.Select(g => g.Request.ActionId).Distinct().Count() != record.Grants?.Count)
            throw OperationFault.Corrupt();
        if (record.State != DeliveryState.Delivered)
        {
            if (record.Receipt != null) throw OperationFault.Corrupt();
            return;
        }
        var id = record.Identity;
        if (record.Receipt is not { Status: "completed" } receipt || record.Body is not { } body ||
            receipt.PayloadHash != body.Sha256 || record.Quarantined || record.StatusCode != 200 ||
            receipt.SyncId != id.SyncId || receipt.PartnerCode != id.PartnerCode || receipt.CorrelationId != id.CorrelationId ||
            receipt.DeliveryId != record.DeliveryId || receipt.CompletedAtUtc == default ||
            receipt.CompletedAtUtc.Offset != TimeSpan.Zero || receipt.Received != count || receipt.Inserted < 0 ||
            receipt.Updated < 0 || receipt.Unchanged < 0 || receipt.Stale < 0 ||
            (long)receipt.Inserted + receipt.Updated + receipt.Unchanged + receipt.Stale != count)
            throw OperationFault.Corrupt();
    }

    private async Task<BlobDownloadResult> ArtifactAsync(string container, IntegrationRunIdentity id, Guid attempt,
        int limit, CancellationToken token)
    {
        var blob = service.GetBlobContainerClient(container)
            .GetBlobClient($"{id.PartnerCode}/{id.SyncId:N}/{attempt:N}.json");
        try
        {
            var info = (await blob.GetPropertiesAsync(cancellationToken: token)).Value;
            if (info.ContentLength > limit) throw OperationFault.TooLarge();
            var options = new BlobDownloadOptions { Conditions = new() { IfMatch = info.ETag } };
            return (await blob.DownloadContentAsync(options, token)).Value;
        }
        catch (RequestFailedException e) when (e.Status is 404 or 412)
        {
            throw OperationFault.Corrupt();
        }
    }

    public async Task<ReadOnlyMemory<byte>> RawAsync(IntegrationRun run, CancellationToken token)
    {
        if (run.Archive is not { } raw) throw OperationFault.Missing();
        var blob = await ArtifactAsync("raw-payloads", run.Identity, raw.AttemptId, 5 * MiB, token);
        try
        {
            if (InventoryBlobStorage.VerifyArchive(blob, run.Identity, raw.AttemptId).Reference != raw)
                throw OperationFault.Corrupt();
            return blob.Content.ToMemory();
        }
        catch (IntegrationStorageException) { throw OperationFault.Corrupt(); }
    }

    public async Task<Inspection> InspectAsync(IntegrationRun run, CancellationToken token)
    {
        if (run.Snapshot is not { } snapshot) throw OperationFault.Missing();
        await RawAsync(run, token);
        var blob = await ArtifactAsync("canonical-snapshots", run.Identity, snapshot.AttemptId, 32 * MiB, token);
        try
        {
            var verified = InventoryBlobStorage.VerifyArtifact(blob, run.Identity, snapshot.AttemptId);
            if (verified.Checksum != snapshot.Sha256 || verified.ObservedAt != snapshot.ObservedAtUtc ||
                !blob.Details.Metadata.TryGetValue("raw_sha256", out var link) || link != snapshot.RawSha256)
                throw OperationFault.Corrupt();
            return SnapshotVerifier.Inspect(run, run.Identity, blob.Content, token);
        }
        catch (Exception e) when (e is IntegrationStorageException or InvalidSnapshotException)
        {
            throw OperationFault.Corrupt();
        }
    }
}
