using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AEIH.MockErp.Api.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace AEIH.MockErp.Tests;

public sealed partial class InventoryHttpTests : IDisposable
{
    private const string Inventory = "/api/v1/supplier-inventory";
    private const string Suppliers = "/api/v1/suppliers";
    private const string Deliveries = "/api/v1/deliveries/";
    private const string Original = "41024c4d-874b-4c7c-8712-92d599cef89e";
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("aeih-http-");
    private readonly string _token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    private string FilePath => Path.Combine(_root.FullName, "erp.db");

    private WebApplicationFactory<MockErpDbContext> Host(string partner = "oem-a", string permission = "read",
        bool both = true) => new WebApplicationFactory<MockErpDbContext>().WithWebHostBuilder(builder =>
    {
        builder.UseEnvironment("Development").UseSetting("Erp:DatabasePath", FilePath)
            .UseSetting("Erp:Token", _token).UseSetting("Erp:Partners:0", partner)
            .UseSetting("Erp:Permissions:0", permission);
        builder.UseSetting("Erp:Partners:1", partner)
            .UseSetting("Erp:Permissions:1", both ? "write" : permission);
        builder.ConfigureLogging(logging => logging.ClearProviders());
    });

    private HttpClient Client(WebApplicationFactory<MockErpDbContext> host)
    {
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        return client;
    }

    public void Dispose() => _root.Delete(true);

    private SqliteConnection Connect()
    {
        var connection = new SqliteConnection(ErpDatabase.ConnectionString(FilePath));
        connection.Open();
        return connection;
    }

    private sealed record Batch(Guid Id, string Body);

    private static object Row(int availableQuantity, string sku = "BRK-001", string warehouseCode = "MEL") =>
        new { sku, warehouseCode, availableQuantity };

    private static Batch Make(int hour, object[] items, string partner = "oem-a", Guid? sync = null)
    {
        var id = Guid.NewGuid();
        return new Batch(id, JsonSerializer.Serialize(new
        {
            schemaVersion = 1, deliveryId = id, syncId = sync ?? Guid.NewGuid(), partnerCode = partner,
            observedAtUtc = $"2026-12-17T{hour:D2}:00:00Z", items
        }));
    }

    private static async Task<JsonElement> Read(HttpResponseMessage response, int expected = 200)
    {
        using (response)
        {
            Assert.Equal(expected, (int)response.StatusCode);
            var body = await response.Content.ReadAsStringAsync();
            return JsonSerializer.Deserialize<JsonElement>(body);
        }
    }

    private static async Task<JsonElement> Get(HttpClient client, string path, int expected = 200) =>
        await Read(await client.GetAsync(path), expected);

