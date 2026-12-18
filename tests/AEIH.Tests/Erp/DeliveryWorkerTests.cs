using AEIH.Core.Integration;
using AEIH.Functions;
using AEIH.Infrastructure.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Moq;

namespace AEIH.Tests.Erp;

public sealed class DeliveryWorkerTests
{
    private static IConfiguration Config(bool enabled, string? cutover = null, string? enrolled = null) =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Storage:ConnectionString"] = "UseDevelopmentStorage=true",
            ["ErpDelivery:Enabled"] = enabled.ToString(),
            ["ErpDelivery:CutoverUtc"] = cutover,
            ["ErpDelivery:SyncIds"] = enrolled,
            ["ErpDestination:Origin"] = "https://localhost:7101",
            ["ErpDestination:Token"] = Guid.NewGuid().ToString("N")
        }).Build();

    [Fact]
    public void TC01_DisabledHostDoesNotRequireErpOrRegisterWorker()
    {
        var services = new ServiceCollection();
        services.AddLocalDelivery(new ConfigurationBuilder().Build(), false);
        Assert.Empty(services);
        services.AddLocalDelivery(Config(false, "2026-12-18T00:00:00Z"), true);
        Assert.Empty(services);
        Assert.Throws<ArgumentException>(() => services.AddLocalDelivery(Config(true), true));
        Assert.Throws<ArgumentException>(() => services.AddLocalDelivery(Config(true, "2026-12-18"), true));
        Assert.Throws<ArgumentException>(() => services.AddLocalDelivery(Config(true, "2026-12-18T00:00:00Z"), false));
    }

    [Fact]
    public void TC01_ExplicitEnrollmentOrInclusiveAcceptanceCutover()
    {
        var clock = new Mock<TimeProvider>();
        clock.Setup(x => x.GetUtcNow()).Returns(DateTimeOffset.UnixEpoch);
        var now = clock.Object.GetUtcNow();
        var enrolled = Guid.NewGuid();
        var config = Config(true, now.UtcDateTime.ToString("O"), enrolled.ToString());
        var services = new ServiceCollection();
        services.AddInventoryBlobStorage(config.GetSection("Storage"));
        services.AddLocalDelivery(config, true);
        using var provider = services.BuildServiceProvider(validateScopes: true);
        Assert.IsType<DeliveryWorker>(provider.GetRequiredService<IHostedService>());
        var selection = provider.GetRequiredService<DeliverySelection>();
        var run = new IntegrationRunIdentity("oem-a", "key", "request", Guid.NewGuid(), Guid.NewGuid(),
            now.AddTicks(-1), "adapter", "rules");
        Assert.False(selection.Includes(run));
        Assert.True(selection.Includes(run with { SyncId = enrolled }));
        Assert.True(selection.Includes(run with { AcceptedAtUtc = now }));
        using var scope = provider.CreateScope();
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<DeliveryProcessor>());
    }

    [Fact]
    public async Task TC11_OnePagePerScanDefersListAndReadFailuresWithoutLeakingDetailsOrReusingScopes()
    {
        var discovery = new Mock<IDeliveryDiscovery>();
        var log = new Mock<ILogger<DeliveryWorker>>();
        var run = new IntegrationRunIdentity("oem-a", "key", "request", Guid.NewGuid(), Guid.NewGuid(),
            DateTimeOffset.UnixEpoch, "adapter", "rules");
        var fault = new IntegrationStorageException("synthetic-token-body");
        discovery.SetupSequence(x => x.ReadPageAsync(null, It.IsAny<CancellationToken>()))
            .ThrowsAsync(fault).ReturnsAsync(new DeliveryPage([run, run with { SyncId = Guid.NewGuid() }], "more"));
        var services = new ServiceCollection();
        var scopes = 0;
        services.AddScoped(_ =>
        {
            scopes++;
            var reader = new Mock<IVerifiedSnapshotReader>();
            reader.Setup(x => x.ReadAsync(It.IsAny<IntegrationRunIdentity>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(fault);
            return new DeliveryProcessor(reader.Object, Mock.Of<IDeliveryStore>(MockBehavior.Strict),
                Mock.Of<IErpDestination>(MockBehavior.Strict), TimeProvider.System);
        });
        using var provider = services.BuildServiceProvider(validateScopes: true);
        using var worker = new DeliveryWorker(discovery.Object, provider.GetRequiredService<IServiceScopeFactory>(),
            TimeProvider.System, log.Object);

        Assert.Null(await worker.ScanAsync(null, default));
        Assert.Equal(0, scopes);
        Assert.Equal("more", await worker.ScanAsync(null, default));
        Assert.Equal(2, scopes);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => worker.ScanAsync("more", new(true)));
        Assert.Equal(2, discovery.Invocations.Count);
        var messages = log.Invocations.Where(i => i.Method.Name == "Log").ToList();
        Assert.Equal(3, messages.Count);
        Assert.All(messages, message =>
        {
            Assert.Null(message.Arguments[3]);
            Assert.DoesNotContain("synthetic-token-body", message.Arguments[2]?.ToString());
        });
    }
}
