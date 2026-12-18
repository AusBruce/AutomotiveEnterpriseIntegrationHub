using System.Text.Json;
using System.Text.Json.Nodes;
using AEIH.Core.Integration;
using AEIH.Infrastructure.Storage;

namespace AEIH.Tests.Storage;

public class SnapshotVerifierTests
{
    private static readonly DateTimeOffset Time = DateTimeOffset.UnixEpoch.AddTicks(1234567);
    private static readonly IntegrationRunIdentity Identity = new("oem-b", new string('a', 64),
        "44136fa355b3678a1146ad16f7e8649e94fb4fc21fe77e8310c060f61caaff8a",
        Guid.NewGuid(), Guid.NewGuid(), Time.AddMinutes(-1), "oem-b-v1", new string('b', 64));
    private static readonly Guid Raw = Guid.NewGuid();
    private static readonly Guid Canonical = Guid.NewGuid();
    private static readonly InventoryCounts Counts = new(1, 1, 0, 0);
    private static readonly IntegrationRun Run = new(Identity, [Raw, Canonical],
        new(Raw, new string('c', 64), Time),
        new(Canonical, new string('d', 64), new string('c', 64), Time, Counts),
        new(200, "succeeded", null, Identity.PartnerCode, Identity.SyncId, Identity.CorrelationId, Counts));

    private static JsonNode Document() => JsonSerializer.SerializeToNode(new
    {
        schemaVersion = 1, observedAtUtc = Time, counts = Counts,
        items = new[] { new { partnerCode = "oem-b", sku = "001a", locationCode = "MEL",
            availableQuantity = 0, description = "Part", unitPrice = 123.45m, currencyCode = "AUD",
            sourceUpdatedAtUtc = Time.AddDays(-1) } },
        rejections = Array.Empty<object>()
    }, JsonSerializerOptions.Web)!;

    [Fact]
    public void ChecksPinnedIdentityBeforeStorageAccess()
    {
        SnapshotVerifier.CheckIdentity(Identity);
        foreach (var invalid in new[]
        {
            Identity with { PartnerCode = "../other" },
            Identity with { IdempotencyKeyHash = "bad" },
            Identity with { RequestFingerprint = new string('0', 64) },
            Identity with { SyncId = Guid.Empty },
            Identity with { AdapterRevision = "oem-b-v2" },
            Identity with { RulesRevision = "" }
        })
            Assert.Throws<InvalidSnapshotException>(() => SnapshotVerifier.CheckIdentity(invalid));
    }

    [Theory]
    [InlineData(2, 1, 0, 0)]
    [InlineData(1, 2, -1, 0)]
    [InlineData(1, 0, 0, 1)]
    [InlineData(0, 2147483647, 2147483647, 2)]
    public void RejectsImpossibleCountsEvenWhenResultMatches(int received, int accepted, int filtered, int rejected)
    {
        var counts = new InventoryCounts(received, accepted, filtered, rejected);
        var run = Run with
        {
            Snapshot = Run.Snapshot! with { Counts = counts },
            Result = Run.Result! with { Counts = counts, Code = rejected > 0 ? "partially_succeeded" : "succeeded" }
        };
        Assert.Throws<InvalidSnapshotException>(() => SnapshotVerifier.CheckManifest(run, Identity));
    }

    [Theory]
    [InlineData("1970-01-01T00:00:00.12345678Z")]
    [InlineData("1970-01-01T00:00:00.1234567")]
    [InlineData("1970-01-01T01:00:00.1234567+01:00")]
    public void RejectsAmbiguousOrTruncatedTimestamp(string value)
    {
        var doc = Document();
        doc["observedAtUtc"] = value;
        Assert.Throws<InvalidSnapshotException>(() =>
            SnapshotVerifier.Verify(Run, Identity, new BinaryData(doc.ToJsonString()), default));
    }

    [Fact]
    public void RecoveredSnapshotReturnsOnlyCanonicalItemsWithOriginalTimes()
    {
        var result = SnapshotVerifier.Verify(Run, Identity, new BinaryData(Document().ToJsonString()), default);
        var item = Assert.Single(result.Items);
        Assert.Equal("001a", item.Sku);
        Assert.Equal(0, item.AvailableQuantity);
        Assert.Equal(123.45m, item.UnitPrice);
        Assert.Equal(Time.AddDays(-1), item.SourceUpdatedAtUtc);
        Assert.Equal(Time, result.Snapshot.ObservedAtUtc);
        Assert.Equal(Identity, result.Identity);
        Assert.Equal(Run.Archive, result.Archive);
    }

