using AEIH.MockErp.Api.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace AEIH.MockErp.Tests;

public sealed class DatabaseTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("aeih-erp-");

    private MockErpDbContext Open()
    {
        var options = new DbContextOptionsBuilder<MockErpDbContext>()
            .UseSqlite(ErpDatabase.ConnectionString(Path.Combine(_directory.FullName, "test.db")))
            .Options;
        return new MockErpDbContext(options);
    }

    private async Task<MockErpDbContext> MigrateAsync()
    {
        var db = Open();
        await db.Database.MigrateAsync();
        return db;
    }

    public void Dispose() => _directory.Delete(recursive: true);

    [Fact]
    public async Task MigrationCreatesStrictTablesAndEnablesImmediateProvenance()
    {
        await using var db = await MigrateAsync();
        Assert.EndsWith("_InitialMockErp", Assert.Single(await db.Database.GetAppliedMigrationsAsync()));
        Assert.False(db.Database.HasPendingModelChanges());
        var names = await db.Database.SqlQueryRaw<string>(
            "SELECT name FROM pragma_table_list WHERE [strict] = 1 ORDER BY name").ToListAsync();
        Assert.Equal(["DeliveryReceipts", "SupplierInventory", "Suppliers"], names);
        Assert.Equal(1, Assert.Single(await db.Database.SqlQueryRaw<int>("PRAGMA foreign_keys").ToListAsync()));
        var ddl = Assert.Single(await db.Database.SqlQueryRaw<string>(
            "SELECT sql FROM sqlite_schema WHERE name = 'SupplierInventory'").ToListAsync());
        Assert.DoesNotContain("DEFERRED", ddl, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("UnitPriceDigits", ddl);
        Assert.Equal(3, Assert.Single(await db.Database.SqlQueryRaw<int>(
            "SELECT count(*) FROM pragma_foreign_key_list('SupplierInventory') WHERE [table]='DeliveryReceipts' AND on_update='RESTRICT' AND on_delete='RESTRICT'").ToListAsync()));
        Assert.Empty(await db.Database.SqlQueryRaw<string>("PRAGMA foreign_key_check").ToListAsync());
    }

    [Fact]
    public async Task RemigrationRetainsSeedAndDistinctCaseAndLeadingZeroes()
    {
        await using (var db = await MigrateAsync())
        {
            db.DeliveryReceipts.Add(Receipt());
            db.SupplierInventory.AddRange(Item("001a"), Item("001A"), Item("1a"));
            await db.SaveChangesAsync();
        }

        await using var reopened = await MigrateAsync();
        Assert.Equal(["oem-a", "oem-b"], await reopened.Suppliers.OrderBy(x => x.PartnerCode)
            .Select(x => x.PartnerCode).ToArrayAsync());
        Assert.Equal(["001A", "001a", "1a"], await reopened.SupplierInventory.OrderBy(x => x.Sku)
            .Select(x => x.Sku).ToArrayAsync());
        Assert.Equal(Sync, (await reopened.DeliveryReceipts.SingleAsync()).SyncId);
    }

    [Fact]
    public async Task ProviderPreservesExactPricesAndNumericOrder()
    {
        decimal[] expected = [0m, 0.0000000000000000000000000001m, 2m, 10m, 24.5000m, decimal.MaxValue];
        await using (var db = await MigrateAsync())
        {
            db.DeliveryReceipts.Add(Receipt());
            foreach (var price in expected)
            {
                var item = Item(Guid.NewGuid().ToString());
                item.UnitPrice = price;
                item.CurrencyCode = "AUD";
                db.SupplierInventory.Add(item);
            }
            await db.SaveChangesAsync();
        }

        await using var reopened = Open();
        var actual = await reopened.SupplierInventory.FromSqlRaw(
            "SELECT * FROM SupplierInventory ORDER BY UnitPriceDigits COLLATE BINARY").ToArrayAsync();
        Assert.Equal(expected, actual.Select(x => x.UnitPrice!.Value));
        Assert.Equal(6, Assert.Single(await reopened.Database.SqlQueryRaw<int>(
            "SELECT count(*) FROM SupplierInventory WHERE typeof(UnitPriceDigits)='text' AND length(UnitPriceDigits)=57").ToListAsync()));
    }

    [Fact]
    public async Task DistinctReceiptsCannotBeMixedEvenForOnePartner()
    {
        await using var db = await MigrateAsync();
        var other = Receipt();
        other.SyncId = Guid.NewGuid();
        other.DeliveryId = Guid.NewGuid();
        db.DeliveryReceipts.AddRange(Receipt(), other);
        await db.SaveChangesAsync();

        var invalid = Item();
        invalid.LastSyncId = other.SyncId;
        db.SupplierInventory.Add(invalid);
        var failure = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal(787, Assert.IsType<SqliteException>(failure.InnerException).SqliteExtendedErrorCode);
    }

    [Fact]
    public async Task DuplicateInventoryKeyFailsAcrossConnections()
    {
        await using var db = await MigrateAsync();
        db.DeliveryReceipts.Add(Receipt());
        db.SupplierInventory.Add(Item());
        await db.SaveChangesAsync();

        await using var second = Open();
        second.SupplierInventory.Add(Item());
        var failure = await Assert.ThrowsAsync<DbUpdateException>(() => second.SaveChangesAsync());
        Assert.Equal(2067, Assert.IsType<SqliteException>(failure.InnerException).SqliteExtendedErrorCode);
    }

    [Theory]
    [InlineData("UPDATE SupplierInventory SET AvailableQuantity=1.5", 3091)]
    [InlineData("UPDATE SupplierInventory SET AvailableQuantity=-1", 275)]
    [InlineData("UPDATE SupplierInventory SET AvailableQuantity=2147483648", 275)]
    [InlineData("UPDATE SupplierInventory SET Sku=' '", 275)]
    [InlineData("UPDATE SupplierInventory SET WarehouseCode='mel'", 275)]
    [InlineData("UPDATE SupplierInventory SET CurrencyCode='AUD'", 275)]
    [InlineData("UPDATE SupplierInventory SET UnitPriceDigits=printf('%057d',1)", 275)]
    [InlineData("UPDATE SupplierInventory SET UnitPriceDigits=printf('%057d',1), CurrencyCode='Aud'", 275)]
    [InlineData("UPDATE SupplierInventory SET UnitPriceDigits=printf('%057d',1)||'x', CurrencyCode='AUD'", 275)]
    [InlineData("UPDATE SupplierInventory SET UnitPriceDigits='000000000000000000000000000100000000000000000000000000001', CurrencyCode='AUD'", 275)]
    [InlineData("UPDATE SupplierInventory SET UnitPriceDigits=replace(hex(zeroblob(28))||'0','0','9'), CurrencyCode='AUD'", 275)]
    [InlineData("UPDATE SupplierInventory SET ObservedAtUtc=-1", 275)]
    [InlineData("UPDATE DeliveryReceipts SET Received=0, Inserted=0", 275)]
    [InlineData("UPDATE DeliveryReceipts SET Received=10001, Inserted=10001", 275)]
    [InlineData("UPDATE DeliveryReceipts SET Stale=-1, Updated=1", 275)]
    [InlineData("UPDATE DeliveryReceipts SET Updated=1", 275)]
    [InlineData("UPDATE DeliveryReceipts SET PayloadHash='invalid'", 275)]
    [InlineData("UPDATE DeliveryReceipts SET CorrelationId='wrong'", 275)]
    [InlineData("UPDATE DeliveryReceipts SET Status='failed'", 275)]
    [InlineData("UPDATE Suppliers SET DisplayName=printf('%0129d',0)", 275)]
    [InlineData("DELETE FROM Suppliers WHERE PartnerCode='oem-a'", 1811)]
    [InlineData("DELETE FROM DeliveryReceipts", 1811)]
    [InlineData("UPDATE SupplierInventory SET PartnerCode='oem-b'", 787)]
    [InlineData("UPDATE SupplierInventory SET LastSyncId=LastDeliveryId", 787)]
    [InlineData("UPDATE SupplierInventory SET LastDeliveryId=LastSyncId", 787)]
    public async Task DatabaseRejectsInvalidRawWrites(string statement, int extendedCode)
    {
        await using var db = await MigrateAsync();
        db.DeliveryReceipts.Add(Receipt());
        db.SupplierInventory.Add(Item());
        await db.SaveChangesAsync();

        var error = await Assert.ThrowsAsync<SqliteException>(() => db.Database.ExecuteSqlRawAsync(statement));
        Assert.Equal(extendedCode, error.SqliteExtendedErrorCode);
    }

    [Theory]
    [InlineData("oem-a", 2067)]
    [InlineData("missing", 787)]
    public async Task ReceiptRequiresExistingPartnerAndUniquePartnerSync(string partner, int code)
    {
        await using var db = await MigrateAsync();
        db.DeliveryReceipts.Add(Receipt());
        await db.SaveChangesAsync();
        var other = Receipt();
        other.DeliveryId = Guid.NewGuid();
        other.PartnerCode = partner;
        db.DeliveryReceipts.Add(other);
        var failure = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal(code, Assert.IsType<SqliteException>(failure.InnerException).SqliteExtendedErrorCode);
    }

    [Fact]
    public async Task ReceiptFirstIsAtomicAndInventoryRequiresParentImmediately()
    {
        await using var db = await MigrateAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        db.DeliveryReceipts.Add(Receipt());
        await db.SaveChangesAsync();
        await using var reader = Open();
        Assert.Empty(await reader.DeliveryReceipts.ToArrayAsync());
        db.SupplierInventory.Add(Item());
        await db.SaveChangesAsync();

        var failure = await Assert.ThrowsAsync<SqliteException>(() =>
            db.Database.ExecuteSqlRawAsync("UPDATE SupplierInventory SET PartnerCode='oem-b'"));
        Assert.Equal(787, failure.SqliteExtendedErrorCode);
        await transaction.RollbackAsync();
        Assert.Empty(await reader.DeliveryReceipts.ToArrayAsync());
        Assert.Empty(await reader.SupplierInventory.ToArrayAsync());
    }

    private static readonly Guid Sync = Guid.NewGuid();
    private static readonly Guid Delivery = Guid.NewGuid();

    private static DeliveryReceipt Receipt() => new()
    {
        PartnerCode = "oem-a", DeliveryId = Delivery, SyncId = Sync, CorrelationId = Guid.NewGuid(),
        PayloadHash = new string('a', 64), Status = "completed", Received = 1, Inserted = 1,
        CompletedAtUtc = DateTimeOffset.UtcNow
    };

    private static SupplierInventory Item(string sku = "BRK-001") => new()
    {
        PartnerCode = "oem-a", Sku = sku, WarehouseCode = "MEL", AvailableQuantity = 0,
        LastSyncId = Sync, LastDeliveryId = Delivery, ObservedAtUtc = DateTimeOffset.UtcNow,
        UpdatedAtUtc = DateTimeOffset.UtcNow
    };
}
