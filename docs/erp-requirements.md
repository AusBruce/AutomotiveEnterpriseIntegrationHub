# Supplier availability requirements

AEIH-009A · Sprint 2 design for Technical Lead review. [Sprint 1](requirements.md) produces a committed [canonical snapshot](api-contracts.md#oem-field-mapping). This extension publishes its accepted rows to a local mock ERP. [ADR 002](decisions/002-erp-delivery-architecture.md) defines ownership. The [backlog](sprint-2-backlog.md) assigns implementation and tests.

## MVP business rules

| ID | Decision | Observable result |
| --- | --- | --- |
| ERP-01 | Store external availability by normalised partner, case-sensitive SKU and supplier warehouse. Preserve leading zeroes. | OEM-A and OEM-B can each offer the same SKU. A second supplier location is a distinct row. No internal on-hand quantity, reservation or stock movement changes. |
| ERP-02 | Apply absolute, nonnegative whole units. | An earlier 30 becomes 50 on receiving 50. Zero replaces 50. Negative stock is rejected. Missing SKUs, filtered rows and rejected rows leave previous records alone. |
| ERP-03 | Treat omitted and null optional values as absent. Merge supplied description and the complete price/currency pair. | Absent description or absent pair retains its prior value, or null on insert. Zero price with currency is an update. A lone price or currency is invalid. There is no clear operation. |
| ERP-04 | Reject every occurrence of a duplicate canonical key before partner filtering. | Valid siblings remain eligible at ingestion. A duplicate reaching the ERP invalidates the entire submitted batch. |
| ERP-05 | Publish accepted items only from verified terminal successful or partially successful runs. | A 4-row run with 2 accepted, 1 filtered and 1 rejected submits 2. A nonempty all-invalid run fails ingestion and creates no delivery. A committed snapshot with zero accepted rows records `no_items` locally with no ERP call or receipt. |
| ERP-06 | Preserve the original successful fetch time and the nullable source timestamp across archive recovery, mapping and retry. | Later delivery time cannot make an older observation win. Use the ordering rules below. |
| ERP-07 | Commit one atomic ERP batch and receipt per eligible source sync. Track delivery independently. | A failure in any required write leaves neither partial changes nor a new receipt. Replaying an acknowledged batch returns its historical outcome. A lost acknowledgement requires reconciliation. |

## Ordering by inventory key

Select one ordering basis per supplier contract revision. Prefer a documented, comparable, reliable source version, then a reliable source update timestamp. Both current feeds supply neither. Their sole ordering value is the original snapshot `observedAtUtc`, compared as a UTC instant at 100 ns precision. It orders AEIH observations and cannot prove upstream freshness. A retry, processing time, sync UUID or database write time cannot break a tie.

The current v1 payload has no source sequence. A future source version requires a reviewed mapping, persisted comparison value and migration of the existing ordering baseline before activation. Never compare across domains or silently substitute another clock for a missing required version. Reject an incomparable update as a version conflict.

For a new delivery, validate all rows first. Under the write transaction compare each key against its current row. Compare quantity, description and exact price/currency **after** merging absent fields. Exclude run IDs, receipt IDs and processing timestamps from business equality.

| Condition | Outcome | Database effect |
| --- | --- | --- |
| No current row | inserted | Create row with its original observation and provenance. |
| Older | stale | Ignore even if values differ. Preserve the newer row. |
| Equal, same effective values | unchanged | No row write. |
| Equal, conflicting effective values | conflict | Reject the whole batch with 409. Roll back even unrelated changes. |
| Newer, same effective values | unchanged | Advance ordering watermark and provenance. Otherwise a delayed intermediate update could regress stock. |
| Newer, different effective values | updated | Replace effective values and advance watermark and provenance. |

An exact retry of an already committed delivery returns the saved receipt before any new ordering decisions. A mixed stale/fresh batch may commit with stale counts. Even an all-stale batch receives a receipt for the evaluated records.

## Acceptance evidence to collect

Use [OEM-A](../mocks/oem-a/inventory.json) and [OEM-B](../mocks/oem-b/inventory.json) as deterministic inputs. With an older OEM-A BRK-001/MEL row at 30, both unfiltered feeds must produce four distinct identities, with 50 on that row after restart, GET and React refresh. Test a newer identical 50 followed by an intermediate 35, conflicting equal versions, null price preservation, zero stock, transaction rollback, concurrent replay and receipt lookup after response loss. See the [API](erp-api-contracts.md), [database](erp-database-design.md) and [workflow](workflows/erp-delivery.md) for the corresponding boundaries.

## Beyond the MVP

Inventory change history, vendor product cross-references, currency conversion, price clearing, deletion by omission and multi-destination routing are outside this release. Confirm actual OEM-B pricing meaning and production freshness guarantees before real commercial use. Use synthetic data only. Cloud rollout remains paused.