    private static async Task<JsonElement> Post(HttpClient client, Batch batch, int expected = 200,
        string? key = null, string? correlation = Original, string media = "application/json")
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Inventory + "/batches")
        {
            Content = new StringContent(batch.Body, Encoding.UTF8, media)
        };
        if (correlation != null) request.Headers.Add("X-Correlation-ID", correlation);
        if (key != "") request.Headers.Add("Idempotency-Key", key ?? batch.Id.ToString());
        var response = await client.SendAsync(request);
        if (correlation != null)
            Assert.Equal(correlation, response.Headers.GetValues("X-Correlation-ID").Single());
        return await Read(response, expected);
    }

    [Fact]
    public async Task AbsoluteUpdateRetainsExactOptionalFieldsAcrossHostRestart()
    {
        var newer = Make(11, [Row(50)]);
        long id;
        string receipt;
        using (var host = Host())
        using (var client = Client(host))
        {
            var initial = Make(10, [new { sku = "BRK-001", warehouseCode = "mel", availableQuantity = 30,
                description = " Brake Pad ", unitPrice = decimal.MaxValue, currencyCode = "aud" }]);
            Assert.Equal(1, (await Post(client, initial)).GetProperty("inserted").GetInt32());
            var before = (await Get(client, Inventory)).GetProperty("items")[0];
            id = before.GetProperty("inventoryId").GetInt64();
            Assert.Equal(30, before.GetProperty("availableQuantity").GetInt32());

            var result = await Post(client, newer);
            Assert.Equal(1, result.GetProperty("updated").GetInt32());
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(newer.Body))),
                result.GetProperty("payloadHash").GetString());
            receipt = result.GetRawText();
        }

        using var restarted = Host();
        using var next = Client(restarted);
        var item = await Get(next, $"{Inventory}/{id}");
        Assert.Equal(50, item.GetProperty("availableQuantity").GetInt32());
        Assert.Equal("Brake Pad", item.GetProperty("description").GetString());
        Assert.Equal("AUD", item.GetProperty("currencyCode").GetString());
        Assert.Equal(decimal.MaxValue, item.GetProperty("unitPrice").GetDecimal());
        Assert.Equal("79228162514264337593543950335", item.GetProperty("unitPriceText").GetString());
        Assert.Equal(receipt, (await Get(next, Deliveries + newer.Id)).GetRawText());
        Assert.Equal(receipt, (await Post(next, newer, correlation: Guid.NewGuid().ToString())).GetRawText());
    }

    [Fact]
    public async Task ReuseOfBodyWithDifferentWhitespaceOrPartnerSyncWithNewIdConflicts()
    {
        using var host = Host();
        using var client = Client(host);
        var sync = Guid.NewGuid();
        var first = Make(10, [Row(30)], sync: sync);
        var saved = await Post(client, first);

        var conflict = await Post(client, first with { Body = first.Body + " " }, 409);
        Assert.Equal("idempotency_conflict", conflict.GetProperty("code").GetString());
        await Post(client, Make(11, [Row(50)], sync: sync), 409);
        Assert.Equal(saved.GetRawText(), (await Get(client, Deliveries + first.Id)).GetRawText());
        Assert.Equal(30, (await Get(client, Inventory)).GetProperty("items")[0].GetProperty("availableQuantity").GetInt32());
    }

    [Fact]
    public async Task NewerEquivalentAdvancesWatermarkAndConflictingTieRejectsAllRows()
    {
        using var host = Host();
        using var client = Client(host);
        await Post(client, Make(10, [Row(30)]));
        var equivalent = await Post(client, Make(12, [Row(30)]));
        Assert.Equal(1, equivalent.GetProperty("unchanged").GetInt32());
        var mixed = await Post(client, Make(11, [Row(35), Row(0, "NEW")]));
        Assert.Equal(1, mixed.GetProperty("stale").GetInt32());
        Assert.Equal(1, mixed.GetProperty("inserted").GetInt32());
        Assert.Equal(1, (await Post(client, Make(12, [Row(30)]))).GetProperty("unchanged").GetInt32());

        var invalid = Make(12, [Row(99, "NEW"), Row(50)]);
        var error = await Post(client, invalid, 409);
        Assert.Equal("inventory_version_conflict", error.GetProperty("code").GetString());
        await Get(client, Deliveries + invalid.Id, 404);
        var rows = (await Get(client, Inventory)).GetProperty("items");
        Assert.Equal(30, rows[0].GetProperty("availableQuantity").GetInt32());
        Assert.Equal(12, rows[0].GetProperty("observedAtUtc").GetDateTime().Hour);
        Assert.Equal(0, rows[1].GetProperty("availableQuantity").GetInt32());
    }

    [Theory]
    [InlineData("negative", 422)]
    [InlineData("duplicate", 422)]
    [InlineData("missing", 422)]
    [InlineData("empty", 422)]
    [InlineData("unpaired", 422)]
    [InlineData("precision", 422)]
    [InlineData("badTime", 422)]
    [InlineData("unknown", 400)]
    [InlineData("string", 400)]
    [InlineData("duplicateProperty", 400)]
    [InlineData("malformed", 400)]
    public async Task InvalidBatchWritesNothing(string scenario, int status)
    {
        using var host = Host();
        using var client = Client(host);
        var batch = Make(10, [Row(30), Row(42, "OTHER")]);
        var body = scenario switch
        {
            "negative" => batch.Body.Replace(":42", ":-1"),
            "duplicate" => batch.Body.Replace("OTHER", " BRK-001 "),
            "missing" => batch.Body.Replace(",\"availableQuantity\":42", ""),
            "empty" => batch.Body[..batch.Body.IndexOf('[')] + "[]}",
            "unpaired" => batch.Body.Replace(":42", ":42,\"unitPrice\":0"),
            "precision" => batch.Body.Replace(":42", ":42,\"unitPrice\":1e-29,\"currencyCode\":\"AUD\""),
            "badTime" => batch.Body.Replace("00Z", "00+01:00"),
            "unknown" => batch.Body.Replace(":42", ":42,\"other\":0"),
            "string" => batch.Body.Replace(":42", ":\"42\""),
            "duplicateProperty" => batch.Body.Replace(":42", ":42,\"availableQuantity\":42"),
            _ => "{"
        };
        await Post(client, batch with { Body = body }, status);
        Assert.Equal(0, (await Get(client, Inventory)).GetProperty("totalCount").GetInt32());
        await Get(client, Deliveries + batch.Id, 404);
    }

    [Fact]
    public async Task HeadersAndMediaTypeAreMandatory()
    {
        using var host = Host();
        using var client = Client(host);
        var batch = Make(10, [Row(0)]);
        await Post(client, batch, 400, key: "");
        await Post(client, batch, 400, key: Guid.NewGuid().ToString());
        await Post(client, batch, 400, correlation: null);
        await Post(client, batch, 415, media: "text/plain");
    }

    [Fact]
    public async Task DatabaseTriggerFailureRollsBackReceiptAndRows()
    {
        using var host = Host();
        using var client = Client(host);
        await Post(client, Make(10, [Row(30)]));
        using var connection = Connect();
        using var command = connection.CreateCommand();
        command.CommandText = "CREATE TRIGGER stop BEFORE UPDATE ON SupplierInventory BEGIN SELECT RAISE(ABORT,'synthetic fault'); END;";
        await command.ExecuteNonQueryAsync();

        var batch = Make(11, [Row(50), Row(60, "NEW")]);
        var error = await Post(client, batch, 500);
        Assert.DoesNotContain("synthetic fault", error.GetRawText());
        await Get(client, Deliveries + batch.Id, 404);
        var items = (await Get(client, Inventory)).GetProperty("items");
        Assert.Equal(1, items.GetArrayLength());
        Assert.Equal(30, items[0].GetProperty("availableQuantity").GetInt32());
    }

    [Fact]
    public async Task IndependentHostsSerializeDuplicatesAndCompetingObservations()
    {
        using var one = Host();
        using var two = Host();
        using var a = Client(one);
        using var b = Client(two);
        var batch = Make(10, [Row(30)]);

        var pair = await Task.WhenAll(Post(a, batch), Post(b, batch));
        Assert.Equal(pair[0].GetRawText(), pair[1].GetRawText());
        await Task.WhenAll(Post(a, Make(12, [Row(50)])), Post(b, Make(11, [Row(20)])));
        var page = await Get(b, Inventory);
        Assert.Equal(1, page.GetProperty("totalCount").GetInt32());
        Assert.Equal(50, page.GetProperty("items")[0].GetProperty("availableQuantity").GetInt32());
    }

    [Fact]
    public async Task ExternalWriteLockReturnsBounded503AndAllowsRetry()
    {
        using var host = Host();
        using var client = Client(host);
        var batch = Make(10, [Row(30)]);
        using var connection = Connect();
        using (var transaction = connection.BeginTransaction())
        {
            await Post(client, batch, 503).WaitAsync(TimeSpan.FromSeconds(6));
        }
        Assert.Equal(1, (await Post(client, batch)).GetProperty("inserted").GetInt32());
    }

    [Fact]
    public async Task QueriesAndDetailsEnforcePartnerScopeBeforeCounting()
    {
        using var b = Host("oem-b");
        using var other = Client(b);
        var hidden = Make(10, [Row(5)], "oem-b");
        await Post(other, hidden);
        var id = (await Get(other, Inventory)).GetProperty("items")[0].GetProperty("inventoryId").GetInt64();
        using var a = Host();
        using var client = Client(a);
        await Post(client, Make(11, [Row(5, "003"), Row(5, "002"), Row(4, "001"), Row(5, "004", "SYD"),
            new { sku = "part", warehouseCode = "MEL", availableQuantity = 5, description = "Filter 100%_" }]));

        var suppliers = await Get(client, Suppliers + "?search=OEM&sort=displayName");
        Assert.Equal(1, suppliers.GetProperty("totalCount").GetInt32());
        var page = await Get(client, Inventory + "?partnerCode=OEM-A&warehouseCode=mel&search=00&minQuantity=5&maxQuantity=5&sort=availableQuantity&direction=desc&pageSize=1&page=2");
        Assert.Equal(3, page.GetProperty("totalCount").GetInt32());
        Assert.Equal(3, page.GetProperty("totalPages").GetInt32());
        Assert.Equal("002", page.GetProperty("items")[0].GetProperty("sku").GetString());
        var third = await Get(client, Inventory + "?warehouseCode=mel&search=00&minQuantity=5&sort=availableQuantity&direction=desc&pageSize=1&page=3");
        Assert.Equal("part", third.GetProperty("items")[0].GetProperty("sku").GetString());
        var literal = await Get(client, Inventory + "?search=fiLter%20100%25_&sort=observedAtUtc");
        Assert.Equal(1, literal.GetProperty("totalCount").GetInt32());
        await Get(client, Inventory + "/" + id, 404);
        await Get(client, Deliveries + hidden.Id, 404);
        await Get(client, Inventory + "?partnerCode=oem-b", 403);
        await Post(client, hidden, 403);
        client.DefaultRequestHeaders.Authorization = null;
        await Get(client, Inventory, 401);
        await Get(client, Deliveries + hidden.Id, 401);
    }

    [Theory]
    [InlineData("?page=0")]
    [InlineData("?pageSize=101")]
    [InlineData("?sort=unitPrice")]
    [InlineData("?minQuantity=2&maxQuantity=1")]
    [InlineData("?page=1&page=2")]
    [InlineData("?unknown=x")]
    [InlineData("?direction=other")]
    public async Task RejectsInvalidQuery(string query)
    {
        using var host = Host();
        using var client = Client(host);
        await Get(client, Inventory + query, 400);
    }

    [Fact]
    public async Task PermissionsAndPathValidationAreIndependentOfPartnerScope()
    {
        using var read = Host(both: false);
        using var reader = Client(read);
        using var write = Host(permission: "write", both: false);
        using var writer = Client(write);
        var batch = Make(10, [Row(0)]);

        await Post(reader, batch, 403);
        await Post(writer, batch);
        foreach (var path in new[] { Suppliers, Inventory, Inventory + "/1", Deliveries + batch.Id })
            await Get(writer, path, 403);
        await Get(reader, Inventory + "/9007199254740992", 400);
        await Get(reader, Inventory + "/0", 400);
        await Get(reader, Deliveries + Guid.Empty, 400);
        await Get(reader, Suppliers + "?warehouseCode=MEL", 400);
        await Get(reader, Inventory + "/1?unexpected=1", 400);
        await Get(reader, Inventory + "?page=2147483647&pageSize=100");
        reader.DefaultRequestHeaders.Authorization = null;
        await Post(reader, batch, 401);
        await Get(reader, "/openapi/v1.json", 401);
    }

    [Fact]
    public async Task RuntimeContractCoversAllOperationsAndMatchesRequiredResponseFields()
    {
        using var host = Host();
        using var client = Client(host);
        var spec = await Get(client, "/openapi/v1.json");
        var paths = spec.GetProperty("paths");
        var schemas = spec.GetProperty("components").GetProperty("schemas");
        var batch = Make(10, [Row(0)]);
        var receipt = await Post(client, batch);
        var page = await Get(client, Inventory);
        var suppliers = await Get(client, Suppliers);

        foreach (var path in new[] { "/api/v1/health", Suppliers, Inventory, Inventory + "/{id}", Deliveries + "{deliveryId}" })
            Assert.True(paths.GetProperty(path).TryGetProperty("get", out _));
        Assert.True(paths.GetProperty(Inventory + "/batches").TryGetProperty("post", out _));
        foreach (var (name, payload) in new[] { ("Receipt", receipt), ("InventoryPage", page),
            ("InventoryItem", page.GetProperty("items")[0]), ("SupplierPage", suppliers),
            ("Supplier", suppliers.GetProperty("items")[0]) })
        {
            var required = schemas.GetProperty(name).GetProperty("required").EnumerateArray().Select(v => v.GetString());
            Assert.Equal(required.Order(), payload.EnumerateObject().Select(p => p.Name).Order());
        }
    }

    [Fact]
    public async Task OneTickAdvancesStockToZeroWithoutChangingOtherLocationsOrCaseVariants()
    {
        using var host = Host();
        using var client = Client(host);
        var first = Make(10, [Row(30, "001a"), Row(30, "001A"), Row(30, "001a", "SYD")]);
        var original = await Post(client, first);
        var next = Make(10, [new { sku = " 001a ", warehouseCode = " mel ", availableQuantity = 0,
            unitPrice = 0.0000000000000000000000000001m, currencyCode = "aud" }], "OEM-A");

        var receipt = await Post(client, next with { Body = next.Body.Replace("00Z", "00.0000001Z") });
        Assert.Equal(1, receipt.GetProperty("updated").GetInt32());
        Assert.Equal(original.GetRawText(), (await Post(client, first)).GetRawText());
        var items = (await Get(client, Inventory + "?sort=inventoryId")).GetProperty("items");
        Assert.Equal(3, items.GetArrayLength());
        Assert.Equal("001a", items[0].GetProperty("sku").GetString());
        Assert.Equal(0, items[0].GetProperty("availableQuantity").GetInt32());
        Assert.Equal("0.0000000000000000000000000001", items[0].GetProperty("unitPriceText").GetString());
        Assert.Equal(30, items[1].GetProperty("availableQuantity").GetInt32());
        Assert.Equal(30, items[2].GetProperty("availableQuantity").GetInt32());
    }

    [Theory]
    [InlineData("1.0", 422)]
    [InlineData("1e1", 422)]
    [InlineData("2147483648", 422)]
    [InlineData("true", 400)]
    [InlineData("null", 422)]
    public async Task QuantityIsARequiredIntegerToken(string value, int status)
    {
        using var host = Host();
        using var client = Client(host);
        var batch = Make(10, [Row(42)]);

        await Post(client, batch with { Body = batch.Body.Replace(":42", ":" + value) }, status);
        await Get(client, Deliveries + batch.Id, 404);
    }

    [Fact]
    public async Task StrictHeadersAndGetShapesRejectMalformedInput()
    {
        using var host = Host();
        using var client = Client(host);
        await Get(client, "/api/v1/health?unexpected=1", 400);
        using var get = new HttpRequestMessage(HttpMethod.Get, Suppliers) { Content = new StringContent("{}") };
        await Read(await client.SendAsync(get), 400);
        client.DefaultRequestHeaders.Add("X-Correlation-ID", " " + Original + " ");
        var invalid = await Get(client, Inventory, 400);
        Assert.NotEqual(Original, invalid.GetProperty("correlationId").GetString());
    }

    [Fact]
    public async Task TooManyRowsOrOversizeBodyCannotCommit()
    {
        using var host = Host();
        using var client = Client(host);
        var batch = Make(10, Enumerable.Range(1, 10001).Select(i => Row(0, i.ToString())).ToArray());

        await Post(client, batch, 422);
        await Post(client, batch with { Body = new string(' ', 32 * 1024 * 1024 + 1) }, 413);
        await Get(client, Deliveries + batch.Id, 404);
    }

    [Theory]
    [InlineData("1e-28", "0.0000000000000000000000000001")]
    [InlineData("24.50000", "24.5")]
    [InlineData("0.000", "0")]
    [InlineData("79228162514264337593543950336", null)]
    [InlineData("7.92281625142643375935439503351", null)]
    [InlineData("-0.00001", null)]
    public async Task ExactJsonPriceIsNeverRounded(string number, string? expected)
    {
        using var host = Host();
        using var client = Client(host);
        var batch = Make(10, [new { sku = "001", warehouseCode = "mel", availableQuantity = 5,
            unitPrice = 12345, currencyCode = "aud" }]);

        await Post(client, batch with { Body = batch.Body.Replace(":12345", ":" + number) }, expected == null ? 422 : 200);
        var items = (await Get(client, Inventory)).GetProperty("items");
        if (expected == null)
            Assert.Equal(0, items.GetArrayLength());
        else
            Assert.Equal(expected, items[0].GetProperty("unitPriceText").GetString());
    }

    [Fact]
    public async Task MaximumBatchCanBeReevaluatedWithAStableLastPage()
    {
        using var host = Host();
        using var client = Client(host);
        var items = Enumerable.Range(1, 10000).Select(i => Row(i, $"{i:D5}")).ToArray();

        var first = await Post(client, Make(10, items));
        var second = await Post(client, Make(10, items));
        var last = await Get(client, Inventory + "?pageSize=100&page=100&sort=availableQuantity");

        Assert.Equal(10000, first.GetProperty("inserted").GetInt32());
        Assert.Equal(10000, second.GetProperty("unchanged").GetInt32());
        Assert.Equal(10000, last.GetProperty("totalCount").GetInt32());
        Assert.Equal(10000, last.GetProperty("items")[99].GetProperty("availableQuantity").GetInt32());
    }
}
