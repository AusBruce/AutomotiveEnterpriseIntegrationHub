using System.Net;
using System.Text.Json;
using System.Security.Cryptography;
using AEIH.Core.Inventory;
using Polly.CircuitBreaker;
using Polly.Timeout;

namespace AEIH.Infrastructure.Oem;

internal abstract class OemInventoryAdapter(
    string partnerCode, IHttpClientFactory clientFactory, OemInventoryOptions options, TimeProvider clock) : IOemInventoryAdapter
{
    internal const int MaxBodyBytes = 5 * 1024 * 1024;
    private const int MaxRows = 10_000;
    private readonly HashSet<string> _allowedLocations = NormalizeLocations(options);

    public string PartnerCode { get; } = partnerCode;
    public string ContractRevision => $"{PartnerCode}-v1";
    public string RulesRevision { get; } = ComputeRulesRevision(options);

    private static string ComputeRulesRevision(OemInventoryOptions options)
    {
        var rules = JsonSerializer.SerializeToUtf8Bytes(new
        {
            ExpectedIdentity = options.ExpectedIdentity.ToUpperInvariant(),
            Endpoint = options.Endpoint?.AbsoluteUri,
            AllowedLocations = NormalizeLocations(options).Order(StringComparer.Ordinal)
        });
        return Convert.ToHexStringLower(SHA256.HashData(rules));
    }

    private static HashSet<string> NormalizeLocations(OemInventoryOptions options) => options.AllowedLocations
        .Select(location => location.Trim().ToUpperInvariant())
        .ToHashSet(StringComparer.Ordinal);

    public async Task<OemInventoryPayload> FetchAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var client = clientFactory.CreateClient(PartnerCode);

        try
        {
            using var response = await client.GetAsync(options.Endpoint!, HttpCompletionOption.ResponseHeadersRead,
                cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (response.StatusCode != HttpStatusCode.OK)
            {
                var retryAfter = response.Headers.RetryAfter;
                throw new OemInventoryException(
                    response.StatusCode == HttpStatusCode.TooManyRequests ? OemFailureKind.Throttled : OemFailureKind.UpstreamError,
                    "The OEM did not return a complete inventory snapshot.", (int)response.StatusCode,
                    retryAfter?.Delta, retryAfter?.Date);
            }

            var content = (OemSnapshotContent)response.Content;
            return new OemInventoryPayload(content.Body, clock.GetUtcNow().ToUniversalTime(), content.Headers.ContentType?.ToString());
        }
        catch (OperationCanceledException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw;
        }
        catch (TimeoutRejectedException exception)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new OemInventoryException(OemFailureKind.Timeout, "The OEM request exceeded its deadline.",
                innerException: exception);
        }
        catch (BrokenCircuitException exception)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new OemInventoryException(OemFailureKind.UpstreamError, "The OEM circuit is open.",
                innerException: exception);
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new OemInventoryException(OemFailureKind.ConnectionFailure, "The OEM response could not be read.",
                innerException: exception);
        }
    }

    public OemInventorySnapshot Transform(OemInventoryPayload payload, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (payload.Body.Length > MaxBodyBytes)
        {
            throw PayloadTooLarge();
        }

        try
        {
            using var document = JsonDocument.Parse(payload.Body);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw InvalidEnvelope();
            }

            var (identity, collection) = ReadEnvelope(document.RootElement);
            if (!OemRowReader.TryDecodeString(identity, out var sourceIdentity) ||
                !string.Equals(sourceIdentity, options.ExpectedIdentity, StringComparison.OrdinalIgnoreCase) ||
                collection.ValueKind != JsonValueKind.Array)
            {
                throw InvalidEnvelope();
            }

            return TransformRows(collection, payload.ObservedAtUtc, cancellationToken);
        }
        catch (JsonException exception)
        {
            throw new OemInventoryException(OemFailureKind.InvalidPayload, "The OEM response does not contain valid JSON.",
                innerException: exception);
        }
    }

    protected abstract (JsonElement Identity, JsonElement Rows) ReadEnvelope(JsonElement root);

    protected abstract InventoryItemInput MapRow(JsonElement row, OemRowReader reader);

    private OemInventorySnapshot TransformRows(JsonElement collection, DateTimeOffset observedAt, CancellationToken cancellationToken)
    {
        var count = collection.GetArrayLength();
        if (count > MaxRows)
        {
            throw PayloadTooLarge();
        }

        var inputs = new InventoryItemInput[count];
        var readers = new OemRowReader[count];
        var index = 0;
        foreach (var row in collection.EnumerateArray())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var reader = new OemRowReader();
            readers[index] = reader;
            if (row.ValueKind == JsonValueKind.Object)
            {
                inputs[index] = MapRow(row, reader);
            }
            else
            {
                reader.AddError("$", OemWireErrorCode.InvalidType);
                inputs[index] = new InventoryItemInput(PartnerCode, null, null, 0, null, null, null, null);
            }

            index++;
        }

        var validation = InventoryValidator.ValidateSnapshot(inputs);
        var results = new OemInventoryRowResult[count];
        for (index = 0; index < count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var wireErrors = readers[index].Errors;
            var item = wireErrors.Count == 0 ? validation[index].Item : null;
            var isFiltered = item is not null && _allowedLocations.Count != 0 && !_allowedLocations.Contains(item.LocationCode);
            results[index] = new OemInventoryRowResult(index, item, wireErrors, validation[index].Errors, isFiltered);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return new OemInventorySnapshot(observedAt, Array.AsReadOnly(results));
    }

    private static OemInventoryException InvalidEnvelope() =>
        new(OemFailureKind.InvalidPayload, "The OEM envelope has a missing or incompatible identity or collection.");

    private static OemInventoryException PayloadTooLarge() =>
        new(OemFailureKind.PayloadTooLarge, "The OEM snapshot exceeds the supported byte or row limit.");
}
