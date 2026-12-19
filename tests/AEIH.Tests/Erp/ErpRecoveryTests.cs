using AEIH.Core.Inventory;
using AEIH.Infrastructure.Oem;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using AEIH.Core.Integration;
using Moq;

namespace AEIH.Tests.Erp;

public sealed partial class ErpDestinationTests
{
    private readonly List<DeliveryRecord> _history = [];
    private readonly List<string> _methods = [];
    private readonly List<byte[]> _bodies = [];

    private sealed class ManualTime : TimeProvider
    {
        private DateTimeOffset _now = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => _now;
        public override long GetTimestamp() => _now.Ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public void Advance(double seconds) => _now = _now.AddSeconds(seconds);
    }

    private readonly ManualTime _time = new();
    private readonly List<TimeSpan> _waits = [];
    private Action? _onDelay;
    private Task WaitAsync(TimeSpan wait, CancellationToken token)
    {
        _waits.Add(wait);
        _onDelay?.Invoke();
        token.ThrowIfCancellationRequested();
        _time.Advance(wait.TotalSeconds);
        return Task.CompletedTask;
    }

    private static HttpResponseMessage Refusal(string? header)
    {
        var response = Reply("{}", 429);
        if (header != null) response.Headers.TryAddWithoutValidation("Retry-After", header);
        return response;
    }

    [Theory]
    [InlineData("6", 6000)]
    [InlineData("Thu, 01 Jan 1970 00:00:04 GMT", 4000)]
    [InlineData("bad", 250)]
    [InlineData(null, 250)]
    public async Task TC02_HonorsDeltaOrHttpDateWithBackoffFallback(string? header, int milliseconds)
    {
        var snapshot = Snapshot(Row("A"), Row("B"));
        var processor = Processor(snapshot);
        Script(() => Refusal(header), () => Reply(Receipt(_erp.Prepare(snapshot, _id)).ToJsonString()));
        await processor.ProcessAsync(snapshot.Identity, default);
        Assert.Equal(TimeSpan.FromMilliseconds(milliseconds), Assert.Single(_waits));
        Assert.Equal(DateTimeOffset.UnixEpoch.AddMilliseconds(milliseconds), _history[2].NextEligibleAtUtc);
        Assert.Equal(["POST", "POST"], _methods);
        Assert.Equal(DeliveryState.Delivered, _history[^1].State);
    }

    [Fact]
    public async Task TC02_TC07_DeferredCyclesStopAtThreeAndOneAuditedGrantCanResume()
    {
        var snapshot = Snapshot(Row("A"), Row("B"));
        var processor = Processor(snapshot);
        Script(() => Refusal("90"), () => Refusal("90"), () => Refusal("90"),
            () => Reply(Receipt(_erp.Prepare(snapshot, _id)).ToJsonString()));
        for (int cycle = 1; cycle <= 3; cycle++)
        {
            await processor.ProcessAsync(snapshot.Identity, default);
            _time.Advance(89);
            await processor.ProcessAsync(snapshot.Identity, default);
            Assert.Equal(cycle, _methods.Count);
            Assert.Equal(cycle, _history[^1].AutomaticCycles);
            _time.Advance(1);
        }
        await processor.ProcessAsync(snapshot.Identity, default);
        Assert.False(_history[^1].AutoEnabled);
        Assert.Equal(3, _methods.Count);
        Assert.Empty(_waits);
        var actor = Guid.NewGuid();
        var grant = new RecoveryRequest(_id, 3, actor, Guid.NewGuid());
        var denied = new OperatorRecovery(processor, (_, _) => false);
        Assert.False(await denied.TryRecoverAsync(snapshot.Identity, grant, default));
        var operation = new OperatorRecovery(processor, (id, partner) => id == actor && partner == "oem-a");
        Assert.False(await operation.TryRecoverAsync(snapshot.Identity, grant with { ExpectedAttempt = 2 }, default));
        Assert.True(await operation.TryRecoverAsync(snapshot.Identity, grant, default));
        Assert.False(await operation.TryRecoverAsync(snapshot.Identity, grant, default));
        var final = _history[^1];
        Assert.Equal(DeliveryState.Delivered, final.State);
        Assert.Equal(3, final.AutomaticCycles);
        Assert.Equal(4, final.Attempt);
        Assert.Equal(grant, Assert.Single(final.Grants!).Request);
        Assert.All(_bodies, bytes => Assert.Equal(_bodies[0], bytes));
    }

