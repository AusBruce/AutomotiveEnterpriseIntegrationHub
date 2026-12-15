using System.Text.Json;
using System.Text.Json.Serialization;
using AEIH.Core.Inventory;

namespace AEIH.Infrastructure.Oem;

internal sealed class OemAInventoryAdapter(
    IHttpClientFactory clientFactory, OemInventoryOptions options, TimeProvider clock)
    : OemInventoryAdapter("oem-a", clientFactory, options, clock)
{
    protected override (JsonElement Identity, JsonElement Rows) ReadEnvelope(JsonElement root)
    {
        var envelope = root.Deserialize<Envelope>()!;
        return (envelope.Manufacturer, envelope.Inventory);
    }

    protected override InventoryItemInput MapRow(JsonElement row, OemRowReader reader)
    {
        var value = row.Deserialize<StockRow>()!;
        return new InventoryItemInput(
            PartnerCode,
            reader.ReadString(value.Sku, "sku"),
            reader.ReadString(value.Warehouse, "warehouse"),
            reader.ReadQuantity(value.Stock, "stock"),
            reader.ReadString(value.Description, "description"),
            reader.ReadPrice(value.UnitPrice, "unit_price"),
            reader.ReadString(value.Currency, "currency"),
            SourceUpdatedAt: null);
    }

    private sealed record Envelope(
        [property: JsonPropertyName("manufacturer")] JsonElement Manufacturer,
        [property: JsonPropertyName("inventory")] JsonElement Inventory);

    private sealed record StockRow(
        [property: JsonPropertyName("sku")] JsonElement Sku,
        [property: JsonPropertyName("warehouse")] JsonElement Warehouse,
        [property: JsonPropertyName("stock")] JsonElement Stock,
        [property: JsonPropertyName("description")] JsonElement Description,
        [property: JsonPropertyName("unit_price")] JsonElement UnitPrice,
        [property: JsonPropertyName("currency")] JsonElement Currency);
}
