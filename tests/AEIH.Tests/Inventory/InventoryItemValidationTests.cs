using AEIH.Core.Inventory;

namespace AEIH.Tests.Inventory;

public class InventoryItemValidationTests
{
    private static readonly InventoryItemInput ValidInput = new(
        PartnerCode: "oem-a",
        Sku: "000bRK-001",
        LocationCode: "MEL",
        AvailableQuantity: 50,
        Description: "Front Brake Pad",
        UnitPrice: 129.99m,
        CurrencyCode: "AUD",
        SourceUpdatedAt: null);

    [Fact]
    public void ValidateRow_AcceptsAValidItemAndReturnsItsCompositeKey()
    {
        var result = InventoryValidator.ValidateRow(ValidInput);

        Assert.Empty(result.Errors);
        var item = Assert.IsType<InventoryItem>(result.Item);
        Assert.Equal("oem-a", item.PartnerCode);
        Assert.Equal("000bRK-001", item.Sku);
        Assert.Equal("MEL", item.LocationCode);
        Assert.Equal(new InventoryKey("oem-a", "000bRK-001", "MEL"), item.Key);
        Assert.Equal(50, item.AvailableQuantity);
        Assert.Equal("Front Brake Pad", item.Description);
        Assert.Equal(129.99m, item.UnitPrice);
        Assert.Equal("AUD", item.CurrencyCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t ")]
    public void ValidateRow_RejectsMissingOrBlankPartnerCode(string? partnerCode)
    {
        var result = InventoryValidator.ValidateRow(ValidInput with { PartnerCode = partnerCode });

        Assert.Null(result.Item);
        Assert.Equal(InventoryValidationCode.PartnerCodeRequired, Assert.Single(result.Errors));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t ")]
    public void ValidateRow_RejectsMissingOrBlankSku(string? sku)
    {
        var result = InventoryValidator.ValidateRow(ValidInput with { Sku = sku });

        Assert.Null(result.Item);
        Assert.Equal(InventoryValidationCode.SkuRequired, Assert.Single(result.Errors));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t ")]
    public void ValidateRow_RejectsMissingOrBlankLocationCode(string? locationCode)
    {
        var result = InventoryValidator.ValidateRow(ValidInput with { LocationCode = locationCode });

        Assert.Null(result.Item);
        Assert.Equal(InventoryValidationCode.LocationCodeRequired, Assert.Single(result.Errors));
    }

    [Fact]
    public void ValidateRow_ReportsMultipleErrorsForTheSameRow()
    {
        var result = InventoryValidator.ValidateRow(ValidInput with { Sku = null, AvailableQuantity = -1 });

        Assert.Null(result.Item);
        Assert.Contains(InventoryValidationCode.SkuRequired, result.Errors);
        Assert.Contains(InventoryValidationCode.NegativeAvailableQuantity, result.Errors);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(int.MaxValue)]
    public void ValidateRow_AcceptsNonnegativeStockWithinTheIntRange(int quantity)
    {
        var result = InventoryValidator.ValidateRow(ValidInput with { AvailableQuantity = quantity });

        Assert.Empty(result.Errors);
        Assert.Equal(quantity, Assert.IsType<InventoryItem>(result.Item).AvailableQuantity);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    public void ValidateRow_RejectsNegativeStock(int quantity)
    {
        var result = InventoryValidator.ValidateRow(ValidInput with { AvailableQuantity = quantity });

        Assert.Null(result.Item);
        Assert.Equal(InventoryValidationCode.NegativeAvailableQuantity, Assert.Single(result.Errors));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("AU")]
    [InlineData("AUDD")]
    [InlineData("AU1")]
    [InlineData("A D")]
    [InlineData("ÅUD")]
    [InlineData("uſd")]
    public void ValidateRow_RejectsCurrencyCodesOtherThanThreeAsciiLetters(string currencyCode)
    {
        var result = InventoryValidator.ValidateRow(ValidInput with { CurrencyCode = currencyCode });

        Assert.Null(result.Item);
        Assert.Contains(InventoryValidationCode.InvalidCurrencyCode, result.Errors);
    }

    [Fact]
    public void ValidateRow_RejectsNegativePrice()
    {
        var result = InventoryValidator.ValidateRow(ValidInput with { UnitPrice = -0.01m });

        Assert.Null(result.Item);
        Assert.Equal(InventoryValidationCode.NegativeUnitPrice, Assert.Single(result.Errors));
    }

    [Fact]
    public void ValidateRow_AcceptsZeroPriceWithCurrency()
    {
        var result = InventoryValidator.ValidateRow(ValidInput with { UnitPrice = 0m });

        Assert.Empty(result.Errors);
        var item = Assert.IsType<InventoryItem>(result.Item);
        Assert.Equal(0m, item.UnitPrice);
        Assert.Equal("AUD", item.CurrencyCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ValidateRow_RejectsAnIncompletePriceAndCurrencyPair(bool hasPrice)
    {
        var input = hasPrice
            ? ValidInput with { CurrencyCode = null }
            : ValidInput with { UnitPrice = null };

        var result = InventoryValidator.ValidateRow(input);

        Assert.Null(result.Item);
        Assert.Equal(InventoryValidationCode.IncompletePriceCurrencyPair, Assert.Single(result.Errors));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t ")]
    public void ValidateRow_AllowsAbsentOptionalValuesAndNormalizesBlankDescription(string? description)
    {
        var input = ValidInput with { Description = description, UnitPrice = null, CurrencyCode = null };

        var result = InventoryValidator.ValidateRow(input);

        Assert.Empty(result.Errors);
        var item = Assert.IsType<InventoryItem>(result.Item);
        Assert.Null(item.Description);
        Assert.Null(item.UnitPrice);
        Assert.Null(item.CurrencyCode);
        Assert.Null(item.SourceUpdatedAtUtc);
    }

    [Fact]
    public void ValidateRow_TrimsAndNormalizesTextWhilePreservingSkuCaseAndLeadingZeroes()
    {
        var input = ValidInput with
        {
            PartnerCode = " \tOEM-A ",
            Sku = " 000bRK-001\t",
            LocationCode = " mel ",
            Description = " Front Brake Pad ",
            CurrencyCode = " aUd "
        };

        var result = InventoryValidator.ValidateRow(input);

        Assert.Empty(result.Errors);
        var item = Assert.IsType<InventoryItem>(result.Item);
        Assert.Equal("oem-a", item.PartnerCode);
        Assert.Equal("000bRK-001", item.Sku);
        Assert.Equal("MEL", item.LocationCode);
        Assert.Equal("Front Brake Pad", item.Description);
        Assert.Equal("AUD", item.CurrencyCode);
        Assert.Equal(new InventoryKey("oem-a", "000bRK-001", "MEL"), item.Key);
    }

    [Theory]
    [InlineData(11, 1, 23)]
    [InlineData(0, 2, 10)]
    [InlineData(-5, 2, 15)]
    public void ValidateRow_NormalizesSuppliedTimestampsToUtc(int sourceOffset, int expectedDay, int expectedHour)
    {
        var input = ValidInput with
        {
            SourceUpdatedAt = new DateTimeOffset(2026, 12, 2, 10, 30, 0, TimeSpan.FromHours(sourceOffset))
        };

        var result = InventoryValidator.ValidateRow(input);

        Assert.Empty(result.Errors);
        var item = Assert.IsType<InventoryItem>(result.Item);
        var timestamp = Assert.IsType<DateTimeOffset>(item.SourceUpdatedAtUtc);
        Assert.Equal(TimeSpan.Zero, timestamp.Offset);
        Assert.Equal(new DateTimeOffset(2026, 12, expectedDay, expectedHour, 30, 0, TimeSpan.Zero), timestamp);
    }
}