    [Fact]
    public async Task TC07_ThreeAttemptsPerCycleWithExponentialDelay()
    {
        var snapshot = Snapshot(Row("A"));
        var processor = Processor(snapshot);
        Script(Enumerable.Repeat<Func<HttpResponseMessage>>(() => Refusal(null), 9).ToArray());
        for (var cycle = 1; cycle <= 4; cycle++)
        {
            await processor.ProcessAsync(snapshot.Identity, default);
            _time.Advance(60);
        }
        Assert.Equal(9, _methods.Count);
        Assert.Equal(3, _history[^1].CycleAttempt);
        Assert.False(_history[^1].AutoEnabled);
        Assert.Equal([250d, 500d], _waits.Take(2).Select(d => d.TotalMilliseconds));
    }

    [Fact]
    public async Task TC07_LateSuccessCannotOutliveAttemptOrCycle()
    {
        var snapshot = Snapshot(Row("A"), Row("B"));
        var processor = Processor(snapshot);
        HttpResponseMessage Late()
        {
            _time.Advance(5);
            return Reply(Receipt(_erp.Prepare(snapshot, _id)).ToJsonString());
        }
        Script(Late, Late);
        await processor.ProcessAsync(snapshot.Identity, default);
        Assert.Equal(["POST", "GET"], _methods);
        Assert.Equal(DeliveryState.ConfirmationUnknown, _history[^1].State);
        Assert.Null(_history[^1].Receipt);
    }

    [Fact]
    public async Task TC07_NoAttemptStartsAfterDelayExhaustsCycle()
    {
        var snapshot = Snapshot(Row("A"));
        var processor = Processor(snapshot);
        Script(() => Refusal("14"));
        _onDelay = () => _time.Advance(1);
        await processor.ProcessAsync(snapshot.Identity, default);
        Assert.Single(_methods);
        Assert.Equal(DeliveryState.RetryPending, _history[^1].State);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TC08_ShutdownDuringDelayOrSendStopsTheCycle(bool delay)
    {
        using var source = new CancellationTokenSource();
        var snapshot = Snapshot(Row("A"));
        var processor = Processor(snapshot);
        _onDelay = source.Cancel;
        Script(() =>
        {
            if (!delay) source.Cancel();
            return Reply("{}", 500);
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => processor.ProcessAsync(snapshot.Identity, source.Token));
        Assert.Single(_methods);
        Assert.Equal(delay ? DeliveryState.ConfirmationUnknown : DeliveryState.InProgress, _history[^1].State);
    }

    [Fact]
    public async Task TC10_CircuitDefersOtherDeliveriesUntilCooldown()
    {
        var snapshot = Snapshot(Row("private-sku"));
        var processor = Processor(snapshot);
        Script(() => Reply("{}", 503), () => Reply("{}", 503), () => Reply("{}", 503),
            () => Reply("{}", 401));
        await processor.ProcessAsync(snapshot.Identity, default);
        _time.Advance(30);
        await processor.ProcessAsync(snapshot.Identity, default);
        Assert.Equal(3, _methods.Count);
        var second = Snapshot(Row("second"));
        var other = Processor(second);
        await other.ProcessAsync(second.Identity, default);
        Assert.Equal(3, _methods.Count);
        var services = new ServiceCollection();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Oem:oem-a:Endpoint"] = "https://oem-a.example.test/inventory",
            ["Oem:oem-b:Endpoint"] = "https://oem-b.example.test/inventory"
        }).Build();
        services.AddOemInventoryAdapters(config.GetSection("Oem"));
        services.AddSingleton(_policy!);
        var oem = new Stub
        {
            Respond = (_, _) => Task.FromResult(Reply("""{"manufacturer":"OEM-A","inventory":[]}"""))
        };
        services.AddHttpClient("oem-a").ConfigurePrimaryHttpMessageHandler(() => oem);
        using var provider = services.BuildServiceProvider();
        await provider.GetRequiredService<IOemInventoryAdapterResolver>().Resolve("oem-a").FetchAsync(default);
        Assert.Equal(1, oem.Calls);
        _time.Advance(30);
        await other.ProcessAsync(second.Identity, default);
        Assert.Equal(4, _methods.Count);
        Assert.DoesNotContain("private-sku", string.Join(" ", _log.Invocations.Select(x => x.Arguments[2])));
    }

