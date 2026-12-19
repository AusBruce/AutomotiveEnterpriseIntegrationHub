using System.Text.Json.Nodes;
using AEIH.Core.Integration;
using Azure.Storage.Blobs.Specialized;
using Microsoft.Extensions.DependencyInjection;

namespace AEIH.Azurite.Tests;

public partial class InventoryBlobIntegrationTests
{
    private sealed class RecoveryClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public async Task TC04_TC06_PermanentReplayRefusalSurvivesRestartWithoutFurtherCalls()
    {
        var client = Client();
        var handler = new StubHandler(Feed);
        using var provider = await OpenStorageAsync(handler, client);
        var run = await CommitAsync(provider);
        var blob = RecordBlob(client, run.Identity.SyncId);
        var clock = new RecoveryClock();
        var policy = new ErpRecoveryPolicy(clock, () => 0, (delay, token) =>
        {
            token.ThrowIfCancellationRequested();
            clock.Now += delay;
            return Task.CompletedTask;
        });
        var spy = new Spy
        {
            Status = 503,
            Lookup = (_, _) => Task.FromResult(new ErpResult(ErpOutcome.ConfirmationUnknown, "receipt_absent", 404))
        };
        DeliveryProcessor Restart() => new(provider.GetRequiredService<IVerifiedSnapshotReader>(),
            Store(Client(), clock), spy, clock, policy);
        await Restart().ProcessAsync(run.Identity, default);
        var initial = await RecordAsync(blob);
        Assert.Equal(DeliveryState.ConfirmationUnknown, initial.State);

        clock.Now = clock.Now.AddMinutes(2);
        spy.Status = 422;
        await Restart().ProcessAsync(run.Identity, default);
        var refused = await RecordAsync(blob);
        Assert.Equal(DeliveryState.ConfirmationUnknown, refused.State);
        Assert.True(refused.Quarantined);
        Assert.False(refused.AutoEnabled);
        Assert.Equal(422, refused.StatusCode);
        Assert.Equal("validation_failed", refused.Code);
        Assert.Equal(initial.Body, refused.Body);
        Assert.Equal(initial.DeliveryId, refused.DeliveryId);
        Assert.Equal(3, refused.Attempt);
        Assert.Equal(2, refused.PostAttempts);
        Assert.Null(refused.Receipt);

        clock.Now = clock.Now.AddHours(1);
        await Restart().ProcessAsync(run.Identity, default);
        Assert.Equal(refused, await RecordAsync(blob));
        Assert.Equal(1, spy.Lookups);
        Assert.Equal(2, spy.Posts);
        Assert.Equal(1, handler.Requests);
    }

    [Theory]
    [InlineData("tamper")]
    [InlineData("missing")]
    [InlineData("grant")]
    [InlineData("grant-damaged")]
    [InlineData("grant-missing")]
    [InlineData("lease")]
    public async Task TC06_TC07_TC08_TC09_RestartRechecksEvidenceAndFencesOperatorRecovery(string scenario)
    {
        var client = Client();
        var handler = new StubHandler(Feed);
        using var provider = await OpenStorageAsync(handler, client);
        var run = await CommitAsync(provider);
        var reader = provider.GetRequiredService<IVerifiedSnapshotReader>();
        var blob = RecordBlob(client, run.Identity.SyncId);
        var clock = new RecoveryClock();
        var spy = new Spy { Status = 503 };
        DeliveryProcessor Restart() => new(reader, Store(Client()), spy, clock);
        await Restart().ProcessAsync(run.Identity, default);
        var original = await RecordAsync(blob);
        var body = blob.GetParentBlobContainerClient().GetBlobClient(original.Body!.Reference);
        var tag = (await body.GetPropertiesAsync()).Value.ETag;
        clock.Now = clock.Now.AddMinutes(2);
        if (scenario is "tamper" or "missing")
        {
            if (scenario == "tamper") await body.UploadAsync(BinaryData.FromString("tampered"), true);
            else await body.DeleteAsync();
            await Restart().ProcessAsync(run.Identity, default);
            var failed = await RecordAsync(blob);
            Assert.Equal(DeliveryState.FailedPermanent, failed.State);
            Assert.Equal(original.Body, failed.Body);
            Assert.Equal(0, spy.Lookups);
            Assert.Equal(1, spy.Posts);
            return;
        }

        for (var cycle = 2; cycle <= 3; cycle++)
        {
            await Restart().ProcessAsync(run.Identity, default);
            var saved = await RecordAsync(blob);
            Assert.Equal(cycle, saved.AutomaticCycles);
            Assert.Equal(cycle, saved.Attempt);
            clock.Now = clock.Now.AddMinutes(2);
        }
        await Restart().ProcessAsync(run.Identity, default);
        Assert.Equal(2, spy.Lookups);
        Assert.False((await RecordAsync(blob)).AutoEnabled);

        var request = new RecoveryRequest(original.DeliveryId, 3, Guid.NewGuid(), Guid.NewGuid());
        Task<bool> Grant() => new OperatorRecovery(Restart(), (actor, partner) =>
            actor == request.ActorId && partner == run.Identity.PartnerCode).TryRecoverAsync(run.Identity, request, default);
        if (scenario is "grant-damaged" or "grant-missing")
        {
            if (scenario == "grant-missing") await body.DeleteAsync();
            else await body.UploadAsync(BinaryData.FromString("damaged"), true);
            var before = (await blob.GetPropertiesAsync()).Value.ETag;
            Assert.False(await Grant());
            Assert.Equal(before, (await blob.GetPropertiesAsync()).Value.ETag);
            Assert.Null((await RecordAsync(blob)).Grants);
            Assert.Equal(2, spy.Lookups);
            Assert.Equal(1, spy.Posts);
            return;
        }
        spy.Lookup = async (b, _) =>
        {
            var claimed = await RecordAsync(blob);
            Assert.Equal(request, Assert.Single(claimed.Grants!).Request);
            Assert.Equal(clock.Now, claimed.Grants![0].GrantedAtUtc);
            Assert.False(await Grant());
            if (scenario == "lease") await blob.GetBlobLeaseClient().BreakAsync(TimeSpan.Zero);
            return new(ErpOutcome.Confirmed, "completed", 200, Receipt: new(b.DeliveryId, b.SyncId, b.CorrelationId,
                b.PartnerCode, b.PayloadHash, "completed", b.Accepted, b.Accepted, 0, 0, 0, clock.Now));
        };
        if (scenario == "lease")
        {
            await Assert.ThrowsAsync<IntegrationStorageException>(Grant);
            await Restart().ProcessAsync(run.Identity, default);
        }
        else Assert.True(await Grant());
        Assert.False(await Grant());
        var final = await RecordAsync(blob);
        Assert.Equal(scenario == "lease" ? DeliveryState.ConfirmationUnknown : DeliveryState.Delivered, final.State);
        Assert.Equal(4, final.Attempt);
        Assert.Equal(original.DeliveryId, final.DeliveryId);
        Assert.Equal(original.Body, final.Body);
        Assert.Equal(tag, (await body.GetPropertiesAsync()).Value.ETag);
        Assert.Equal(1, handler.Requests);
        Assert.Equal(1, spy.Posts);
        Assert.Equal(3, spy.Lookups);
        output.WriteLine($"{final.State} cycles {final.AutomaticCycles} attempts {final.Attempt} SHA256 {final.Body!.Sha256}");
    }

