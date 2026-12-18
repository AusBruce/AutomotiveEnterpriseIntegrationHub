using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AEIH.Core.Integration;
using AEIH.Core.Inventory;

namespace AEIH.Infrastructure.Erp;

internal sealed class FrozenErpBatch : IFrozenErpBatch
{
    private const int MaxBytes = 32 * 1024 * 1024;
    private readonly byte[] _body;

    public Guid DeliveryId { get; }
    public Guid SyncId { get; }
    public Guid CorrelationId { get; }
    public string PartnerCode { get; }
    public int Accepted { get; }
    public string PayloadHash { get; }
    public byte[] CopyBody() => (byte[])_body.Clone();

    private sealed record BatchDto(int SchemaVersion, Guid DeliveryId, Guid SyncId, string PartnerCode,
        DateTime ObservedAtUtc, ItemDto[] Items);

    private sealed record ItemDto(string Sku, string WarehouseCode, int AvailableQuantity,
        string? Description, decimal? UnitPrice, string? CurrencyCode, DateTime? SourceUpdatedAtUtc);

    public FrozenErpBatch(VerifiedInventorySnapshot snapshot, Guid deliveryId)
    {
        DeliveryId = deliveryId;
        SyncId = snapshot.Identity.SyncId;
        CorrelationId = snapshot.Identity.CorrelationId;
        PartnerCode = snapshot.Identity.PartnerCode;
        Accepted = snapshot.Snapshot.Counts.Accepted;
        var observed = snapshot.Snapshot.ObservedAtUtc;
        if (deliveryId == Guid.Empty || SyncId == Guid.Empty || Accepted is < 1 or > 10000 ||
            Accepted != snapshot.Items.Count || string.IsNullOrEmpty(PartnerCode) || PartnerCode.Length > 64 ||
            InventorySyncRequest.NormalizePartnerCode(PartnerCode) != PartnerCode ||
            observed == default || observed.Offset != TimeSpan.Zero ||
            !observed.EqualsExact(snapshot.Archive.ObservedAtUtc))
            throw new ErpMappingException();

        var items = new ItemDto[Accepted];
        var keys = new HashSet<InventoryKey>();
        for (var index = 0; index < items.Length; index++)
        {
            var row = snapshot.Items[index];
            if (row == null || row.PartnerCode != PartnerCode || !keys.Add(row.Key) ||
                !ValidText(row.Sku, 128) || !ValidText(row.LocationCode, 64) ||
                row.Description != null && !ValidText(row.Description, 512) ||
                row.SourceUpdatedAtUtc is { } source && source.Offset != TimeSpan.Zero)
                throw new ErpMappingException();

            // Reject any row that would require normalisation or lose information.
            var validated = InventoryValidator.ValidateRow(new InventoryItemInput(row.PartnerCode, row.Sku,
                row.LocationCode, row.AvailableQuantity, row.Description, row.UnitPrice, row.CurrencyCode,
                row.SourceUpdatedAtUtc));
            if (validated.Item != row)
                throw new ErpMappingException();

            items[index] = new ItemDto(row.Sku, row.LocationCode, row.AvailableQuantity, row.Description,
                row.UnitPrice, row.CurrencyCode, row.SourceUpdatedAtUtc?.UtcDateTime);
        }

        var batch = new BatchDto(1, DeliveryId, SyncId, PartnerCode, observed.UtcDateTime, items);
        using var buffer = new BatchBuffer();
        JsonSerializer.Serialize(buffer, batch, JsonSerializerOptions.Web);
        _body = buffer.ToArray();
        PayloadHash = Convert.ToHexStringLower(SHA256.HashData(_body));
    }

    private static bool ValidText(string value, int limit)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Contains('\0'))
            return false;
        for (int i = 0; i < value.Length;)
        {
            if (--limit < 0 || !Rune.TryGetRuneAt(value, i, out var rune))
                return false;
            i += rune.Utf16SequenceLength;
        }
        return true;
    }

    private sealed class BatchBuffer : MemoryStream
    {
        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (Length + buffer.Length > MaxBytes)
                throw new ErpMappingException();
            base.Write(buffer);
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            if (Length + count > MaxBytes)
                throw new ErpMappingException();
            base.Write(buffer, offset, count);
        }
    }
}
