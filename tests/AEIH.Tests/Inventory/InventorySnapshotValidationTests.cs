using AEIH.Core.Inventory;

namespace AEIH.Tests.Inventory;

public class InventorySnapshotValidationTests
{
    private static readonly InventoryItemInput ValidInput = new(
        PartnerCode: "oem-a",
        Sku: "000BRK-001",
        LocationCode: "MEL",
        AvailableQuantity: 50,
        Description: null,
        UnitPrice: null,
        CurrencyCode: null,
        SourceUpdatedAt: null);

    [Fact]
    public void ValidateSnapshot_AcceptsAnEmptySnapshot()
    {
        var results = InventoryValidator.ValidateSnapshot(Array.Empty<InventoryItemInput>());

        Assert.Empty(results);
    }

    [Fact]
    public void ValidateSnapshot_RejectsInvalidRowsIndependentlyAndKeepsInputOrder()
    {
        var results = InventoryValidator.ValidateSnapshot(new[]
        {
            ValidInput,
            ValidInput with { Sku = null },
            ValidInput with { Sku = "FLT-002" }
        });

        Assert.Collection(results,
            first =>
            {
                Assert.Empty(first.Errors);
                Assert.Equal("000BRK-001", Assert.IsType<InventoryItem>(first.Item).Sku);
            },
            second =>
            {
                Assert.Null(second.Item);
                Assert.Equal(InventoryValidationCode.SkuRequired, Assert.Single(second.Errors));
            },
            third =>
            {
                Assert.Empty(third.Errors);
                Assert.Equal("FLT-002", Assert.IsType<InventoryItem>(third.Item).Sku);
            });
    }

    [Fact]
    public void ValidateSnapshot_RejectsEveryRowSharingANormalizedKey()
    {
        var results = InventoryValidator.ValidateSnapshot(new[]
        {
            ValidInput,
            ValidInput with { Sku = "INDEPENDENT" },
            ValidInput with { PartnerCode = " OEM-A ", Sku = "\t000BRK-001 ", LocationCode = " mel " },
            ValidInput with { AvailableQuantity = 51 }
        });

        Assert.Collection(results,
            AssertDuplicate,
            second =>
            {
                Assert.Empty(second.Errors);
                Assert.Equal("INDEPENDENT", Assert.IsType<InventoryItem>(second.Item).Sku);
            },
            AssertDuplicate,
            AssertDuplicate);
    }

    [Fact]
    public void ValidateSnapshot_DetectsKeyConflictEvenWhenOneRowHasInvalidStock()
    {
        var results = InventoryValidator.ValidateSnapshot(new[]
        {
            ValidInput,
            ValidInput with { AvailableQuantity = -1 }
        });

        Assert.Collection(results,
            AssertDuplicate,
            second =>
            {
                Assert.Null(second.Item);
                Assert.Contains(InventoryValidationCode.NegativeAvailableQuantity, second.Errors);
                Assert.Contains(InventoryValidationCode.DuplicateInventoryKey, second.Errors);
            });
    }

    [Theory]
    [InlineData("oem-a", "000BRK-001", "SYD")]
    [InlineData("oem-b", "000BRK-001", "MEL")]
    [InlineData("oem-a", "000brk-001", "MEL")]
    [InlineData("oem-a", "BRK-001", "MEL")]
    public void ValidateSnapshot_AcceptsRowsThatDifferInAnyKeyComponent(
        string partnerCode, string sku, string locationCode)
    {
        var results = InventoryValidator.ValidateSnapshot(new[]
        {
            ValidInput,
            ValidInput with { PartnerCode = partnerCode, Sku = sku, LocationCode = locationCode }
        });

        Assert.Collection(results,
            first =>
            {
                Assert.Empty(first.Errors);
                var item = Assert.IsType<InventoryItem>(first.Item);
                Assert.Equal(new InventoryKey("oem-a", "000BRK-001", "MEL"), item.Key);
            },
            second =>
            {
                Assert.Empty(second.Errors);
                var item = Assert.IsType<InventoryItem>(second.Item);
                Assert.Equal(new InventoryKey(partnerCode, sku, locationCode), item.Key);
            });
    }

    private static void AssertDuplicate(InventoryRowValidationResult result)
    {
        Assert.Null(result.Item);
        Assert.Equal(InventoryValidationCode.DuplicateInventoryKey, Assert.Single(result.Errors));
    }
}