    [Fact]
    public async Task TC07_Legacy009FUnknownAlreadyConsumedOneCycleAndRequiresLookup()
    {
        var client = Client();
        using var provider = await OpenStorageAsync(new StubHandler(Feed), client);
        var run = await CommitAsync(provider);
        var reader = provider.GetRequiredService<IVerifiedSnapshotReader>();
        var clock = new RecoveryClock();
        var spy = new Spy { Status = 503 };
        await new DeliveryProcessor(reader, Store(client, clock), spy, clock).ProcessAsync(run.Identity, default);
        var blob = RecordBlob(client, run.Identity.SyncId);
        var legacy = JsonNode.Parse((await blob.DownloadContentAsync()).Value.Content.ToString())!.AsObject();
        foreach (var key in new[] { "automaticCycles", "cycleAttempt", "postAttempts", "isLookup", "autoEnabled",
            "quarantined", "grants" }) legacy.Remove(key);
        legacy["nextEligibleAtUtc"] = null;
        await blob.UploadAsync(BinaryData.FromString(legacy.ToJsonString()), true);
        await new DeliveryProcessor(reader, Store(Client(), clock), spy, clock).ProcessAsync(run.Identity, default);
        Assert.Equal(0, spy.Lookups);
        clock.Now = clock.Now.AddMinutes(2);
        await new DeliveryProcessor(reader, Store(Client(), clock), spy, clock).ProcessAsync(run.Identity, default);
        var saved = await RecordAsync(blob);
        Assert.Equal(2, saved.AutomaticCycles);
        Assert.Equal(1, saved.PostAttempts);
        Assert.Equal(1, spy.Lookups);
        Assert.Equal(1, spy.Posts);
    }

    [Fact]
    public async Task TC08_LeaseBreakCancelsBackoffBeforeLookup()
    {
        var client = Client();
        var clock = new RenewalClock();
        using var provider = await OpenStorageAsync(new StubHandler(Feed), client);
        var run = await CommitAsync(provider);
        var blob = RecordBlob(client, run.Identity.SyncId);
        var spy = new Spy { Status = 503, DelaySeconds = 1 };
        var policy = new ErpRecoveryPolicy(clock, () => 0, async (_, token) =>
        {
            var record = await RecordAsync(blob);
            Assert.Equal(DeliveryState.ConfirmationUnknown, record.State);
            await blob.GetBlobLeaseClient().BreakAsync(TimeSpan.Zero);
            clock.Tick();
            await Task.Delay(Timeout.Infinite, token).WaitAsync(TimeSpan.FromSeconds(5));
        });
        var processor = new DeliveryProcessor(provider.GetRequiredService<IVerifiedSnapshotReader>(),
            Store(client, clock), spy, clock, policy);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => processor.ProcessAsync(run.Identity, default));
        Assert.Equal(1, spy.Posts);
        Assert.Equal(0, spy.Lookups);
        Assert.Equal(1, (await RecordAsync(blob)).Attempt);
    }
}
