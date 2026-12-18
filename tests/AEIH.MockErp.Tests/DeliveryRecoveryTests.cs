using AEIH.Core.Integration;
using AEIH.Core.Inventory;
using AEIH.Infrastructure.Erp;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AEIH.MockErp.Tests;

public sealed partial class InventoryHttpTests
{
    private sealed class DropAcknowledgement(HttpMessageHandler server) : DelegatingHandler(server)
    {
        public List<HttpMethod> Calls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Calls.Add(request.Method);
            var response = await base.SendAsync(request, token);
            response.EnsureSuccessStatusCode();
            if (request.Method != HttpMethod.Post) return response;
            response.Dispose();
            throw new HttpRequestException("Synthetic loss after commit.");
        }
    }

    private sealed class Evidence(VerifiedInventorySnapshot snapshot) : IVerifiedSnapshotReader, IDeliveryStore, IDeliveryLease
    {
        public DeliveryRecord Record { get; private set; } = DeliveryRecord.Create(snapshot);
        public List<DeliveryState> States { get; } = [];
        public CancellationToken Lost => default;
        public Task<VerifiedInventorySnapshot> ReadAsync(IntegrationRunIdentity identity, CancellationToken token) =>
            Task.FromResult(snapshot);
        public Task<IDeliveryLease?> AcquireAsync(DeliveryRecord candidate, CancellationToken token) =>
            Task.FromResult<IDeliveryLease?>(this);
        public Task<IDeliveryLease?> AcquireExistingAsync(DeliveryRecord candidate, CancellationToken token) =>
            throw new InvalidOperationException();
        public Task ReloadAsync(CancellationToken token) => Task.CompletedTask;
        public Task<DeliveryBody> FreezeAsync(IFrozenErpBatch batch, CancellationToken token) =>
            Task.FromResult(new DeliveryBody("body", batch.PayloadHash));
        public Task SaveAsync(DeliveryRecord record, CancellationToken token)
        {
            States.Add(record.State);
            Record = record;
            return Task.CompletedTask;
        }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Fact]
    public async Task TC01_CommitThenLoseResponseAndReconcileOriginalSqliteReceipt()
    {
        using var host = Host();
        using var handler = new DropAcknowledgement(host.Server.CreateHandler());
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Erp:Token"] = _token, ["Erp:Origin"] = "https://localhost:7101"
        }).Build();
        var services = new ServiceCollection();
        services.AddErpDestination(config.GetSection("Erp")).ConfigurePrimaryHttpMessageHandler(() => handler);
        using var provider = services.BuildServiceProvider();
        var time = DateTimeOffset.UnixEpoch.AddDays(10);
        var identity = new IntegrationRunIdentity("oem-a", "key", "request", Guid.NewGuid(),
            Guid.NewGuid(), time, "oem-a-v1", "rules");
        var item = InventoryValidator.ValidateRow(new("oem-a", "BRK-001", "MEL", 50, null, null, null, null)).Item!;
        var evidence = new Evidence(new(identity, new(Guid.NewGuid(), "raw", time),
            new(Guid.NewGuid(), "snapshot", "raw", time, new(1, 1, 0, 0)), [item]));
        var processor = new DeliveryProcessor(evidence, evidence, provider.GetRequiredService<IErpDestination>(),
            TimeProvider.System);

        await processor.ProcessAsync(identity, default);

        Assert.Equal([HttpMethod.Post, HttpMethod.Get], handler.Calls);
        Assert.Contains(DeliveryState.ConfirmationUnknown, evidence.States);
        Assert.Equal(DeliveryState.Delivered, evidence.Record.State);
        Assert.Equal(evidence.Record.DeliveryId, evidence.Record.Receipt!.DeliveryId);
        Assert.Equal(evidence.Record.Body!.Sha256, evidence.Record.Receipt.PayloadHash);
        using var db = Connect();
        using var command = db.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM DeliveryReceipts";
        Assert.Equal(1L, command.ExecuteScalar());
        command.CommandText = "SELECT SUM(AvailableQuantity) FROM SupplierInventory";
        Assert.Equal(50L, command.ExecuteScalar());
    }
}