    [Theory]
    [InlineData("provisional")]
    [InlineData("failed")]
    [InlineData("status")]
    [InlineData("identity")]
    [InlineData("sync")]
    [InlineData("correlation")]
    [InlineData("revision")]
    [InlineData("rules")]
    [InlineData("rawAttempt")]
    [InlineData("snapshotAttempt")]
    [InlineData("duplicateAttempt")]
    [InlineData("link")]
    [InlineData("timestamp")]
    [InlineData("counts")]
    public void RejectsInconsistentManifest(string fault)
    {
        var result = Run.Result!;
        var run = fault switch
        {
            "provisional" => Run with { Result = null },
            "failed" => Run with { Result = result with { StatusCode = 502 } },
            "status" => Run with { Result = result with { Code = "partially_succeeded" } },
            "identity" => Run with { Identity = Identity with { PartnerCode = "oem-a" } },
            "sync" => Run with { Result = result with { SyncId = Guid.NewGuid() } },
            "correlation" => Run with { Result = result with { CorrelationId = Guid.NewGuid() } },
            "revision" => Run with { Identity = Identity with { AdapterRevision = "oem-b-v2" } },
            "rules" => Run with { Identity = Identity with { RulesRevision = new string('e', 64) } },
            "rawAttempt" => Run with { Attempts = [Canonical] },
            "snapshotAttempt" => Run with { Attempts = [Raw] },
            "duplicateAttempt" => Run with { Attempts = [Raw, Canonical, Canonical] },
            "link" => Run with { Snapshot = Run.Snapshot! with { RawSha256 = new string('f', 64) } },
            "timestamp" => Run with { Archive = Run.Archive! with { ObservedAtUtc = Time.AddTicks(1) } },
            _ => Run with { Result = result with { Counts = new(0, 0, 0, 0) } }
        };
        Assert.Throws<InvalidSnapshotException>(() => SnapshotVerifier.CheckManifest(run, Identity));
    }

    [Theory]
    [InlineData("schema")]
    [InlineData("timestamp")]
    [InlineData("missing")]
    [InlineData("wrongType")]
    [InlineData("negative")]
    [InlineData("nonCanonical")]
    [InlineData("partner")]
    [InlineData("precision")]
    [InlineData("pair")]
    [InlineData("duplicate")]
    [InlineData("counts")]
    [InlineData("rejections")]
    [InlineData("nullRow")]
    public void RejectsInvalidDocumentEvenWithConsistentReferences(string fault)
    {
        var doc = Document();
        var row = doc["items"]![0]!.AsObject();
        var run = Run;
        switch (fault)
        {
            case "schema": doc["schemaVersion"] = 2; break;
            case "timestamp": doc["observedAtUtc"] = Time.AddTicks(1); break;
            case "missing": row.Remove("availableQuantity"); break;
            case "wrongType": row["availableQuantity"] = "0"; break;
            case "negative": row["availableQuantity"] = -1; break;
            case "nonCanonical": row["locationCode"] = "mel"; break;
            case "partner": row["partnerCode"] = "oem-a"; break;
            case "precision": row["unitPrice"] = JsonNode.Parse("1e-29"); break;
            case "pair": row["currencyCode"] = null; break;
            case "duplicate":
                doc["items"]!.AsArray().Add(row.DeepClone());
                var counts = new InventoryCounts(2, 2, 0, 0);
                doc["counts"] = JsonSerializer.SerializeToNode(counts, JsonSerializerOptions.Web);
                run = Run with { Snapshot = Run.Snapshot! with { Counts = counts }, Result = Run.Result! with { Counts = counts } };
                break;
            case "counts": doc["counts"]!["filtered"] = 1; break;
            case "rejections": doc["rejections"]!.AsArray().Add(1); break;
            case "nullRow": doc["items"]![0] = null; break;
        }
        Assert.Throws<InvalidSnapshotException>(() =>
            SnapshotVerifier.Verify(run, Identity, new BinaryData(doc.ToJsonString()), default));
    }
}
