# API contracts

These are proposed v1 contracts. All timestamps are ISO 8601 UTC. Azure calls use HTTPS and Entra bearer tokens. The deployed Function App requires authentication for both routes. Authorisation for sync includes access to the requested partner. Local development may use the Functions emulator without Azure authentication.

## GET /api/health

Authenticated liveness check. Returns `200 OK` with `{"status":"ok"}` when the API handler can respond. It does not probe OEMs or Storage. Monitor dependency health and last successful sync separately.

## POST /api/v1/inventory/{partnerCode}/sync

Runs one bounded inventory snapshot synchronously. The route takes a configured partner code such as `oem-a` or `oem-b`, normalized to lowercase. Use JSON request body `{}` and `Content-Type: application/json`. Reject unknown fields, including endpoint overrides.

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

On `200`, `status` is `succeeded` or `partially_succeeded`. Counts partition the source rows. Reject invalid rows before applying filters. Accepted rows have been persisted in the canonical artifact. Sync responses return summary counts. Error responses include a stable `code`, safe `message`, and `correlationId` and `syncId` when available. Platform auth errors may use Azure's response format.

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

## Canonical inventory record v1

| Field | Rule |
| --- | --- |
| `partnerCode` | Configured lowercase code |
| `sku` | Nonblank string. Preserve leading zeroes and case unless partner mapping explicitly specifies otherwise. |
| `locationCode` | Nonblank normalized location string |
| `availableQuantity` | Required nonnegative 32-bit integer. Zero is valid. |
| `sourceUpdatedAtUtc` | Required source timestamp with timezone, normalized to UTC |

A snapshot uses schema version `1` and the composite identity `partnerCode + sku + locationCode`. Reject all rows that collide on this identity after mapping. Optional additive OEM fields are tolerated. Changed required fields, types or units require fixture review and an explicit adapter change. See [partner mapping examples](workflows/partner-customisation.md).
