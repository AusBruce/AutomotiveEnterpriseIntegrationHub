# Mock ERP HTTP contract

Approved AEIH-009A target · [ERP OpenAPI](openapi/mock-erp-v1.json) defines wire shapes. This document defines cross-field checks and protocol behaviour. [Business rules](erp-requirements.md) define eligibility and ordering. [Version policy](api-versioning.md) protects the separate Sprint 1 host.

## Transport and access

Use a configured HTTPS origin and JSON UTF-8. No URL overrides. Local synthetic MVP authentication only. Store tokens in environment variables or ignored configuration. Compare fixed-length credential digests in constant time. Do not use this model in production. The ERP accepts a backend-only opaque bearer credential mapped by configuration to read and/or write permission and an allowed set of suppliers. Validate credentials before disclosing data. Never send service credentials to React or log keys, tokens or raw payloads. Missing or invalid credentials return 401 with `WWW-Authenticate: Bearer`. Insufficient route permission or an explicitly disallowed partner returns 403. Apply partner scope before search, totals and paging. Hide inaccessible individual resources with 404.

Send one optional `X-Correlation-ID` UUID on GET. Generate one when absent. The batch requires the original ingestion correlation UUID on first submission. AEIH resends it on every retry. A different valid replay header only changes request tracing. Echo the request ID on all responses, generating a safe one for malformed input. The receipt body always identifies the original committed request even if a later GET or replay uses a different tracing header. UUIDs use hyphenated D form, lowercased on output. Delivery and sync IDs must be nonzero. Duplicate singleton headers, duplicate JSON keys, unknown request properties or query names, repeated parameters, wrong types and malformed syntax return 400. Missing required headers return 400. GET requests have no body. Check scope first. An unknown partner within authorised scope gives an empty filtered list or 404 on batch submission.

## Resources

AEIH-009B exposes only authenticated health and the generated runtime document at `/openapi/v1.json`. The checked-in contract also describes the five business operations planned for AEIH-009C. Require the configured permission and partner claims on those operations when implemented.

| Method and path | Permission and input | 200 result |
| --- | --- | --- |
| GET /api/v1/health | Authenticated local backend | Liveness `{"status":"ok"}` |
| GET /api/v1/suppliers | Read, supplier query below | SupplierPage of authorised registered suppliers |
| GET /api/v1/supplier-inventory | Read, inventory query below | InventoryPage of persisted supplier availability |
| GET /api/v1/supplier-inventory/{id} | Read, positive integer 1..9007199254740991 | InventoryItem or 404 |
| POST /api/v1/supplier-inventory/batches | Write, one nonempty Batch and required headers | Receipt after commit or identical saved receipt on replay |
| GET /api/v1/deliveries/{deliveryId} | Read, nonzero UUID | Original committed Receipt or 404. An absent receipt alone cannot establish that a request in flight failed. |

Both lists accept `page` (1..2147483647, default 1), `pageSize` (1..100, default 25), `direction` (asc default or desc), `sort`, exact `partnerCode` and trimmed `search` (1..128 characters). Search is a literal substring with ASCII case folding across supplier code/name or inventory SKU/description. Treat wildcard characters literally. AND all filters. Supplier sort allows partnerCode (default) or displayName. Inventory sort allows sku (default), inventoryId, partnerCode, warehouseCode, availableQuantity or observedAtUtc. Inventory also accepts exact `warehouseCode` and inclusive integer `minQuantity` and `maxQuantity` in the stock range with min ≤ max. No price parameters in v1. Invalid query values return 400.

Apply the same identifier normalisation as the batch. Sort strings in binary order, quantities numerically and instants chronologically. Append ascending partnerCode for supplier ties or inventoryId for inventory ties. Query filtered count and page within one read snapshot. Pages beyond the end return empty items. Each page has items, page, pageSize, totalCount and totalPages = ceiling(totalCount / pageSize), zero for no matches. Separate page requests can observe new commits.

Example GET `/api/v1/supplier-inventory?partnerCode=oem-a&search=BRK-001&page=1&pageSize=25&sort=sku&direction=asc`, after the sample update below.

```json
{"items":[{"inventoryId":101,"partnerCode":"oem-a","sku":"BRK-001","warehouseCode":"MEL","availableQuantity":50,"description":"Front Brake Pad","unitPrice":129.99,"unitPriceText":"129.99","currencyCode":"AUD","sourceUpdatedAtUtc":null,"observedAtUtc":"2026-12-17T05:00:00Z","updatedAtUtc":"2026-12-17T05:00:02Z"}],"page":1,"pageSize":25,"totalCount":1,"totalPages":1}
```

Supplier objects require partnerCode and displayName (1..128). Inventory output requires all example fields. Only description, price pair, unitPriceText and source timestamp can be null. In both query shapes unitPriceText is required, null iff unitPrice is null. Otherwise use the equal invariant plain decimal without exponent, redundant leading zeroes or trailing fractional zeroes (24.50 becomes "24.5", zero becomes "0"). JavaScript Number can round large integers and decimal fractions. React must display this string without a Number conversion. Batch requests still accept numeric unitPrice only.

## Batch mapping and validation

Require `Content-Type: application/json`, identity content encoding and a maximum 32 MiB body. The limit is on the ERP request, independent of the OEM response cap. A mapping outside destination bounds fails delivery visibly without clipping, splitting or rewriting a successful ingestion.

