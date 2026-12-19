using System.Diagnostics;
using System.Text.Json;
using AEIH.Core.Integration;
using AEIH.Core.Operations;
using AEIH.Infrastructure.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace AEIH.Azurite.Tests;

public partial class InventoryBlobIntegrationTests
{
    [Fact]
    public async Task TC05_TC09_UntrustedDeliveryCodeCannotReachAnOperator()
    {
        var client = Client();
        using var provider = await OpenStorageAsync(new StubHandler(Feed), client);
        var run = await CommitAsync(provider);
        var reader = provider.GetRequiredService<IVerifiedSnapshotReader>();
        await new DeliveryProcessor(reader, Store(client), new Spy { Status = 503 }, TimeProvider.System)
            .ProcessAsync(run.Identity, default);
        var blob = RecordBlob(client, run.Identity.SyncId);
        var json = System.Text.Json.Nodes.JsonNode.Parse((await blob.DownloadContentAsync()).Value.Content.ToString())!;
        json["code"] = "sensitive-upstream-content";
        await blob.UploadAsync(BinaryData.FromString(json.ToJsonString()), true);
        var error = await Assert.ThrowsAsync<OperationFault>(() => new BlobOperationHistory(client)
            .ReadAsync(["oem-a"], default));
        Assert.Equal("invalid_evidence", error.Code);
    }

    [Fact]
    public async Task TC02_RaceNewKeyAgainstDisableAndPreserveAdmittedReplay()
    {
        var client = Client();
        var settings = new BlobSupplierSettings(client, new Dictionary<string, bool>
            { ["oem-a"] = true, ["oem-b"] = false }, TimeProvider.System);
        await settings.InitializeAsync(default);
        var handler = new StubHandler(Feed);
        using var provider = await OpenStorageAsync(handler, client, settings);
        var actor = Guid.NewGuid();
        var locked = await settings.ReadAsync("oem-b", default);
        var denied = await Assert.ThrowsAsync<OperationFault>(() =>
            settings.UpdateAsync("oem-b", true, locked.Version, actor, default));
        Assert.Equal("supplier_locked", denied.Code);
        var setting = await settings.ReadAsync("oem-a", default);
        var key = NewRequest();
        var admitted = await Sync(provider, key);
        var raceKey = NewRequest();
        var disable = settings.UpdateAsync("oem-a", false, setting.Version, actor, default);
        var race = Sync(provider, raceKey);
        await Task.WhenAll(disable, race);
        var outcome = await race;
        Assert.True(outcome.StatusCode is 404 or 200);
        var claim = client.GetBlobContainerClient("integration-runs").GetBlobClient($"oem-a/{Hash(raceKey.IdempotencyKey)}.json");
        Assert.Equal(outcome.StatusCode == 200, (await claim.ExistsAsync()).Value);
        Assert.Equal(admitted, await Sync(provider, key));
        Assert.Equal(404, (await Sync(provider, NewRequest())).StatusCode);
        Assert.Equal(outcome.StatusCode == 200 ? 2 : 1, handler.Requests);
    }

    [Fact]
    public async Task TC04_TC05_EnforcesScanLimitBeforeReturningTotals()
    {
        var reads = 0;
        var client = Client(new Faults { Before = _ => Interlocked.Increment(ref reads) });
        using var provider = await OpenStorageAsync(new StubHandler(Feed), client);
        var container = client.GetBlobContainerClient("integration-runs");
        var history = new BlobOperationHistory(client);
        var bytes = 0;
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        for (var i = 1; i <= 251; i++)
        {
            var identity = NewIdentity(NewRequest(), provider);
            var manifest = BinaryData.FromObjectAsJson(new IntegrationRun(identity, []), json);
            bytes += manifest.ToMemory().Length;
            await container.GetBlobClient($"oem-a/{identity.IdempotencyKeyHash}.json").UploadAsync(manifest);
            if (i is not (25 or 250 or 251)) continue;
            reads = 0;
            var watch = Stopwatch.StartNew();
            if (i < 251) Assert.Equal(i, (await history.ReadAsync(["oem-a"], default)).Count);
            else
            {
                var error = await Assert.ThrowsAsync<OperationFault>(() => history.ReadAsync(["oem-a"], default));
                Assert.Equal("query_limit_exceeded", error.Code);
            }
            output.WriteLine($"009I scan {i} manifests, {bytes} stored bytes, {reads} calls, {watch.ElapsedMilliseconds} ms");
        }
    }

    [Fact]
    public async Task TC05_TC06_AuthorisedPrefixesOnlyAndCorruptEvidenceFailsClosed()
    {
        var client = Client();
        using var provider = await OpenStorageAsync(new StubHandler(Feed), client);
        var run = await CommitAsync(provider);
        var container = client.GetBlobContainerClient("integration-runs");
        await container.GetBlobClient("oem-b/bad.json").UploadAsync(BinaryData.FromString("{"));
        var history = new BlobOperationHistory(client);
        var evidence = Assert.Single(await history.ReadAsync(["oem-a"], default));
        Assert.Equal(run.Identity, evidence.Run.Identity);
        Assert.Equal("not_recorded", evidence.DeliveryState);
        var error = await Assert.ThrowsAsync<OperationFault>(() => history.ReadAsync(["oem-b"], default));
        Assert.Equal("invalid_evidence", error.Code);
        var raw = client.GetBlobContainerClient("raw-payloads").GetBlobClient(
            $"oem-a/{run.Identity.SyncId:N}/{run.Archive!.AttemptId:N}.json");
        await raw.UploadAsync(BinaryData.FromString("changed"), true);
        Assert.Equal(502, (await Assert.ThrowsAsync<OperationFault>(() => history.RawAsync(run, default))).Status);
        await raw.UploadAsync(new BinaryData(new byte[5 * 1024 * 1024 + 1]), true);
        Assert.Equal(422, (await Assert.ThrowsAsync<OperationFault>(() => history.RawAsync(run, default))).Status);
        await raw.DeleteAsync();
        Assert.Equal(502, (await Assert.ThrowsAsync<OperationFault>(() => history.InspectAsync(run, default))).Status);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => history.ReadAsync(["oem-a"], new CancellationToken(true)));
    }
}
