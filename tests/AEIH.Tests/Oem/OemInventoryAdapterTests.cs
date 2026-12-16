using System.Net;
using System.Net.Http.Headers;
using System.Text;
using AEIH.Core.Inventory;
using AEIH.Infrastructure.Oem;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace AEIH.Tests.Oem;

public class OemInventoryAdapterTests
{
    private static readonly DateTimeOffset ObservedAt = new(2026, 12, 15, 10, 1, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("oem-a", "MEL", 50, "SYD", 120)]
    [InlineData("oem-b", "BNE", 35, "MEL", 80)]
    public async Task FetchAndTransform_MapBothCapturedRows(string partner, string firstLocation, int firstQuantity,
        string secondLocation, int secondQuantity)
    {
        var fixture = await File.ReadAllBytesAsync(
            Path.Combine(AppContext.BaseDirectory, "Fixtures", partner, "inventory.json"));
        var handler = new StubHandler((request, _) =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal(new Uri($"https://{partner}.example.test/inventory"), request.RequestUri);
            return Task.FromResult(JsonResponse(fixture));
        });
        using var provider = BuildServices(partner, handler);
        var adapter = Resolve(provider, partner);
        var payload = await adapter.FetchAsync(CancellationToken.None);

        Assert.Equal(fixture, payload.Body.ToArray());
        Assert.Equal(ObservedAt, payload.ObservedAtUtc);
        Assert.Equal("application/json", payload.ContentType);
        var snapshot = adapter.Transform(payload, CancellationToken.None);
        Assert.Equal(ObservedAt, snapshot.ObservedAtUtc);
        Assert.Collection(snapshot.Rows,
            row => AssertItem(row, new(partner, "BRK-001", firstLocation), firstQuantity,
                "Front Brake Pad", partner == "oem-a" ? 129.99m : 119.99m),
            row => AssertItem(row, new(partner, "FLT-002", secondLocation), secondQuantity,
                "Engine Oil Filter", partner == "oem-a" ? 24.5m : 22.5m));
        Assert.Equal(1, handler.Requests);
    }

    [Theory]
    [InlineData("oem-a", """{"manufacturer":"oem-a","inventory":[],"added":42}""")]
    [InlineData("oem-b", """{"supplierCode":"oem-b","products":[],"added":42}""")]
    public void Transform_AcceptsEmptyCollection(string partner, string json)
    {
        using var provider = BuildServices();
        Assert.Empty(Transform(provider, partner, json).Rows);
    }

    [Theory]
    [InlineData("oem-a", """{"manufacturer":"OEM-B","inventory":[]}""")]
    [InlineData("oem-b", """{"supplierCode":"OEM-A","products":[]}""")]
    [InlineData("oem-a", """{"manufacturer":"OEM-A"}""")]
    [InlineData("oem-b", """{"supplierCode":"OEM-B"}""")]
    [InlineData("oem-a", """{"manufacturer":"OEM-A","inventory":null}""")]
    [InlineData("oem-b", """{"supplierCode":"OEM-B","products":{}}""")]
    [InlineData("oem-a", """{"manufacturer":42,"inventory":[]}""")]
    [InlineData("oem-a", """{"manufacturer":"\uD800","inventory":[]}""")]
    [InlineData("oem-b", """{"products":[]}""")]
    [InlineData("oem-a", "[]")]
    public void Transform_RejectsIncompatibleEnvelope(string partner, string json)
    {
        using var provider = BuildServices();
        Assert.Equal(OemFailureKind.InvalidPayload,
            Assert.Throws<OemInventoryException>(() => Transform(provider, partner, json)).Kind);
    }

    [Fact]
    public async Task Fetch_ReturnsMalformedJsonUnchangedAndTransformRejectsIt()
    {
        var body = Encoding.UTF8.GetBytes("{ broken");
        using var provider = BuildServices("oem-a", new StubHandler((_, _) => Task.FromResult(JsonResponse(body))));
        var adapter = Resolve(provider, "oem-a");

        var payload = await adapter.FetchAsync(CancellationToken.None);

        Assert.Equal(body, payload.Body.ToArray());
        var failure = Assert.Throws<OemInventoryException>(() => adapter.Transform(payload, CancellationToken.None));
        Assert.Equal(OemFailureKind.InvalidPayload, failure.Kind);
    }

    [Fact]
    public void Transform_PreservesSiblingsAndDistinguishesMissingStockFromZero()
    {
        using var provider = BuildServices();
        var snapshot = Transform(provider, "oem-a", """
            {"manufacturer":"OEM-A","inventory":[
                {"sku":"MISSING","warehouse":"MEL"},
                {"sku":"ZERO","warehouse":"MEL","stock":0,"extra":{"unknown":true}},
                {"sku":"NEG","warehouse":"MEL","stock":-1},
                null,
                {"sku":5,"warehouse":"MEL","stock":4},
                {"sku":"WRONG","warehouse":"MEL","stock":"1","description":true}
            ]}
            """);

        Assert.Collection(snapshot.Rows,
            row => AssertWireError(row, "stock"),
            row => Assert.Equal(0, Assert.IsType<InventoryItem>(row.Item).AvailableQuantity),
            row =>
            {
                Assert.Null(row.Item);
                Assert.Contains(InventoryValidationCode.NegativeAvailableQuantity, row.ValidationErrors);
            },
            row => AssertWireError(row, "$"),
            row => AssertWireError(row, "sku"),
            row =>
            {
                AssertWireError(row, "stock");
                AssertWireError(row, "description");
            });
        Assert.Equal(Enumerable.Range(0, 6), snapshot.Rows.Select(row => row.Index));
    }

    [Fact]
    public void Transform_RejectsAnInvalidUnicodeValueWithoutDiscardingItsSibling()
    {
        using var provider = BuildServices();
        var snapshot = Transform(provider, "oem-a", """
            {"manufacturer":"OEM-A","inventory":[
                {"sku":"\uD800","warehouse":"MEL","stock":1},
                {"sku":"VALID","warehouse":"MEL","stock":2}
            ]}
            """);

        Assert.Collection(snapshot.Rows,
            row => AssertWireError(row, "sku"),
            row => Assert.Equal("VALID", Assert.IsType<InventoryItem>(row.Item).Sku));
    }

    [Theory]
    [InlineData("2147483648")]
    [InlineData("1.5")]
    [InlineData("1e0")]
    [InlineData("null")]
    public void Transform_RejectsStockOutsideTheJsonInt32Contract(string stock)
    {
        using var provider = BuildServices();
        var snapshot = Transform(provider, "oem-a", $$"""
            {"manufacturer":"OEM-A","inventory":[{"sku":"A","warehouse":"MEL","stock":{{stock}}}]}
            """);
        AssertWireError(Assert.Single(snapshot.Rows), "stock");
    }

    [Fact]
    public void Transform_HandlesNestedTypesAndOptionalPricingWithoutDiscardingSiblings()
    {
        using var provider = BuildServices();
        var snapshot = Transform(provider, "oem-b", """
            {"supplierCode":"OEM-B","products":[
                {"partNumber":"A","availability":{"locationCode":"BNE"}},
                {"partNumber":"B","availability":{"quantity":0,"locationCode":"BNE","extra":true},"pricing":null},
                {"partNumber":"C","availability":{"quantity":1,"locationCode":"MEL"},"pricing":[]},
                {"partNumber":"D","availability":42},
                {"partNumber":"E","availability":{"quantity":1,"locationCode":"MEL"},"pricing":{"amount":1}},
                {"partNumber":"F","availability":{"quantity":1,"locationCode":"MEL"},"pricing":{"amount":"2","currencyCode":"AUD"}},
                {"partNumber":"G","availability":{"quantity":1,"locationCode":"MEL"},"pricing":{"amount":2,"currencyCode":5}},
                {"partNumber":"H","availability":{"quantity":2,"locationCode":"MEL"},"pricing":{"amount":1.20e1,"currencyCode":"aud","added":"value"}}
            ]}
            """);

        Assert.Collection(snapshot.Rows,
            row => AssertWireError(row, "availability.quantity"),
            row => Assert.Equal(0, Assert.IsType<InventoryItem>(row.Item).AvailableQuantity),
            row => AssertWireError(row, "pricing"),
            row => AssertWireError(row, "availability"),
            row =>
            {
                Assert.Null(row.Item);
                Assert.Contains(InventoryValidationCode.IncompletePriceCurrencyPair, row.ValidationErrors);
            },
            row => AssertWireError(row, "pricing.amount"),
            row => AssertWireError(row, "pricing.currencyCode"),
            row =>
            {
                var item = Assert.IsType<InventoryItem>(row.Item);
                Assert.Equal(12m, item.UnitPrice);
                Assert.Equal("AUD", item.CurrencyCode);
            });
    }

    [Theory]
    [InlineData("79228162514264337593543950336")]
    [InlineData("0.12345678901234567890123456789")]
    [InlineData("1e-29")]
    [InlineData("1.00000000000000000000000000001")]
    [InlineData("\"42\"")]
    public void Transform_RejectsPricesThatCannotBeReadExactly(string number)
    {
        using var provider = BuildServices();
        var snapshot = Transform(provider, "oem-a", $$"""
            {"manufacturer":"OEM-A","inventory":[
                {"sku":"A","warehouse":"MEL","stock":1,"unit_price":{{number}},"currency":"AUD"}
            ]}
            """);
        AssertWireError(Assert.Single(snapshot.Rows), "unit_price");
    }

    [Theory]
    [InlineData("79228162514264337593543950335")]
    [InlineData("0.0000000000000000000000000001000")]
    [InlineData("1e-28")]
    [InlineData("1.000000000000000000000000000000")]
    [InlineData("0e-100000")]
    public void Transform_AcceptsExactlyRepresentablePrices(string number)
    {
        using var provider = BuildServices();
        var snapshot = Transform(provider, "oem-a", $$"""
            {"manufacturer":"OEM-A","inventory":[
                {"sku":"A","warehouse":"MEL","stock":1,"unit_price":{{number}},"currency":"AUD"}
            ]}
            """);
        Assert.NotNull(Assert.Single(snapshot.Rows).Item);
    }

    [Fact]
    public void Transform_RejectsDuplicatesBeforeFilteringAndPreservesBoundaryErrors()
    {
        using var provider = BuildServices(settings: new() { ["Oem:oem-a:AllowedLocations:0"] = " mel " });
        var snapshot = Transform(provider, "oem-a", """
            {"manufacturer":"OEM-A","inventory":[
                {"sku":"DUP","warehouse":"syd","stock":1},
                {"sku":" DUP ","warehouse":" SYD ","stock":"2"},
                {"sku":"FILTER","warehouse":"SYD","stock":3},
                {"sku":"KEEP","warehouse":"MEL","stock":4}
            ]}
            """);

        Assert.Collection(snapshot.Rows,
            row => AssertDuplicate(row),
            row =>
            {
                AssertWireError(row, "stock");
                AssertDuplicate(row);
            },
            row =>
            {
                Assert.True(row.IsFiltered);
                Assert.Equal("FILTER", Assert.IsType<InventoryItem>(row.Item).Sku);
            },
            row => Assert.False(row.IsFiltered));
    }

    [Fact]
    public void Resolver_SelectsBothRegisteredAdaptersAndRejectsUnknownCodes()
    {
        using var provider = BuildServices();
        var resolver = provider.GetRequiredService<IOemInventoryAdapterResolver>();
        Assert.Equal("oem-a", resolver.Resolve(" OEM-A ").PartnerCode);
        Assert.Equal("oem-b", resolver.Resolve("oem-b").PartnerCode);
        Assert.Throws<KeyNotFoundException>(() => resolver.Resolve("oem-c"));
    }

    [Fact]
    public void Configuration_RejectsAnInsecureEndpoint()
    {
        using var provider = BuildServices(settings: new() { ["Oem:oem-b:Endpoint"] = "http://oem-b.example.test/inventory" });
        Assert.Throws<OptionsValidationException>(() => Resolve(provider, "oem-b"));
    }

    [Theory]
    [InlineData(429, OemFailureKind.Throttled)]
    [InlineData(500, OemFailureKind.UpstreamError)]
    [InlineData(206, OemFailureKind.UpstreamError)]
    [InlineData(302, OemFailureKind.UpstreamError)]
    public async Task Fetch_PreservesUpstreamStatusAndDoesNotRetry(int status, OemFailureKind kind)
    {
        var handler = new StubHandler((_, _) =>
        {
            var response = new HttpResponseMessage((HttpStatusCode)status);
            if (status == 429)
            {
                response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(3));
            }
            return Task.FromResult(response);
        });
        using var provider = BuildServices("oem-b", handler);
        var failure = await Assert.ThrowsAsync<OemInventoryException>(
            () => Resolve(provider, "oem-b").FetchAsync(CancellationToken.None));

        Assert.Equal(kind, failure.Kind);
        Assert.Equal(status, failure.UpstreamStatusCode);
        Assert.Equal(status == 429 ? TimeSpan.FromSeconds(3) : null, failure.RetryAfterDelay);
        Assert.Equal(1, handler.Requests);
    }

    [Fact]
    public async Task Fetch_ClassifiesConnectionFailure()
    {
        var handler = new StubHandler((_, _) => throw new HttpRequestException("Connection failed"));
        using var provider = BuildServices("oem-a", handler);

        var failure = await Assert.ThrowsAsync<OemInventoryException>(
            () => Resolve(provider, "oem-a").FetchAsync(CancellationToken.None));

        Assert.Equal(OemFailureKind.ConnectionFailure, failure.Kind);
        Assert.Equal(1, handler.Requests);
    }

    [Fact]
    public async Task Fetch_PreservesDateBasedRetryAfter()
    {
        var retryAt = ObservedAt.AddMinutes(1);
        using var provider = BuildServices("oem-a", new StubHandler((_, _) =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            response.Headers.RetryAfter = new RetryConditionHeaderValue(retryAt);
            return Task.FromResult(response);
        }));

        var failure = await Assert.ThrowsAsync<OemInventoryException>(
            () => Resolve(provider, "oem-a").FetchAsync(CancellationToken.None));

        Assert.Equal(retryAt, failure.RetryAfterDate);
        Assert.Null(failure.RetryAfterDelay);
    }

    [Fact]
    public async Task Fetch_ClassifiesDeadlineWhileReadingBody()
    {
        var stream = new BlockingStream();
        using var provider = BuildServices("oem-a", new StubHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StreamContent(stream)
            })), new() { ["Oem:oem-a:RequestTimeout"] = "00:00:00.250" });

        var failure = await Assert.ThrowsAsync<OemInventoryException>(
            () => Resolve(provider, "oem-a").FetchAsync(CancellationToken.None));

        Assert.Equal(OemFailureKind.Timeout, failure.Kind);
        Assert.True(stream.ReadStarted);
    }

    [Fact]
    public async Task Fetch_PropagatesCallerCancellationToInFlightRequest()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new StubHandler(async (_, token) =>
        {
            entered.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var provider = BuildServices("oem-a", handler);
        using var cancellation = new CancellationTokenSource();

        var operation = Resolve(provider, "oem-a").FetchAsync(cancellation.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        cancellation.Cancel();

        var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => operation.WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.Equal(cancellation.Token, failure.CancellationToken);
    }

    [Fact]
    public async Task Fetch_EnforcesSizeLimitWhileStreamingWithoutAContentLength()
    {
        using var provider = BuildServices("oem-a", new StubHandler((_, _) =>
        {
            // A nonseekable wrapper keeps HttpContent from deriving Content-Length.
            var content = new StreamContent(new NonSeekableStream(new MemoryStream(new byte[5 * 1024 * 1024 + 1])));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }));

        var failure = await Assert.ThrowsAsync<OemInventoryException>(
            () => Resolve(provider, "oem-a").FetchAsync(CancellationToken.None));
        Assert.Equal(OemFailureKind.PayloadTooLarge, failure.Kind);
    }

    [Fact]
    public void Transform_RejectsACollectionOverTheRowLimit()
    {
        using var provider = BuildServices();
        var rows = string.Join(',', Enumerable.Repeat("{}", 10_001));
        var exception = Assert.Throws<OemInventoryException>(() =>
            Transform(provider, "oem-a", $$"""{"manufacturer":"OEM-A","inventory":[{{rows}}]}"""));
        Assert.Equal(OemFailureKind.PayloadTooLarge, exception.Kind);
    }

    private static OemInventorySnapshot Transform(ServiceProvider provider, string partner, string json) =>
        Resolve(provider, partner).Transform(new OemInventoryPayload(Encoding.UTF8.GetBytes(json), ObservedAt,
            "application/json"), CancellationToken.None);

    private static IOemInventoryAdapter Resolve(ServiceProvider provider, string partner) =>
        provider.GetRequiredService<IOemInventoryAdapterResolver>().Resolve(partner);

    private static ServiceProvider BuildServices(string? partner = null, StubHandler? handler = null,
        Dictionary<string, string?>? settings = null)
    {
        var values = new Dictionary<string, string?>
        {
            ["Oem:oem-a:Endpoint"] = "https://oem-a.example.test/inventory",
            ["Oem:oem-b:Endpoint"] = "https://oem-b.example.test/inventory",
            // These adapter tests exercise individual outcomes. OemResilienceTests covers the default retry path.
            ["Oem:oem-a:MaxRetryAttempts"] = "0",
            ["Oem:oem-b:MaxRetryAttempts"] = "0"
        };
        foreach (var entry in settings ?? [])
        {
            values[entry.Key] = entry.Value;
        }

        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(new FixedClock());
        services.AddOemInventoryAdapters(new ConfigurationBuilder().AddInMemoryCollection(values).Build().GetSection("Oem"));
        if (handler is not null)
        {
            services.AddHttpClient(partner!).ConfigurePrimaryHttpMessageHandler(() => handler);
        }

        return services.BuildServiceProvider();
    }

    private static HttpResponseMessage JsonResponse(byte[] bytes)
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
        response.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        return response;
    }

    private static void AssertItem(OemInventoryRowResult row, InventoryKey key, int quantity, string description,
        decimal price)
    {
        Assert.Empty(row.WireErrors);
        Assert.Empty(row.ValidationErrors);
        Assert.False(row.IsFiltered);
        var item = Assert.IsType<InventoryItem>(row.Item);
        Assert.Equal(key, item.Key);
        Assert.Equal(quantity, item.AvailableQuantity);
        Assert.Equal(description, item.Description);
        Assert.Equal(price, item.UnitPrice);
        Assert.Equal("AUD", item.CurrencyCode);
        Assert.Null(item.SourceUpdatedAtUtc);
    }

    private static void AssertWireError(OemInventoryRowResult row, string field)
    {
        Assert.Null(row.Item);
        Assert.Contains(row.WireErrors, error => error.Field == field);
    }

    private static void AssertDuplicate(OemInventoryRowResult row)
    {
        Assert.Null(row.Item);
        Assert.False(row.IsFiltered);
        Assert.Contains(InventoryValidationCode.DuplicateInventoryKey, row.ValidationErrors);
    }

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        public int Requests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            return send(request, cancellationToken);
        }
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => ObservedAt;
    }

    private class NonSeekableStream(Stream? source = null) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            source!.ReadAsync(buffer, cancellationToken);
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                source?.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    private sealed class BlockingStream : NonSeekableStream
    {
        public bool ReadStarted { get; private set; }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            ReadStarted = true;
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return 0;
        }
    }
}
