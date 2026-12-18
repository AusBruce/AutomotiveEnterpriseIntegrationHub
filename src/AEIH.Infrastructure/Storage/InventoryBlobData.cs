using System.Security.Cryptography;
using System.Text.Json;
using AEIH.Core.Integration;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

namespace AEIH.Infrastructure.Storage;

internal static class InventoryBlobData
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static string Sha256(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    public static async Task<BlobDownloadResult?> ReadAsync(BlobClient blob, CancellationToken cancellationToken)
    {
        try
        {
            return (await blob.DownloadContentAsync(cancellationToken).ConfigureAwait(false)).Value;
        }
        catch (RequestFailedException exception) when (exception.ErrorCode == "BlobNotFound")
        {
            return null;
        }
        catch (Exception exception) when (IsStorageFailure(exception, cancellationToken))
        {
            throw new IntegrationStorageException("Could not read integration storage.", exception);
        }
    }

    public static async Task<ETag?> TryCreateAsync(BlobClient blob, BinaryData body, string contentType,
        IDictionary<string, string>? metadata, CancellationToken cancellationToken)
    {
        try
        {
            var response = await blob.UploadAsync(body, new BlobUploadOptions
            {
                Conditions = new BlobRequestConditions { IfNoneMatch = ETag.All },
                HttpHeaders = new BlobHttpHeaders { ContentType = contentType },
                Metadata = metadata
            }, cancellationToken).ConfigureAwait(false);
            return response.Value.ETag;
        }
        catch (RequestFailedException exception) when (exception.ErrorCode is "BlobAlreadyExists" or "ConditionNotMet" or "LeaseIdMissing")
        {
            return null;
        }
        catch (Exception exception) when (IsStorageFailure(exception, cancellationToken))
        {
            throw new IntegrationStorageException("Could not confirm an integration storage write.", exception);
        }
    }

    public static bool IsStorageFailure(Exception exception, CancellationToken cancellationToken) =>
        exception is RequestFailedException or IOException or HttpRequestException or TimeoutException ||
        (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested) ||
        (exception is AggregateException aggregate && aggregate.InnerExceptions.All(error => IsStorageFailure(error, cancellationToken)));
}
