using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace AEIH.MockErp.Api.Migrations
{
    /// <inheritdoc />
    public partial class InitialMockErp : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // EF scaffolds the checks but omits STRICT and ON UPDATE RESTRICT.
            // Freeze the reviewed table DDL here. Keep seed data and indexes as EF operations.
            migrationBuilder.Sql("""
                CREATE TABLE "Suppliers" (
                    "PartnerCode" TEXT NOT NULL CONSTRAINT "PK_Suppliers" PRIMARY KEY,
                    "DisplayName" TEXT NOT NULL,
                    "CreatedAtUtc" INTEGER NOT NULL,
                    CONSTRAINT "CK_Supplier_Code" CHECK (length(PartnerCode) BETWEEN 1 AND 64 AND instr(PartnerCode, char(0)) = 0 AND PartnerCode = trim(PartnerCode) AND PartnerCode NOT GLOB '*[^a-z0-9-]*'),
                    CONSTRAINT "CK_Supplier_Name" CHECK (length(DisplayName) BETWEEN 1 AND 128 AND instr(DisplayName, char(0)) = 0 AND DisplayName = trim(DisplayName)),
                    CONSTRAINT "CK_Supplier_Time" CHECK (CreatedAtUtc BETWEEN 0 AND 3155378975999999999)
                ) STRICT;

                CREATE TABLE "DeliveryReceipts" (
                    "DeliveryId" TEXT NOT NULL CONSTRAINT "PK_DeliveryReceipts" PRIMARY KEY,
                    "PartnerCode" TEXT NOT NULL,
                    "SyncId" TEXT NOT NULL,
                    "CorrelationId" TEXT NOT NULL,
                    "PayloadHash" TEXT NOT NULL,
                    "Status" TEXT NOT NULL,
                    "Received" INTEGER NOT NULL,
                    "Inserted" INTEGER NOT NULL,
                    "Updated" INTEGER NOT NULL,
                    "Unchanged" INTEGER NOT NULL,
                    "Stale" INTEGER NOT NULL,
                    "CompletedAtUtc" INTEGER NOT NULL,
                    CONSTRAINT "AK_DeliveryReceipts_PartnerCode_SyncId_DeliveryId" UNIQUE ("PartnerCode", "SyncId", "DeliveryId"),
                    CONSTRAINT "CK_Receipt_Correlation" CHECK (length(CorrelationId) BETWEEN 1 AND 36 AND instr(CorrelationId, char(0)) = 0 AND CorrelationId = trim(CorrelationId) AND length(CorrelationId) = 36 AND CorrelationId GLOB '????????-????-????-????-????????????' AND length(replace(CorrelationId, '-', '')) = 32 AND CorrelationId NOT GLOB '*[^0-9a-f-]*'),
                    CONSTRAINT "CK_Receipt_Counts" CHECK (Received BETWEEN 1 AND 10000 AND Inserted BETWEEN 0 AND Received
                AND Updated BETWEEN 0 AND Received AND Unchanged BETWEEN 0 AND Received
                AND Stale BETWEEN 0 AND Received AND Received = Inserted + Updated + Unchanged + Stale),
                    CONSTRAINT "CK_Receipt_Hash" CHECK (length(PayloadHash) = 64 AND instr(PayloadHash, char(0)) = 0 AND PayloadHash NOT GLOB '*[^a-f0-9]*'),
                    CONSTRAINT "CK_Receipt_Id" CHECK (length(DeliveryId) BETWEEN 1 AND 36 AND instr(DeliveryId, char(0)) = 0 AND DeliveryId = trim(DeliveryId) AND length(DeliveryId) = 36 AND DeliveryId GLOB '????????-????-????-????-????????????' AND length(replace(DeliveryId, '-', '')) = 32 AND DeliveryId NOT GLOB '*[^0-9a-f-]*' AND DeliveryId <> '00000000-0000-0000-0000-000000000000'),
                    CONSTRAINT "CK_Receipt_Status" CHECK (Status = 'completed'),
                    CONSTRAINT "CK_Receipt_Sync" CHECK (length(SyncId) BETWEEN 1 AND 36 AND instr(SyncId, char(0)) = 0 AND SyncId = trim(SyncId) AND length(SyncId) = 36 AND SyncId GLOB '????????-????-????-????-????????????' AND length(replace(SyncId, '-', '')) = 32 AND SyncId NOT GLOB '*[^0-9a-f-]*' AND SyncId <> '00000000-0000-0000-0000-000000000000'),
                    CONSTRAINT "CK_Receipt_Time" CHECK (CompletedAtUtc BETWEEN 0 AND 3155378975999999999),
                    CONSTRAINT "FK_DeliveryReceipts_Suppliers_PartnerCode" FOREIGN KEY ("PartnerCode") REFERENCES "Suppliers" ("PartnerCode") ON DELETE RESTRICT ON UPDATE RESTRICT
                ) STRICT;

                CREATE TABLE "SupplierInventory" (
                    "InventoryId" INTEGER NOT NULL CONSTRAINT "PK_SupplierInventory" PRIMARY KEY AUTOINCREMENT,
                    "PartnerCode" TEXT NOT NULL,
                    "Sku" TEXT COLLATE BINARY NOT NULL,
                    "WarehouseCode" TEXT NOT NULL,
                    "AvailableQuantity" INTEGER NOT NULL,
                    "Description" TEXT NULL,
                    "UnitPriceDigits" TEXT COLLATE BINARY NULL,
                    "CurrencyCode" TEXT NULL,
                    "SourceUpdatedAtUtc" INTEGER NULL,
                    "ObservedAtUtc" INTEGER NOT NULL,
                    "LastSyncId" TEXT NOT NULL,
                    "LastDeliveryId" TEXT NOT NULL,
                    "UpdatedAtUtc" INTEGER NOT NULL,
                    CONSTRAINT "CK_Inventory_Currency" CHECK (instr(CurrencyCode, char(0)) = 0 AND CurrencyCode GLOB '[A-Z][A-Z][A-Z]'),
                    CONSTRAINT "CK_Inventory_Description" CHECK (length(Description) BETWEEN 1 AND 512 AND instr(Description, char(0)) = 0 AND Description = trim(Description)),
                    CONSTRAINT "CK_Inventory_Id" CHECK (InventoryId BETWEEN 1 AND 9007199254740991),
                    CONSTRAINT "CK_Inventory_Observed" CHECK (ObservedAtUtc BETWEEN 0 AND 3155378975999999999),
                    CONSTRAINT "CK_Inventory_Pair" CHECK ((UnitPriceDigits IS NULL) = (CurrencyCode IS NULL)),
                    CONSTRAINT "CK_Inventory_Price" CHECK (length(UnitPriceDigits) = 57 AND instr(UnitPriceDigits, char(0)) = 0
                AND UnitPriceDigits NOT GLOB '*[^0-9]*'
                AND UnitPriceDigits <= '792281625142643375935439503350000000000000000000000000000'
                AND (length(trim(UnitPriceDigits, '0')) < 29 OR
                    (length(trim(UnitPriceDigits, '0')) = 29 AND trim(UnitPriceDigits, '0') <= '79228162514264337593543950335'))),
                    CONSTRAINT "CK_Inventory_Quantity" CHECK (AvailableQuantity BETWEEN 0 AND 2147483647),
                    CONSTRAINT "CK_Inventory_Sku" CHECK (length(Sku) BETWEEN 1 AND 128 AND instr(Sku, char(0)) = 0 AND Sku = trim(Sku)),
                    CONSTRAINT "CK_Inventory_Source" CHECK (SourceUpdatedAtUtc BETWEEN 0 AND 3155378975999999999),
                    CONSTRAINT "CK_Inventory_Updated" CHECK (UpdatedAtUtc BETWEEN 0 AND 3155378975999999999),
                    CONSTRAINT "CK_Inventory_Warehouse" CHECK (length(WarehouseCode) BETWEEN 1 AND 64 AND instr(WarehouseCode, char(0)) = 0 AND WarehouseCode = trim(WarehouseCode) AND WarehouseCode = upper(WarehouseCode)),
                    CONSTRAINT "FK_SupplierInventory_DeliveryReceipts_PartnerCode_LastSyncId_LastDeliveryId" FOREIGN KEY ("PartnerCode", "LastSyncId", "LastDeliveryId") REFERENCES "DeliveryReceipts" ("PartnerCode", "SyncId", "DeliveryId") ON DELETE RESTRICT ON UPDATE RESTRICT,
                    CONSTRAINT "FK_SupplierInventory_Suppliers_PartnerCode" FOREIGN KEY ("PartnerCode") REFERENCES "Suppliers" ("PartnerCode") ON DELETE RESTRICT ON UPDATE RESTRICT
                ) STRICT;
                """);

            migrationBuilder.InsertData(
                table: "Suppliers",
                columns: new[] { "PartnerCode", "CreatedAtUtc", "DisplayName" },
                values: new object[,]
                {
                    { "oem-a", 621355968000000000L, "OEM-A" },
                    { "oem-b", 621355968000000000L, "OEM-B" }
                });

            migrationBuilder.CreateIndex(
                name: "IX_DeliveryReceipts_PartnerCode_CompletedAtUtc_DeliveryId",
                table: "DeliveryReceipts",
                columns: new[] { "PartnerCode", "CompletedAtUtc", "DeliveryId" });

            migrationBuilder.CreateIndex(
                name: "IX_DeliveryReceipts_PartnerCode_SyncId",
                table: "DeliveryReceipts",
                columns: new[] { "PartnerCode", "SyncId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SupplierInventory_PartnerCode_LastSyncId_LastDeliveryId",
                table: "SupplierInventory",
                columns: new[] { "PartnerCode", "LastSyncId", "LastDeliveryId" });

            migrationBuilder.CreateIndex(
                name: "IX_SupplierInventory_PartnerCode_ObservedAtUtc_InventoryId",
                table: "SupplierInventory",
                columns: new[] { "PartnerCode", "ObservedAtUtc", "InventoryId" });

            migrationBuilder.CreateIndex(
                name: "IX_SupplierInventory_PartnerCode_Sku_WarehouseCode",
                table: "SupplierInventory",
                columns: new[] { "PartnerCode", "Sku", "WarehouseCode" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SupplierInventory_PartnerCode_WarehouseCode_InventoryId",
                table: "SupplierInventory",
                columns: new[] { "PartnerCode", "WarehouseCode", "InventoryId" });

            migrationBuilder.CreateIndex(
                name: "IX_Suppliers_DisplayName_PartnerCode",
                table: "Suppliers",
                columns: new[] { "DisplayName", "PartnerCode" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SupplierInventory");

            migrationBuilder.DropTable(
                name: "DeliveryReceipts");

            migrationBuilder.DropTable(
                name: "Suppliers");
        }
    }
}