    [Theory]
    [InlineData(400, "invalid_request")]
    [InlineData(401, "unauthorized")]
    [InlineData(403, "forbidden")]
    [InlineData(404, "supplier_not_found")]
    [InlineData(409, "write_refused")]
    [InlineData(413, "payload_too_large")]
    [InlineData(415, "unsupported_media_type")]
    [InlineData(422, "validation_failed")]
    public async Task TC04_TC06_PermanentReplayRefusalQuarantinesUnconfirmedOriginal(int status, string code)
    {
        var snapshot = Snapshot(Row("A"), Row("B"));
        var processor = Processor(snapshot);
        Script(() => throw new HttpRequestException("lost acknowledgement"),
            () => Reply("{}", 404), () => Reply("{}", status));

        await processor.ProcessAsync(snapshot.Identity, default);

        var record = _history[^1];
        Assert.Equal(DeliveryState.ConfirmationUnknown, record.State);
        Assert.True(record.Quarantined);
        Assert.False(record.AutoEnabled);
        Assert.Null(record.NextEligibleAtUtc);
        Assert.Null(record.Receipt);
        Assert.Equal(status, record.StatusCode);
        Assert.Equal(code, record.Code);
        Assert.Equal(_id, record.DeliveryId);
        Assert.Equal(_history[1].Body, record.Body);
        Assert.Equal(_bodies[0], _bodies[1]);
        _time.Advance(3600);
        await processor.ProcessAsync(snapshot.Identity, default);
        Assert.Equal(["POST", "GET", "POST"], _methods);
    }

    [Fact]
    public async Task TC04_ThrottledReplayDoesNotDisproveAnEarlierCommit()
    {
        var snapshot = Snapshot(Row("A"), Row("B"));
        var processor = Processor(snapshot);
        Script(() => Reply("{}", 500), () => Reply("{}", 404), () => Refusal("90"),
            () => Reply(Receipt(_erp.Prepare(snapshot, _id)).ToJsonString()));
        await processor.ProcessAsync(snapshot.Identity, default);
        _time.Advance(90);
        await processor.ProcessAsync(snapshot.Identity, default);
        Assert.Equal(["POST", "GET", "POST", "GET"], _methods);
        Assert.Equal(DeliveryState.Delivered, _history[^1].State);
    }

    [Theory]
    [InlineData(DeliveryState.FailedPermanent)]
    [InlineData(DeliveryState.NoItems)]
    [InlineData(DeliveryState.Delivered)]
    [InlineData(DeliveryState.ConfirmationUnknown)]
    [InlineData(DeliveryState.InProgress)]
    [InlineData(DeliveryState.Pending)]
    public async Task TC09_CannotOverrideTerminalOrQuarantinedDelivery(DeliveryState state)
    {
        var snapshot = Snapshot(Row("A"));
        var processor = Processor(snapshot);
        _history.Add(_history[^1] with
        {
            AutoEnabled = false, AutomaticCycles = 3, Attempt = 3, State = state,
            Quarantined = state == DeliveryState.ConfirmationUnknown
        });
        var operation = new OperatorRecovery(processor, (_, _) => true);
        var before = _history.Count;
        Assert.False(await operation.TryRecoverAsync(snapshot.Identity, new(_id, 3, Guid.NewGuid(), Guid.NewGuid()), default));
        Assert.Equal(before, _history.Count);
        Assert.Equal(0, _stub.Calls);
    }

