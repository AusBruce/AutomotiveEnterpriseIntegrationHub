using System.Text.Json;
using System.Text.Json.Serialization;
using AEIH.Core.Inventory;

namespace AEIH.Infrastructure.Oem;

internal sealed class OemBInventoryAdapter(
    IHttpClientFactory clientFactory, OemInventoryOptions options, TimeProvider clock)
    : OemInventoryAdapter("oem-b", clientFactory, options, clock)
{
    protected override (JsonElement Identity, JsonElement Rows) ReadEnvelope(JsonElement root)
    {
        var envelope = root.Deserialize<Envelope>()!;
        return (envelope.SupplierCode, envelope.Products);
    }

    protected override InventoryItemInput MapRow(JsonElement row, OemRowReader reader)
    {
        var value = row.Deserialize<ProductRow>()!;
        var availability = reader.ReadObject<Availability>(value.Availability, "availability", required: true);
        var pricing = reader.ReadObject<Pricing>(value.Pricing, "pricing", required: false);

        return new InventoryItemInput(
            PartnerCode,
            reader.ReadString(value.PartNumber, "partNumber"),
            availability is null ? null : reader.ReadString(availability.LocationCode, "availability.locationCode"),
            availability is null ? 0 : reader.ReadQuantity(availability.Quantity, "availability.quantity"),
            reader.ReadString(value.PartName, "partName"),
            pricing is null ? null : reader.ReadPrice(pricing.Amount, "pricing.amount"),
            pricing is null ? null : reader.ReadString(pricing.CurrencyCode, "pricing.currencyCode"),
            SourceUpdatedAt: null);
    }

    private sealed record Envelope(
        [property: JsonPropertyName("supplierCode")] JsonElement SupplierCode,
        [property: JsonPropertyName("products")] JsonElement Products);

    private sealed record ProductRow(
        [property: JsonPropertyName("partNumber")] JsonElement PartNumber,
        [property: JsonPropertyName("partName")] JsonElement PartName,
        [property: JsonPropertyName("availability")] JsonElement Availability,
        [property: JsonPropertyName("pricing")] JsonElement Pricing);

    private sealed record Availability(
        [property: JsonPropertyName("quantity")] JsonElement Quantity,
        [property: JsonPropertyName("locationCode")] JsonElement LocationCode);

    private sealed record Pricing(
        [property: JsonPropertyName("amount")] JsonElement Amount,
        [property: JsonPropertyName("currencyCode")] JsonElement CurrencyCode);
}
