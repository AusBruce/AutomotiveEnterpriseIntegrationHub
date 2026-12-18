# Mock ERP persistence design

AEIH-009A · Approved foundation for AEIH-009B/C. The ERP owns a persistent SQLite file outside source control, accessed via EF Core 10. AEIH uses [HTTP](erp-api-contracts.md). This design stores supplier availability only. [Ordering and merge rules](erp-requirements.md#ordering-by-inventory-key) govern every update.

## Physical conventions

All fields are NOT NULL unless marked **nullable**. Use SQLite STRICT tables with INTEGER or TEXT (widths below describe CHECK constraints only), foreign keys enabled on every connection and BINARY comparison for identifiers. Enforce lengths with CHECK constraints, since declared string lengths alone are insufficient. Text limits count Unicode scalar values. Reject NUL and invalid Unicode. Validate Unicode trimming and invariant case at the application boundary. CHECK nonblank, trimmed text and length bounds in the database.

- UUID: TEXT(36), lowercase hyphenated hex with separator positions checked. Generate nonzero delivery and sync IDs. Correlation preserves the inbound UUID including the Sprint 1 empty GUID if supplied.
- UTC: INTEGER ticks since 0001-01-01 UTC, range 0..3155378975999999999 inclusive. Convert exactly, preserving 100 ns resolution.
- Partner: TEXT(1..64), lowercase ASCII letters, digits or hyphens. Check allowed characters and length.
- References use ON DELETE RESTRICT and ON UPDATE RESTRICT. Keep receipts for the lifetime of their delivery identities in the MVP. No automatic expiry.

## Suppliers

| Column | Type and constraints |
| --- | --- |
| PartnerCode | Partner, primary key |
| DisplayName | TEXT(1..128) |
| CreatedAtUtc | UTC |

Seed synthetic `oem-a` and `oem-b`. No credentials, endpoints or workflow enablement here. Index (DisplayName, PartnerCode) for deterministic name ordering. The primary key covers code lookup.

## DeliveryReceipts

| Column | Type and constraints |
| --- | --- |
| DeliveryId | UUID primary key. Also the exact destination Idempotency-Key, so no duplicate key column. |
| PartnerCode | Partner FK → Suppliers.PartnerCode |
| SyncId | UUID of original ingestion |
| CorrelationId | UUID of original committed request |
| PayloadHash | TEXT(64), lowercase hexadecimal SHA-256 |
| Status | TEXT(9), CHECK equals `completed` |
| Received | INTEGER, CHECK 1..10000 |
| Inserted, Updated, Unchanged, Stale | Four INTEGER columns, each CHECK 0..Received |
| CompletedAtUtc | UTC assigned inside the successful transaction |

CHECK Received = Inserted + Updated + Unchanged + Stale. UNIQUE (PartnerCode, SyncId) prevents a second delivery identity for one partner run. UNIQUE (PartnerCode, SyncId, DeliveryId) supplies the exact parent key for the composite inventory FK. Primary key handles confirmation lookup. Index (PartnerCode, CompletedAtUtc, DeliveryId) for history. Store only committed outcomes. Never overwrite a receipt during replay.

## SupplierInventory

| Column | Type and constraints |
| --- | --- |
| InventoryId | INTEGER primary key, generated positive, bounded to 9007199254740991 for exact browser integer IDs |
| PartnerCode | Partner FK → Suppliers.PartnerCode |
| Sku | TEXT(1..128), case sensitive, leading zeroes significant |
| WarehouseCode | TEXT(1..64), invariant uppercase |
| AvailableQuantity | INTEGER, CHECK 0..2147483647 |
| Description | TEXT(1..512), **nullable** |
| UnitPriceDigits | TEXT(57), **nullable**, exact encoding below |
| CurrencyCode | TEXT(3), **nullable**, CHECK three uppercase ASCII letters |
| SourceUpdatedAtUtc | UTC, **nullable** |
| ObservedAtUtc | UTC, immutable observation of the latest applied input |
| LastSyncId, LastDeliveryId | Two UUIDs identifying the latest applied input |
| UpdatedAtUtc | UTC of last row persistence, including a watermark-only write |

UNIQUE (PartnerCode, Sku, WarehouseCode). CHECK (UnitPriceDigits IS NULL) = (CurrencyCode IS NULL). Composite FK (PartnerCode, LastSyncId, LastDeliveryId) → DeliveryReceipts(PartnerCode, SyncId, DeliveryId), checked immediately on write. Index (PartnerCode, WarehouseCode, InventoryId), (PartnerCode, ObservedAtUtc, InventoryId) and (PartnerCode, LastSyncId, LastDeliveryId). Add further query indexes only after measuring the MVP workload.

## Exact decimal storage

Keep the [canonical price range](api-contracts.md#oem-field-mapping). Use C# decimal, nonnegative coefficient at most 79228162514264337593543950335 and scale 0..28 after removing insignificant trailing fractional zeroes. Reject rounding, overflow and underflow to zero. A two-decimal or 64-bit cents limit would narrow that contract.

Map the invariant plain decimal representation to **29 whole digits and 28 fractional digits**, zero padded left and right, with no separator. Construct from digits directly to avoid overflowing decimal multiplication. For 24.50 the parts are `00000000000000000000000000024` and `5000000000000000000000000000`. Decode by splitting after digit 29 and checking an exact decimal round trip. Validate representability in the converter on both read and write. A corrupt value fails closed.

CHECK exactly 57 ASCII digits and an upper bound of the maximum coefficient followed by 28 zeroes. For exact representability let D be the stored string with leading and trailing zeroes removed. Require length(D) < 29 or length(D) = 29 with D no greater than the maximum coefficient under binary comparison. Zero has an empty significant string. This check concerns valid 57-digit encodings only.

Equal-width, nonnegative encodings sort numerically under BINARY text order. Bind price bounds as the same padded TEXT. Never cast to REAL or compare unpadded decimal strings. Keep currency comparisons separate. The MVP exposes no price search or ordering until a currency filter is agreed. Test 2 versus 10, decimal maximum, 1e-28, trailing zeroes, missing pairs and nonrepresentable values. JSON still carries numbers. The EF converter delegates to a dedicated codec. Query DTOs include exact unitPriceText for JavaScript consumers.

## Single transaction per submitted batch

1. Authenticate, enforce partner access, bound and validate the request, compute the [fingerprint](erp-api-contracts.md#identity-and-replay) and prepare the normalised rows. No external I/O inside the database transaction.
2. Acquire SQLite write ownership before reading receipts or inventory (immediate transaction). Recheck both unique receipt identities under this lock. Return a matching saved receipt without mutation. A mismatch returns 409.
3. Load affected keys, compute effective values and classify every row. Any conflict aborts the batch. Validate counts and insert the receipt first inside the transaction. Apply inserts, updates and watermark advances referencing that receipt. Immediate composite foreign keys now have a parent. Other connections cannot see an uncommitted receipt. Roll back both on any failure.
4. Commit before emitting HTTP success. Roll back any known failure. On contention use a bounded busy wait then 503. On a unique race roll back and re-read the winning receipt under fresh ownership, applying the same replay rules. Concurrent different deliveries serialize and re-evaluate ordering against committed state.
5. On uncertain commit or lost response, reconcile using the [delivery workflow](workflows/erp-delivery.md). Never infer failure from a lost acknowledgement.

The local SQLite connection uses a two-second default lock timeout. A busy or locked database returns 503. This limit applies per lock wait, with no automatic HTTP retries in the ERP. The write transaction starts before both identity checks. A parameterised JSON key set limits row loading to submitted identities. Each list request uses a deferred read transaction so count and page see the same snapshot.

## Migration gate

Use named EF Core 10 migrations and a version-controlled model snapshot. Verify generated SQLite DDL including collations, foreign keys, checks and immediate composite constraints. Exercise a fresh file, restart, two independent connections, a populated upgrade when a predecessor exists, fault injection between row writes and receipt, and preservation of keys, prices and receipt replay. Back up the closed database and test restore before destructive changes. AEIH-009B owns the initial schema. AEIH-009C owns the batch operation.

## InitialMockErp migration

[InitialMockErp](../src/AEIH.MockErp.Api/Migrations/20261217100716_InitialMockErp.cs) uses the EF-generated table SQL with explicit STRICT and ON UPDATE RESTRICT. EF scaffolding emitted neither clause. Primary keys, binary collation, checks and ON DELETE RESTRICT follow the Fluent configuration. EF migration operations insert both synthetic suppliers (Unix epoch as deterministic seed time) and create seven indexes. Foreign keys are enabled per connection. The two EF bookkeeping tables are outside the three business tables.

Review SQL after every SQLite table rebuild. A clean model diff cannot detect loss of custom clauses. Recheck actual schema and invalid writes against a migrated file. SQLite upper and trim cover basic ASCII forms. The HTTP boundary counts Unicode scalars, trims identifiers as specified and applies invariant warehouse casing. SKU case and leading zeroes remain significant. PriceCodec encodes without multiplication and verifies exact round-trip decoding. The design-time factory uses an isolated in-memory connection for scaffolding only. Run the development app to migrate the configured persistent file.
