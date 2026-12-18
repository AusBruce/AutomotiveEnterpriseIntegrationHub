using System.Text.Json;
using System.Text.Json.Nodes;
using AEIH.Core.Integration;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.Extensions.DependencyInjection;

namespace AEIH.Azurite.Tests;

public partial class InventoryBlobIntegrationTests
{
    private static async Task<IntegrationRun> DownloadRunAsync(BlobClient manifest) =>
        (await manifest.DownloadContentAsync()).Value.Content.ToObjectFromJson<IntegrationRun>(JsonSerializerOptions.Web)!;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReadsOnlyCommittedAcceptedItemsWithoutMutationsOrFetches(bool empty)
    {
        var handler = new StubHandler(empty ? """{"manufacturer":"OEM-A","inventory":[]}""" : Feed);
        using var provider = await OpenStorageAsync(handler);
        var request = NewRequest();
        var result = await Sync(provider, request);
        var blobs = provider.GetRequiredService<BlobServiceClient>();
        var manifest = await GetManifestAsync(blobs, request);
        var run = await DownloadRunAsync(manifest);
        var raw = await GetArtifactAsync(blobs, "raw-payloads", result.SyncId!.Value);
        var canonical = await GetArtifactAsync(blobs, "canonical-snapshots", result.SyncId.Value);
        var files = new[] { manifest, raw, canonical };
        async Task<string[]> Tags() => await Task.WhenAll(files.Select(async b => (await b.GetPropertiesAsync()).Value.ETag.ToString()));
        var before = await Tags();
        var reader = provider.GetRequiredService<IVerifiedSnapshotReader>();

        var snapshot = await reader.ReadAsync(run.Identity, default);

        Assert.Equal(before, await Tags());
        Assert.Equal(1, handler.Requests);
        Assert.Equal(result.Counts, snapshot.Snapshot.Counts);
        Assert.Equal(run.Archive!.ObservedAtUtc, snapshot.Snapshot.ObservedAtUtc);
        if (empty) Assert.Empty(snapshot.Items);
        else Assert.Equal("KEEP", Assert.Single(snapshot.Items).Sku);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            reader.ReadAsync(run.Identity, new CancellationToken(true)));
    }

    [Theory]
    [InlineData("missingManifest")]
    [InlineData("missingRaw")]
    [InlineData("missingCanonical")]
    [InlineData("manifest")]
    [InlineData("provisional")]
    [InlineData("rawType")]
    [InlineData("rawBytes")]
    [InlineData("snapshotBytes")]
    [InlineData("rawHash")]
    [InlineData("canonicalHash")]
    [InlineData("rawLink")]
    [InlineData("revision")]
    [InlineData("time")]
    [InlineData("attempt")]
    [InlineData("partner")]
    [InlineData("sync")]
    [InlineData("schema")]
    [InlineData("counts")]
    [InlineData("row")]
    [InlineData("rejection")]
    public async Task BlocksUnverifiedEvidence(string fault)
    {
        var handler = new StubHandler(Feed);
        using var provider = await OpenStorageAsync(handler);
        var request = NewRequest();
        var result = await Sync(provider, request);
        var blobs = provider.GetRequiredService<BlobServiceClient>();
        var manifest = await GetManifestAsync(blobs, request);
        var run = await DownloadRunAsync(manifest);
        var raw = await GetArtifactAsync(blobs, "raw-payloads", result.SyncId!.Value);
        var canonical = await GetArtifactAsync(blobs, "canonical-snapshots", result.SyncId.Value);
        var stored = (await canonical.DownloadContentAsync()).Value;
        var metadata = stored.Details.Metadata;
        Task SaveRun(IntegrationRun changed) =>
            manifest.UploadAsync(BinaryData.FromObjectAsJson(changed, JsonSerializerOptions.Web), overwrite: true);
        switch (fault)
        {
            case "missingManifest": await manifest.DeleteAsync(); break;
            case "missingRaw": await raw.DeleteAsync(); break;
            case "missingCanonical": await canonical.DeleteAsync(); break;
            case "manifest": await manifest.UploadAsync(BinaryData.FromString("{"), true); break;
            case "provisional": await SaveRun(run with { Result = null }); break;
            case "rawType":
                var headers = (await raw.GetPropertiesAsync()).Value.Metadata;
                headers["source_content_type"] = "invalid!";
                await raw.SetMetadataAsync(headers);
                break;
            case "rawBytes": await raw.UploadAsync(BinaryData.FromString("changed"),
                new BlobUploadOptions { Metadata = (await raw.GetPropertiesAsync()).Value.Metadata }); break;
            case "snapshotBytes": await canonical.UploadAsync(BinaryData.FromString(stored.Content + " "),
                new BlobUploadOptions { Metadata = metadata }); break;
            case "rawHash": await SaveRun(run with { Archive = run.Archive! with { Sha256 = Hash("wrong") },
                Snapshot = run.Snapshot! with { RawSha256 = Hash("wrong") } }); break;
            case "canonicalHash": await SaveRun(run with { Snapshot = run.Snapshot! with { Sha256 = Hash("wrong") } }); break;
            case "schema": case "counts": case "row": case "rejection":
                var doc = JsonNode.Parse(stored.Content.ToString())!;
                if (fault == "schema") doc["schemaVersion"] = 2;
                if (fault == "counts") doc["counts"]!["accepted"] = 2;
                if (fault == "row") doc["items"]![0]!["availableQuantity"] = -1;
                if (fault == "rejection") doc["rejections"]![0]!["index"] = 99;
                var body = doc.ToJsonString();
                metadata["sha256"] = Hash(body);
                await canonical.UploadAsync(BinaryData.FromString(body), new BlobUploadOptions { Metadata = metadata });
                await SaveRun(run with { Snapshot = run.Snapshot! with { Sha256 = Hash(body) } });
                break;
            default:
                var field = fault switch
                {
                    "revision" => "rules_revision", "time" => "observed_at_utc", "attempt" => "attempt_id",
                    "partner" => "partner_code", "sync" => "sync_id", _ => "raw_sha256"
                };
                metadata[field] = Hash("wrong");
                await canonical.SetMetadataAsync(metadata);
                break;
        }

        var reader = provider.GetRequiredService<IVerifiedSnapshotReader>();
        await Assert.ThrowsAsync<InvalidSnapshotException>(() => reader.ReadAsync(run.Identity, default));
        Assert.Equal(1, handler.Requests);
    }
}
