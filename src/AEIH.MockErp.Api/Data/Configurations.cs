using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AEIH.MockErp.Api.Data;

internal static class Checks
{
    public static string Text(string name, int max) =>
        $"length({name}) BETWEEN 1 AND {max} AND instr({name}, char(0)) = 0 AND {name} = trim({name})";

    public static string Instant(string name) => $"{name} BETWEEN 0 AND 3155378975999999999";

    public static string Uuid(string name, bool allowEmpty = false) =>
        $"{Text(name, 36)} AND length({name}) = 36 AND {name} GLOB '????????-????-????-????-????????????' " +
        $"AND length(replace({name}, '-', '')) = 32 AND {name} NOT GLOB '*[^0-9a-f-]*'" +
        (allowEmpty ? "" : $" AND {name} <> '{Guid.Empty:D}'");

    // Fixed width keeps binary ordering numeric. Strip insignificant zeros for the 96-bit coefficient test.
    private const string Max = "79228162514264337593543950335";
    public static readonly string Price = $"""
        length(UnitPriceDigits) = 57 AND instr(UnitPriceDigits, char(0)) = 0
        AND UnitPriceDigits NOT GLOB '*[^0-9]*'
        AND UnitPriceDigits <= '{Max}{new string('0', 28)}'
        AND (length(trim(UnitPriceDigits, '0')) < 29 OR
            (length(trim(UnitPriceDigits, '0')) = 29 AND trim(UnitPriceDigits, '0') <= '{Max}'))
        """;
}

internal sealed class SupplierConfiguration : IEntityTypeConfiguration<Supplier>
{
    public void Configure(EntityTypeBuilder<Supplier> entity)
    {
        entity.ToTable("Suppliers", table =>
        {
            table.HasCheckConstraint("CK_Supplier_Code", Checks.Text("PartnerCode", 64) +
                " AND PartnerCode NOT GLOB '*[^a-z0-9-]*'");
            table.HasCheckConstraint("CK_Supplier_Name", Checks.Text("DisplayName", 128));
            table.HasCheckConstraint("CK_Supplier_Time", Checks.Instant("CreatedAtUtc"));
        });
        entity.HasKey(x => x.PartnerCode);
        entity.HasIndex(x => new { x.DisplayName, x.PartnerCode });
        entity.HasData(
            new Supplier { PartnerCode = "oem-a", DisplayName = "OEM-A", CreatedAtUtc = DateTimeOffset.UnixEpoch },
            new Supplier { PartnerCode = "oem-b", DisplayName = "OEM-B", CreatedAtUtc = DateTimeOffset.UnixEpoch });
    }
}

internal sealed class ReceiptConfiguration : IEntityTypeConfiguration<DeliveryReceipt>
{
    public void Configure(EntityTypeBuilder<DeliveryReceipt> entity)
    {
        entity.ToTable("DeliveryReceipts", table =>
        {
            table.HasCheckConstraint("CK_Receipt_Id", Checks.Uuid("DeliveryId"));
            table.HasCheckConstraint("CK_Receipt_Sync", Checks.Uuid("SyncId"));
            table.HasCheckConstraint("CK_Receipt_Correlation", Checks.Uuid("CorrelationId", allowEmpty: true));
            table.HasCheckConstraint("CK_Receipt_Hash",
                "length(PayloadHash) = 64 AND instr(PayloadHash, char(0)) = 0 AND PayloadHash NOT GLOB '*[^a-f0-9]*'");
            table.HasCheckConstraint("CK_Receipt_Status", "Status = 'completed'");
            table.HasCheckConstraint("CK_Receipt_Time", Checks.Instant("CompletedAtUtc"));
            table.HasCheckConstraint("CK_Receipt_Counts", """
                Received BETWEEN 1 AND 10000 AND Inserted BETWEEN 0 AND Received
                AND Updated BETWEEN 0 AND Received AND Unchanged BETWEEN 0 AND Received
                AND Stale BETWEEN 0 AND Received AND Received = Inserted + Updated + Unchanged + Stale
                """);
        });
        entity.HasKey(x => x.DeliveryId);
        entity.Property(x => x.DeliveryId).ValueGeneratedNever();
        entity.HasOne<Supplier>().WithMany().HasForeignKey(x => x.PartnerCode).OnDelete(DeleteBehavior.Restrict);
        entity.HasIndex(x => new { x.PartnerCode, x.SyncId }).IsUnique();
        entity.HasAlternateKey(x => new { x.PartnerCode, x.SyncId, x.DeliveryId });
        entity.HasIndex(x => new { x.PartnerCode, x.CompletedAtUtc, x.DeliveryId });
    }
}

internal sealed class InventoryConfiguration : IEntityTypeConfiguration<SupplierInventory>
{
    public void Configure(EntityTypeBuilder<SupplierInventory> entity)
    {
        entity.ToTable("SupplierInventory", table =>
        {
            table.HasCheckConstraint("CK_Inventory_Id", "InventoryId BETWEEN 1 AND 9007199254740991");
            table.HasCheckConstraint("CK_Inventory_Sku", Checks.Text("Sku", 128));
            table.HasCheckConstraint("CK_Inventory_Warehouse", Checks.Text("WarehouseCode", 64) +
                " AND WarehouseCode = upper(WarehouseCode)");
            table.HasCheckConstraint("CK_Inventory_Description", Checks.Text("Description", 512));
            table.HasCheckConstraint("CK_Inventory_Quantity", "AvailableQuantity BETWEEN 0 AND 2147483647");
            table.HasCheckConstraint("CK_Inventory_Pair", "(UnitPriceDigits IS NULL) = (CurrencyCode IS NULL)");
            table.HasCheckConstraint("CK_Inventory_Price", Checks.Price);
            table.HasCheckConstraint("CK_Inventory_Currency",
                "instr(CurrencyCode, char(0)) = 0 AND CurrencyCode GLOB '[A-Z][A-Z][A-Z]'");
            table.HasCheckConstraint("CK_Inventory_Source", Checks.Instant("SourceUpdatedAtUtc"));
            table.HasCheckConstraint("CK_Inventory_Observed", Checks.Instant("ObservedAtUtc"));
            table.HasCheckConstraint("CK_Inventory_Updated", Checks.Instant("UpdatedAtUtc"));
        });
        entity.HasKey(x => x.InventoryId);
        entity.Property(x => x.Sku).UseCollation("BINARY");
        entity.Property(x => x.UnitPrice).HasColumnName("UnitPriceDigits").UseCollation("BINARY")
            .HasConversion(value => PriceCodec.Encode(value!.Value), digits => PriceCodec.Decode(digits));
        entity.HasOne<Supplier>().WithMany().HasForeignKey(x => x.PartnerCode).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<DeliveryReceipt>().WithMany()
            .HasPrincipalKey(x => new { x.PartnerCode, x.SyncId, x.DeliveryId })
            .HasForeignKey(x => new { x.PartnerCode, x.LastSyncId, x.LastDeliveryId })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasIndex(x => new { x.PartnerCode, x.Sku, x.WarehouseCode }).IsUnique();
        entity.HasIndex(x => new { x.PartnerCode, x.WarehouseCode, x.InventoryId });
        entity.HasIndex(x => new { x.PartnerCode, x.ObservedAtUtc, x.InventoryId });
        entity.HasIndex(x => new { x.PartnerCode, x.LastSyncId, x.LastDeliveryId });
    }
}
