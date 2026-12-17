# API contracts

The AEIH routes below define the existing ingestion API. See the [Sprint 1 OpenAPI baseline](openapi/aeih-v1.json), [compatibility policy](api-versioning.md) and separate [ERP design](erp-api-contracts.md). The source mappings are based on the captured Mocki responses. Canonical timestamps use ISO 8601 UTC. Azure calls use HTTPS and Entra bearer tokens. The deployed Function App requires authentication for both routes. Authorisation for sync includes access to the requested partner. Local development may run Azure Functions Core Tools without Azure authentication.

## GET /api/health

Authenticated liveness check. Returns `200 OK` with `{"status":"ok"}` when the API handler can respond. It does not probe OEMs or Storage. Monitor dependency health and last successful sync separately.

## POST /api/v1/inventory/{partnerCode}/sync

Runs one bounded inventory snapshot synchronously. The route takes a configured partner code such as `oem-a` or `oem-b`, normalized to lowercase. Send the JSON object `{}` with `Content-Type: application/json`. A missing body, non-object body, unknown property or endpoint override is invalid.

| Header | Contract |
| --- | --- |
| `Idempotency-Key` | Required, 1–128 ASCII characters from `[A-Za-z0-9._:-]`. Scoped to the normalized partner across authorised callers. Retain for at least 7 days from first acceptance. |
| `X-Correlation-ID` | Optional UUID. Generate one when omitted, reject invalid values, and return the original run's ID on retries or replays. |
| `Retry-After` | Response hint in seconds for an active request or platform throttling, when available. |

An equivalent request with the same key returns the recorded terminal status and result or reports that processing is still active. Store a fingerprint of normalized request semantics, excluding correlation and authentication headers. If future v1 options introduce different valid request semantics, reusing a key with a different fingerprint returns `409 idempotency_conflict`.

```json
{
  "syncId": "9a1bb70b-3d08-4fdb-8579-83b485ce22f1",
  "correlationId": "41024c4d-874b-4c7c-8712-92d599cef89e",
  "partnerCode": "oem-a",
  "status": "partially_succeeded",
  "received": 4,
  "accepted": 2,
  "filtered": 1,
  "rejected": 1
}
```

On `200`, `status` is `succeeded` or `partially_succeeded`. Counts partition the source rows. Reject invalid rows before applying filters. Accepted rows have been persisted in the canonical artifact. Use `partially_succeeded` when the snapshot contains both rejected and valid rows. A nonempty snapshot with all rows rejected fails. Sync responses return summary counts. Error responses include a stable `code`, safe `message`, and `correlationId` and `syncId` when available. Platform auth errors may use Azure's response format.

| HTTP | Code or meaning |
| --- | --- |
| 400 | `invalid_request` for invalid body, path syntax or headers |
| 401 / 403 | Authentication or partner authorisation failure |
| 404 | `partner_not_found` for an unknown or disabled partner, subject to authorisation |
| 409 | `sync_in_progress` or `idempotency_conflict` |
| 429 | Platform or API throttling of the caller, distinct from OEM throttling |
| 502 | `upstream_throttled`, `upstream_error`, or `invalid_upstream_payload` after the applicable retry or validation policy |
| 503 | `storage_unavailable` when required storage operations fail or the outcome cannot be confirmed. Retry the original key. |
| 504 | `upstream_timeout` after the bounded OEM call budget is exhausted |

## Verified OEM HTTP contracts

Both endpoints returned `200 OK` and `application/json` to an HTTPS GET without authentication headers on 2026-12-15. Each observed body was a JSON object containing two rows. These captures establish the observed response shape. Pagination, source freshness, stock semantics and provider rate limits require separate confirmation before production use.

| Partner | Source | Fixture | Bytes |
| --- | --- | --- | --- |
| `oem-a` | [OEM-A at Mocki](https://mocki.io/v1/8b48fda7-c72d-47e0-9d33-1cb958df8e9c) | [inventory.json](../mocks/oem-a/inventory.json) | 271 |
| `oem-b` | [OEM-B at Mocki](https://mocki.io/v1/0813ab00-4eaa-480b-ae6a-72c76f9f0f26) | [inventory.json](../mocks/oem-b/inventory.json) | 347 |

## OEM field mapping

Each path in the table is relative to the source JSON root. The public sync API returns a run summary. The following records belong to the canonical snapshot artifact.

| Canonical v1 field | OEM-A source | OEM-B source | Contract |
| --- | --- | --- | --- |
| Record collection | `inventory[]` | `products[]` | Required array. A present empty array is valid. |
| `partnerCode` | `manufacturer` | `supplierCode` | Required envelope identity. Validate it against the selected adapter's configured expected identity (`OEM-A` or `OEM-B`, case-insensitive). Use the configured lowercase route code in the output. |
| `sku` | `inventory[].sku` | `products[].partNumber` | Required nonblank string. Trim outer whitespace and preserve case and leading zeroes. |
| `description` | `inventory[].description` | `products[].partName` | Optional trimmed string. Missing, null or blank becomes null. A present nonstring value rejects the row. |
| `availableQuantity` | `inventory[].stock` | `products[].availability.quantity` | Required JSON integer in the nonnegative 32-bit range. Map reported quantity directly for the mock feeds. Zero is valid. |
| `locationCode` | `inventory[].warehouse` | `products[].availability.locationCode` | Required nonblank string. Trim and uppercase invariantly. |
| `unitPrice` | `inventory[].unit_price` | `products[].pricing.amount` | Optional nonnegative JSON number representable exactly as C# `decimal`. Reject out-of-range values and values that would require rounding. Confirm the meaning of OEM-B's amount before pricing use. |
| `currencyCode` | `inventory[].currency` | `products[].pricing.currencyCode` | Optional string. Trim and uppercase to three ASCII letters. Price and currency must both be present and valid or both absent/null. |
| `sourceUpdatedAtUtc` | Absent | Absent | Nullable source timestamp. Output null for these feeds. If a future adapter version supplies it, require a timezone and normalize it to UTC. |

Missing or mismatched envelope identity, missing collection, or wrong collection type invalidates the snapshot. A malformed row, missing required row value, invalid quantity, or invalid optional price pair rejects that row. For OEM-B, a missing or null `pricing` object maps to null price and currency. Reject a non-null `pricing` value of the wrong JSON type. Reject all rows that collide on `partnerCode + sku + locationCode` after identity normalization, before partner filters. The same SKU can appear at different locations or under different partners.

Set snapshot `schemaVersion` to `1` and store AEIH's `observedAtUtc` at the snapshot level using the successful fetch timestamp. Preserve this value when recovering from an archive. Neither source supplies a wire schema version or source update time. Record the adapter contract revision with the run and use the required payload shape to detect incompatible changes. Accept additive fields when the known fields remain compatible. Keep new representations or changed units behind a reviewed adapter revision.

| Partner | SKU | Location | Quantity | Price |
| --- | --- | --- | --- | --- |
| `oem-a` | `BRK-001` | `MEL` | 50 | 129.99 AUD |
| `oem-a` | `FLT-002` | `SYD` | 120 | 24.50 AUD |
| `oem-b` | `BRK-001` | `BNE` | 35 | 119.99 AUD |
| `oem-b` | `FLT-002` | `MEL` | 80 | 22.50 AUD |

These rows are the expected unfiltered outputs from the two captured fixtures. See [partner customisation](workflows/partner-customisation.md) for proposed filter scenarios.