    [Fact]
    public void TC07_IdenticalActionIdIsScopedToOneDelivery()
    {
        var snapshot = Snapshot(Row("A"));
        var first = DeliveryRecord.Create(snapshot);
        var request = new RecoveryRequest(first.DeliveryId, 3, Guid.NewGuid(), Guid.NewGuid());
        var grant = new RecoveryGrant(request, DateTimeOffset.UtcNow);
        first = first with { Grants = [grant], State = DeliveryState.Delivered };
        var second = DeliveryRecord.Create(snapshot);
        Assert.Equal(grant, RecoveryResult.Existing(first, request)!.Grant);
        Assert.Equal(RecoveryDecision.Conflict, RecoveryResult.Existing(first, request with { ExpectedAttempt = 4 })!.Decision);
        Assert.Null(RecoveryResult.Existing(second, request with { DeliveryId = second.DeliveryId }));
    }

    [Fact]
    public async Task TC08_NoItemsHasNoAttemptToRetry()
    {
        var snapshot = Snapshot(Row("A"));
        var processor = Processor(snapshot);
        _history.Add(_history[^1] with { State = DeliveryState.NoItems, AutoEnabled = false });
        var decision = await new OperatorRecovery(processor, (_, _) => true)
            .DecideAsync(snapshot.Identity, new(_id, 1, Guid.NewGuid(), Guid.NewGuid()), default);
        Assert.Equal(RecoveryDecision.Ineligible, decision.Decision);
        Assert.Equal(0, _stub.Calls);
    }

    private ErpRecoveryPolicy? _policy;

