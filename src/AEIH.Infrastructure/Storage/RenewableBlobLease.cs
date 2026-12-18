using AEIH.Core.Integration;
using Azure;
using Azure.Storage.Blobs.Specialized;
using Microsoft.Extensions.Logging;

namespace AEIH.Infrastructure.Storage;

internal sealed class RenewableBlobLease : IAsyncDisposable
{
    internal static readonly TimeSpan Duration = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan RenewalInterval = TimeSpan.FromSeconds(20);
    private readonly CancellationTokenSource _stop = new();
    private readonly CancellationTokenSource _lost = new();
    private readonly BlobLeaseClient _lease;
    private readonly IntegrationRunIdentity _identity;
    private readonly TimeProvider _clock;
    private readonly ILogger _logger;
    private readonly Task _renewal;

    internal RenewableBlobLease(BlobLeaseClient lease, IntegrationRunIdentity identity, TimeProvider clock, ILogger logger)
    {
        _lease = lease;
        _identity = identity;
        _clock = clock;
        _logger = logger;
        _renewal = RenewAsync();
    }

    internal string LeaseId => _lease.LeaseId;
    internal CancellationToken Lost => _lost.Token;

    internal static async Task ReleaseAsync(BlobLeaseClient lease, IntegrationRunIdentity identity, ILogger logger)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            await lease.ReleaseAsync(cancellationToken: deadline.Token).ConfigureAwait(false);
        }
        catch (RequestFailedException exception) when (exception.Status is 409 or 412)
        {
            // The lease has expired or another worker owns it.
        }
        catch (Exception exception) when (InventoryBlobData.IsStorageFailure(exception, CancellationToken.None))
        {
            logger.LogWarning("Could not confirm lease release for {PartnerCode} sync {SyncId}. The lease can expire.",
                identity.PartnerCode, identity.SyncId);
        }
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        try
        {
            await _renewal.ConfigureAwait(false);
        }
        finally
        {
            await ReleaseAsync(_lease, _identity, _logger).ConfigureAwait(false);
            _lost.Dispose();
            _stop.Dispose();
        }
    }

    private async Task RenewAsync()
    {
        using var timer = new PeriodicTimer(RenewalInterval, _clock);
        try
        {
            while (await timer.WaitForNextTickAsync(_stop.Token).ConfigureAwait(false))
            {
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                deadline.CancelAfter(TimeSpan.FromSeconds(10));
                await _lease.RenewAsync(cancellationToken: deadline.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested)
        {
            // Normal lease disposal.
        }
        catch (Exception exception) when (InventoryBlobData.IsStorageFailure(exception, CancellationToken.None))
        {
            _logger.LogWarning("Could not renew the lease for {PartnerCode} sync {SyncId}. Processing will stop.",
                _identity.PartnerCode, _identity.SyncId);
            _lost.Cancel();
        }
    }
}
