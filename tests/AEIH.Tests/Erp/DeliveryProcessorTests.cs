using AEIH.Core.Integration;
using AEIH.Core.Inventory;
using AEIH.Infrastructure.Erp;
using Moq;

namespace AEIH.Tests.Erp;

public sealed class DeliveryProcessorTests
{
    private sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddDays(10);
    }

    private readonly Clock _clock = new();
    private readonly Mock<IErpDestination> _erp = new();
    private readonly Mock<IDeliveryLease> _lease = new();
    private readonly DeliveryProcessor _processor;
    private readonly VerifiedInventorySnapshot _snapshot;
    private DeliveryRecord _record;
    private int _posts;

    public DeliveryProcessorTests()
    {
        var time = _clock.GetUtcNow().AddHours(-1);
        var identity = new IntegrationRunIdentity("oem-a", "key", "fingerprint", Guid.NewGuid(),
            Guid.NewGuid(), time, "oem-a-v1", "rules");
        InventoryItem Row(string sku) => InventoryValidator.ValidateRow(
            new("oem-a", sku, "MEL", 3, null, null, null, null)).Item!;
        _snapshot = new(identity, new(Guid.NewGuid(), "raw", time),
            new(Guid.NewGuid(), "snapshot", "raw", time, new(4, 2, 1, 1)), [Row("A"), Row("B")]);
        _record = DeliveryRecord.Create(_snapshot);
        var reader = new Mock<IVerifiedSnapshotReader>();
        reader.Setup(x => x.ReadAsync(identity, It.IsAny<CancellationToken>())).ReturnsAsync(() => _snapshot);
        var store = new Mock<IDeliveryStore>();
        store.Setup(x => x.AcquireAsync(It.IsAny<DeliveryRecord>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(_lease.Object);
        _lease.SetupGet(x => x.Record).Returns(() => _record);
        _lease.Setup(x => x.SaveAsync(It.IsAny<DeliveryRecord>(), It.IsAny<CancellationToken>()))
            .Callback<DeliveryRecord, CancellationToken>((r, _) => _record = r).Returns(Task.CompletedTask);
        _lease.Setup(x => x.FreezeAsync(It.IsAny<IFrozenErpBatch>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IFrozenErpBatch b, CancellationToken _) => new DeliveryBody("body", b.PayloadHash));
        _erp.Setup(x => x.Prepare(_snapshot, _record.DeliveryId)).Returns(() => new FrozenErpBatch(_snapshot, _record.DeliveryId));
        _processor = new(reader.Object, store.Object, _erp.Object, _clock);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TC03_VerifiedEmptyCreatesNoItemsAndUnverifiedRunCreatesNothing(bool verified)
    {
        var empty = _snapshot with
        {
            Snapshot = _snapshot.Snapshot with { Counts = new(0, 0, 0, 0) }, Items = []
        };
        var reader = new Mock<IVerifiedSnapshotReader>();
        var read = reader.Setup(x => x.ReadAsync(empty.Identity, It.IsAny<CancellationToken>()));
        if (verified) read.ReturnsAsync(empty);
        else read.ThrowsAsync(new InvalidSnapshotException());
        var store = new Mock<IDeliveryStore>();
        var processor = new DeliveryProcessor(reader.Object, store.Object, _erp.Object, _clock);

        if (verified)
        {
            await processor.ProcessAsync(empty.Identity, default);
            store.Verify(x => x.AcquireAsync(It.Is<DeliveryRecord>(r =>
                r.State == DeliveryState.NoItems && r.Receipt == null && r.Attempt == 0), default), Times.Once);
        }
        else
        {
            await Assert.ThrowsAsync<InvalidSnapshotException>(() => processor.ProcessAsync(empty.Identity, default));
            store.VerifyNoOtherCalls();
        }
        _erp.VerifyNoOtherCalls();
    }

    private Task Process(CancellationToken token = default) => _processor.ProcessAsync(_snapshot.Identity, token);

    [Theory]
    [InlineData(200, DeliveryState.Delivered)]
    [InlineData(422, DeliveryState.FailedPermanent)]
    [InlineData(429, DeliveryState.RetryPending)]
    [InlineData(503, DeliveryState.ConfirmationUnknown)]
    public async Task TC09_OneCheckpointedAttemptAndNoEarlyReplay(int status, DeliveryState expected)
    {
        _erp.Setup(x => x.SubmitAsync(It.IsAny<IFrozenErpBatch>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IFrozenErpBatch batch, CancellationToken _) =>
            {
                _posts++;
                Assert.Equal(DeliveryState.InProgress, _record.State);
                Assert.Equal(batch.PayloadHash, _record.Body!.Sha256);
                Assert.Equal(2, batch.Accepted);
                return status switch
                {
                    422 => new ErpResult(ErpOutcome.PermanentRefusal, "validation_failed", status),
                    429 => new ErpResult(ErpOutcome.TransientRefusal, "rate_limited", status, 60),
                    503 => new ErpResult(ErpOutcome.ConfirmationUnknown, "unconfirmed_response", status, 60),
                    _ => new ErpResult(ErpOutcome.Confirmed, "completed", 200, Receipt: new(batch.DeliveryId,
                        batch.SyncId, batch.CorrelationId, batch.PartnerCode, batch.PayloadHash,
                        "completed", 2, 1, 0, 0, 1, _clock.GetUtcNow()))
                };
            });

        await Process();
        await Process();

        Assert.Equal(1, _posts);
        Assert.Equal(expected, _record.State);
        Assert.Equal(1, _record.Attempt);
        Assert.Equal(_clock.GetUtcNow(), _record.StartedAtUtc);
        Assert.Equal(expected == DeliveryState.Delivered ? 1 : (int?)null, _record.Receipt?.Stale);
        Assert.Equal(status is 429 or 503 ? _clock.GetUtcNow().AddSeconds(60) : null, _record.NextEligibleAtUtc);
        _erp.Verify(x => x.LookupAsync(It.IsAny<IFrozenErpBatch>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData("timeout")]
    [InlineData("transport_failure")]
    public async Task TC05_LookupBodyInterruptedAfterHeadersIsNotAReceiptMismatch(string code)
    {
        _record = _record with
        {
            State = DeliveryState.ConfirmationUnknown, Body = new("body", "hash"),
            Attempt = 1, AutomaticCycles = 1, PostAttempts = 1, CycleAttempt = 1
        };
        _erp.Setup(x => x.LookupAsync(It.IsAny<IFrozenErpBatch>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ErpResult(ErpOutcome.ConfirmationUnknown, code, 200));
        await Process();
        Assert.Equal(DeliveryState.ConfirmationUnknown, _record.State);
        Assert.False(_record.Quarantined);
        Assert.True(_record.AutoEnabled);
        Assert.Equal(code, _record.Code);
        _erp.Verify(x => x.SubmitAsync(It.IsAny<IFrozenErpBatch>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task TC05_ConfirmedOutcomeStillRequiresMatchingReceipt()
    {
        _erp.Setup(x => x.SubmitAsync(It.IsAny<IFrozenErpBatch>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ErpResult(ErpOutcome.Confirmed, "completed", 200, 60,
                new(_record.DeliveryId, _snapshot.Identity.SyncId, _snapshot.Identity.CorrelationId, "oem-a",
                    "wrong", "completed", 2, 1, 0, 0, 1, _clock.GetUtcNow())));
        await Process();
        Assert.Equal(DeliveryState.ConfirmationUnknown, _record.State);
        Assert.Null(_record.Receipt);
        Assert.Equal("invalid_confirmation", _record.Code);
    }

    [Fact]
    public async Task TC09_MappingFailureIsPermanentBeforeAttempt()
    {
        _erp.Setup(x => x.Prepare(_snapshot, _record.DeliveryId)).Throws<ErpMappingException>();
        await Process();
        Assert.Equal(DeliveryState.FailedPermanent, _record.State);
        Assert.Equal(0, _record.Attempt);
        Assert.Null(_record.Body);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TC06_ShutdownOrLostLeaseCancelsPreparation(bool shutdown)
    {
        using var caller = new CancellationTokenSource();
        using var lost = new CancellationTokenSource();
        _lease.SetupGet(x => x.Lost).Returns(lost.Token);
        _lease.Setup(x => x.FreezeAsync(It.IsAny<IFrozenErpBatch>(), It.IsAny<CancellationToken>()))
            .Returns((IFrozenErpBatch _, CancellationToken token) =>
            {
                (shutdown ? caller : lost).Cancel();
                token.ThrowIfCancellationRequested();
                throw new InvalidOperationException();
            });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Process(caller.Token));
        Assert.Equal(DeliveryState.Pending, _record.State);
        _erp.Verify(x => x.SubmitAsync(It.IsAny<IFrozenErpBatch>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