    private DeliveryProcessor Processor(VerifiedInventorySnapshot snapshot)
    {
        var reader = new Mock<IVerifiedSnapshotReader>();
        reader.Setup(x => x.ReadAsync(snapshot.Identity, It.IsAny<CancellationToken>())).ReturnsAsync(snapshot);
        var store = new Mock<IDeliveryStore>();
        var lease = new Mock<IDeliveryLease>();
        _history.Add(DeliveryRecord.Create(snapshot) with { DeliveryId = _id });
        lease.SetupGet(x => x.Record).Returns(() => _history[^1]);
        lease.Setup(x => x.FreezeAsync(It.IsAny<IFrozenErpBatch>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IFrozenErpBatch b, CancellationToken _) => new DeliveryBody("body", b.PayloadHash));
        lease.Setup(x => x.SaveAsync(It.IsAny<DeliveryRecord>(), It.IsAny<CancellationToken>()))
            .Callback<DeliveryRecord, CancellationToken>((r, _) => _history.Add(r)).Returns(Task.CompletedTask);
        store.Setup(x => x.AcquireAsync(It.IsAny<DeliveryRecord>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(lease.Object);
        store.Setup(x => x.AcquireExistingAsync(It.IsAny<DeliveryRecord>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(lease.Object);
        _policy ??= new ErpRecoveryPolicy(_time, () => 0, WaitAsync);
        return new(reader.Object, store.Object, _erp, _time, _policy);
    }

    private void Script(params Func<HttpResponseMessage>[] replies)
    {
        _stub.Respond = async (request, token) =>
        {
            _methods.Add(request.Method.Method);
            if (request.Method == HttpMethod.Get)
                Assert.EndsWith($"/deliveries/{_id:D}", request.RequestUri!.AbsolutePath);
            else
            {
                Assert.Equal(_id.ToString(), request.Headers.GetValues("Idempotency-Key").Single());
                _bodies.Add(await request.Content!.ReadAsByteArrayAsync(token));
            }
            return replies[_methods.Count - 1]();
        };
    }

    [Theory]
    [InlineData("timeout")]
    [InlineData("disconnect")]
    [InlineData("503")]
    [InlineData("invalid")]
    public async Task TC01_TC03_UncertainPostReconcilesByOriginalId(string fault)
    {
        var snapshot = Snapshot(Row("A"), Row("B"));
        var processor = Processor(snapshot);
        var receipt = Receipt(_erp.Prepare(snapshot, _id));
        Script(() => fault switch
        {
            "timeout" => throw new TaskCanceledException(),
            "disconnect" => throw new HttpRequestException("lost"),
            "503" => Reply("{}", 503),
            _ => Reply("{")
        }, () => Reply(receipt.ToJsonString()));

        await processor.ProcessAsync(snapshot.Identity, default);

        Assert.Equal(["POST", "GET"], _methods);
        Assert.Contains(_history, r => r.State == DeliveryState.ConfirmationUnknown && r.Attempt == 1);
        Assert.Equal(DeliveryState.Delivered, _history[^1].State);
        Assert.Equal(_id, _history[^1].Receipt!.DeliveryId);
        Assert.Equal(2, _history[^1].Attempt);
    }

    [Fact]
    public async Task TC04_AbsentReceiptReplaysIdenticalBytes()
    {
        var snapshot = Snapshot(Row("A"), Row("B"));
        var processor = Processor(snapshot);
        Script(() => Reply("{}", 500), () => Reply("{}", 404),
            () => Reply(Receipt(_erp.Prepare(snapshot, _id)).ToJsonString()));
        await processor.ProcessAsync(snapshot.Identity, default);
        Assert.Equal(["POST", "GET", "POST"], _methods);
        Assert.Equal(_bodies[0], _bodies[1]);
        Assert.Equal(DeliveryState.Delivered, _history[^1].State);
    }

    [Theory]
    [InlineData("syncId")]
    [InlineData("payloadHash")]
    [InlineData("401")]
    [InlineData("403")]
    [InlineData("503")]
    public async Task TC05_UnavailableOrMismatchedLookupCannotRepeatPost(string fault)
    {
        var snapshot = Snapshot(Row("A"), Row("B"));
        var processor = Processor(snapshot);
        var receipt = Receipt(_erp.Prepare(snapshot, _id));
        var unavailable = int.TryParse(fault, out var status);
        if (!unavailable) receipt[fault] = Guid.NewGuid().ToString();
        Script(() => Reply("{}", 500), () => Reply(receipt.ToJsonString(), unavailable ? status : 200));
        await processor.ProcessAsync(snapshot.Identity, default);
        Assert.Equal(["POST", "GET"], _methods);
        Assert.Equal(DeliveryState.ConfirmationUnknown, _history[^1].State);
        Assert.Equal(!unavailable, _history[^1].Quarantined);
        Assert.Equal(unavailable ? "lookup_unavailable" : "receipt_mismatch", _history[^1].Code);
    }

    [Theory]
    [InlineData(400)]
    [InlineData(401)]
    [InlineData(403)]
    [InlineData(404)]
    [InlineData(409)]
    [InlineData(413)]
    [InlineData(415)]
    [InlineData(422)]
    public async Task TC06_PermanentRefusalNeverReenters(int status)
    {
        var snapshot = Snapshot(Row("A"));
        var processor = Processor(snapshot);
        Script(() => Reply("{}", status));
        await processor.ProcessAsync(snapshot.Identity, default);
        await processor.ProcessAsync(snapshot.Identity, default);
        Assert.Equal(["POST"], _methods);
        Assert.Equal(DeliveryState.FailedPermanent, _history[^1].State);
    }
}
