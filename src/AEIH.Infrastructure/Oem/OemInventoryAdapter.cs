using System.Net;
using System.Text.Json;
using AEIH.Core.Inventory;

namespace AEIH.Infrastructure.Oem;

internal abstract class OemInventoryAdapter(
    string partnerCode, IHttpClientFactory clientFactory, OemInventoryOptions options, TimeProvider clock) : IOemInventoryAdapter
{
    private const int MaxBodyBytes = 5 * 1024 * 1024;
    private const int MaxRows = 10_000;
    private readonly HashSet<string> _allowedLocations = options.AllowedLocations
        .Select(location => location.Trim().ToUpperInvariant())
        .ToHashSet(StringComparer.Ordinal);

    public string PartnerCode { get; } = partnerCode;

    public async Task<OemInventoryPayload> FetchAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var deadline = new CancellationTokenSource(options.RequestTimeout, clock);
        using var requestLifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
        using var client = clientFactory.CreateClient(PartnerCode);

        try
        {
            using var response = await client.GetAsync(options.Endpoint!, HttpCompletionOption.ResponseHeadersRead,
                requestLifetime.Token).ConfigureAwait(false);
            requestLifetime.Token.ThrowIfCancellationRequested();
            if (response.StatusCode != HttpStatusCode.OK)
            {
                var retryAfter = response.Headers.RetryAfter;
                throw new OemInventoryException(
                    response.StatusCode == HttpStatusCode.TooManyRequests ? OemFailureKind.Throttled : OemFailureKind.UpstreamError,
                    "The OEM did not return a complete inventory snapshot.", (int)response.StatusCode,
                    retryAfter?.Delta, retryAfter?.Date);
            }

            var body = await ReadBodyAsync(response.Content, requestLifetime.Token).ConfigureAwait(false);
            requestLifetime.Token.ThrowIfCancellationRequested();
            return new OemInventoryPayload(body, clock.GetUtcNow().ToUniversalTime(), response.Content.Headers.ContentType?.ToString());
        }
        catch (OperationCanceledException exception)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (deadline.IsCancellationRequested || exception.InnerException is TimeoutException)
            {
                throw RequestTimedOut(exception);
            }

            throw;
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (deadline.IsCancellationRequested)
            {
                throw RequestTimedOut(exception);
            }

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

    private static async Task<byte[]> ReadBodyAsync(HttpContent content, CancellationToken cancellationToken)
    {
        var length = content.Headers.ContentLength;
        if (length > MaxBodyBytes)
        {
            throw PayloadTooLarge();
        }

        using var body = new MemoryStream((int)(length ?? 0));
        await using var stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        var buffer = new byte[8192];
        while (true)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            if (body.Length + read > MaxBodyBytes)
            {
                throw PayloadTooLarge();
            }

            body.Write(buffer, 0, read);
        }

        if (length.HasValue && length.Value != body.Length)
        {
            throw new IOException("The OEM response did not match its declared length.");
        }

        return body.ToArray();
    }

    private static OemInventoryException InvalidEnvelope() =>
        new(OemFailureKind.InvalidPayload, "The OEM envelope has a missing or incompatible identity or collection.");

    private static OemInventoryException PayloadTooLarge() =>
        new(OemFailureKind.PayloadTooLarge, "The OEM snapshot exceeds the supported byte or row limit.");

    private static OemInventoryException RequestTimedOut(Exception exception) =>
        new(OemFailureKind.Timeout, "The OEM request exceeded its deadline.", innerException: exception);
}