| Wire field | Rule |
| --- | --- |
| schemaVersion | Required integer 1, ERP batch shape |
| deliveryId, syncId | Stable delivery UUID and original sync UUID |
| partnerCode | Original partner, trimmed lowercase ASCII letters, digits or hyphens, 1..64, registered supplier |
| observedAtUtc | Original successful fetch instant from the verified snapshot |
| items | 1..10000 accepted items for that partner, canonical order, unique after normalisation |
| items[].sku | Required trimmed canonical SKU, 1..128, case and leading zeroes significant |
| items[].warehouseCode | Required canonical locationCode, trimmed invariant uppercase, 1..64 |
| items[].availableQuantity | Required integer token 0..2147483647. No numeric strings or fractional tokens. |
| items[].description | Optional nullable, trimmed blank maps to absent, maximum 512 |
| items[].unitPrice, currencyCode | Optional nullable pair. Exact nonnegative JSON decimal and trimmed uppercase three ASCII letters. See [precision](erp-database-design.md#exact-decimal-storage). |
| items[].sourceUpdatedAtUtc | Optional nullable source instant. Both current feeds send null. |

Wire strings must meet the OpenAPI length and character bounds before normalisation. Partner and currency codes permit ASCII case variants without surrounding spaces. Normalise partner to lowercase, currency and warehouse to uppercase invariantly. Trim SKU, warehouse and description. Enforce length bounds again after normalisation, counting Unicode scalars. Reject NUL and invalid Unicode. Timestamps are valid UTC ISO 8601 dates with seconds, optional 1..7 fractional digits and Z suffix. Reject non-Z timestamps at this boundary. Required missing or null values and domain violations return 422. Validate the entire submitted set. No per-item partial commit.

## Identity and replay

The ERP destination accepts one logical delivery per (normalised partnerCode, syncId). Generate and durably bind a globally unique deliveryId to that pair before sending. The required `Idempotency-Key` is exactly the lowercase D-form deliveryId. A header/body mismatch returns 400. The ERP computes payloadHash as lowercase SHA-256 of the exact UTF-8 request bytes, excluding headers. Freeze the serialised body with the delivery record or an immutable referenced artifact. Even reformatting or reordering a committed body is a different fingerprint. This destination rule is independent of the Sprint 1 request fingerprint.

For valid authorised requests, match both unique identities and hash under [transaction ownership](erp-database-design.md#single-transaction-per-submitted-batch). Replay the same receipt even if inventory has since changed. Reusing an ID with another body or submitting the same partner sync under another ID returns 409 idempotency_conflict. Do not rotate keys to bypass a failure.

### Synthetic update fixture

Assume an older OEM-A BRK-001/MEL row at 30. Headers are `Idempotency-Key: 67b56120-fc5a-4abd-b356-1151352e2d41` and `X-Correlation-ID: 41024c4d-874b-4c7c-8712-92d599cef89e`. Hash the single line without a trailing newline.

```json
{"schemaVersion":1,"deliveryId":"67b56120-fc5a-4abd-b356-1151352e2d41","syncId":"9a1bb70b-3d08-4fdb-8579-83b485ce22f1","partnerCode":"oem-a","observedAtUtc":"2026-12-17T05:00:00Z","items":[{"sku":"BRK-001","warehouseCode":"MEL","availableQuantity":50,"description":"Front Brake Pad","unitPrice":129.99,"currencyCode":"AUD","sourceUpdatedAtUtc":null}]}
```

Expected 200 receipt with an illustrative commit time.

```json
{
  "deliveryId": "67b56120-fc5a-4abd-b356-1151352e2d41",
  "syncId": "9a1bb70b-3d08-4fdb-8579-83b485ce22f1",
  "partnerCode": "oem-a",
  "correlationId": "41024c4d-874b-4c7c-8712-92d599cef89e",
  "payloadHash": "a721c388f544939ddbd5941c6ad634f5e26bf9d6b251758300371dd5ff6e2fa7",
  "status": "completed",
  "received": 1,
  "inserted": 0,
  "updated": 1,
  "unchanged": 0,
  "stale": 0,
  "completedAtUtc": "2026-12-17T05:00:02Z"
}
```

### Receipt invariants

Every field in the example is required and non-null. GET, replay and initial success return the same immutable body. The receipt primary identity is deliveryId. Require exact matches against the frozen delivery for deliveryId, syncId, normalised partnerCode, original correlationId and payloadHash. Require status `completed` and valid ERP completedAtUtc. A changed tracing header on replay does not replace the stored correlationId.

`received = submitted items.length = ingestion.accepted = inserted + updated + unchanged + stale`. Each counter is a nonnegative integer ≤ received, with received in 1..10000. Each key contributes exactly once according to the [ordering table](erp-requirements.md#ordering-by-inventory-key). No filtered or rejected ingestion row appears here. Stale rows are confirmed skips. A completed receipt confirms evaluation, including all-stale outcomes. A missing or mismatched confirmation never establishes delivery.

## Errors

ERP errors use `{"code":"validation_failed","message":"Invalid inventory batch.","correlationId":"41024c4d-874b-4c7c-8712-92d599cef89e"}`. Require all three fields. Return a safe message and the current response header ID. Never include exceptions or request data.

| HTTP | Stable code and scope |
| --- | --- |
| 400 | invalid_request for syntax, type, path, query or header failures |
| 401 / 403 | unauthorized / forbidden |
| 404 | supplier_not_found for unregistered batch partner, inventory_not_found or delivery_not_found for detail lookup |
| 409 | idempotency_conflict or inventory_version_conflict, whole batch rejected |
| 413 / 415 | payload_too_large / unsupported_media_type on POST |
| 422 | validation_failed for missing values, bounds, duplicates or invalid pairs on POST |
| 429 | rate_limited, optional Retry-After in nonnegative seconds |
| 500 / 503 / 504 | internal_error / temporarily_unavailable (including lock contention) / timeout. Optional Retry-After on 503. |

See [delivery recovery](workflows/erp-delivery.md) before retrying any write.
