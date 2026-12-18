using AEIH.MockErp.Api.Data;
using AEIH.MockErp.Api.Services;
using static AEIH.MockErp.Api.Services.InventoryService;

namespace AEIH.MockErp.Tests;

public sealed class InventoryOrderingTests
{
    private static readonly DateTimeOffset Observed = DateTimeOffset.UnixEpoch;

    private static SupplierInventory Current => new()
    {
        PartnerCode = "oem-a", Sku = "001", WarehouseCode = "MEL", AvailableQuantity = 50,
        UnitPrice = 14.00m, CurrencyCode = "AUD", Description = "Pad", ObservedAtUtc = Observed
    };

    private static InventoryInput Incoming => new("001", "MEL", 50, null, null, null, Observed.AddDays(2));

    [Theory]
    [InlineData(-1, Change.Stale)]
    [InlineData(0, Change.Same)]
    [InlineData(1, Change.Advance)]
    public void MissingFieldsRetainValuesAndOnlyObservationTicksOrderRows(int ticks, Change expected)
    {
        var change = Plan(Current, Incoming, Observed.AddTicks(ticks));

        Assert.Equal(expected, change);
    }

    [Theory]
    [InlineData("description")]
    [InlineData("price")]
    [InlineData("currency")]
    [InlineData("stock")]
    public void ChangedEffectiveValuesRequireNewerObservation(string field)
    {
        var item = field switch
        {
            "description" => Incoming with { Description = "Different" },
            "price" => Incoming with { UnitPrice = 0, CurrencyCode = "AUD" },
            "currency" => Incoming with { UnitPrice = 14, CurrencyCode = "USD" },
            _ => Incoming with { AvailableQuantity = 0 }
        };

        Assert.Throws<InventoryConflict>(() => Plan(Current, item, Observed));
        Assert.Equal(Change.Update, Plan(Current, item, Observed.AddTicks(1)));
        Assert.Equal(Change.Stale, Plan(Current, item, Observed.AddTicks(-1)));
    }
}
