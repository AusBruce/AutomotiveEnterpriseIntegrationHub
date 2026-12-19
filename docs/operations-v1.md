# AEIH-009I • Local operations v1

[Issue #10 and design review](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/10#issuecomment-7856329271) · [Operations OpenAPI](openapi/operations-v1.json) · [Verification](testing-strategy.md#operations-api)

## Local startup and isolation

The [native acceptance runner](backend-acceptance.md) supplies synthetic delegated tokens, scoped roles, ephemeral HTTPS, Kestrel and private Azurite storage. It works offline once the toolchain and packages are available. Use this runner for local verification. Never use a supplier URL or service credential from a browser.

The Functions routes are off by default and return 404 until enabled. To opt in on an authenticated Development host, use the existing [authentication boundary](deployment.md) with anonymous access off, `Storage__ConnectionString=UseDevelopmentStorage=true`, the configured OEM adapters and private [ERP origin and bearer](workflows/erp-delivery.md). Use a local test account. Both approved partner codes must be available for full-scope queries. The API requires no new database or migration.

| Local environment variable | Behaviour |
| --- | --- |
| `Operations__Enabled=true` | Enables the operations boundary. Requires authenticated local Development with no Azure site markers. |
| `Operations__SettingsEnabled=true` | Separately opts into the local admission switch. With this off, reads report the deployment default and PUT returns 409 supplier_locked. |
| `Operations__Suppliers__oem-a__Enabled`, `Operations__Suppliers__oem-b__Enabled` | Explicit true or false for each when settings are enabled. Initial value and deployment ceiling. Existing settings survive process restart. |
| `ErpDelivery__Enabled=true` | Required for new recovery grants together with [explicit enrollment](workflows/erp-delivery.md). Keep this off unless the selected synthetic runs are intended for delivery. |

Use the same settings configuration for every process sharing this emulator. The private `operations-settings` container stores a document per partner with the setting, actor and UTC change time. A lease covers admission or a conditional update. The lease ends before OEM HTTP. The settings ETag controls writes. The server never returns an actor ID or an internal storage reference in a setting or grant.

## API boundary

Use the existing Functions host. Prefix the paths below with **`/api/v1/operations`**. All successful operations return 200 JSON. GET has no body. The last two writes require a single JSON object of at most 1 KiB. Reject duplicate keys, unknown members, unknown or repeated parameters, duplicate singleton headers and implicit type conversions.

| Method and path | Input | Response | Permission |
| --- | --- | --- | --- |
| GET `/overview` | Optional partnerCode, fromUtc, toUtc | Overview | Read |
| GET `/suppliers` | SupplierQuery | `Page<Supplier>` | Read |
| GET `/supplier-inventory` | InventoryQuery | `Page<InventoryItem>` | Read |
| GET `/runs` | RunQuery | `Page<Run>` | Read |
| GET `/runs/{syncId}` | Required partnerCode | RunDetail | Read |
| GET `/deliveries/{deliveryId}` | Required partnerCode | DeliveryDetail | Read |
| GET `/runs/{syncId}/artifacts/{kind}` | Required partnerCode, kind is raw, canonical, rejections or receipt | Evidence | Read + Inspect |
| PUT `/suppliers/{partnerCode}/settings` | If-Match and SetSupplier | Setting | Read + Settings |
| POST `/deliveries/{deliveryId}/recoveries` | Required partnerCode query and Recover | Grant | Read + Recover |

**Authorisation.** Reuse [ApiAccess](../src/AEIH.Functions/Http/ApiAccess.cs) issuer, signature, audience and lifetime checks. For these routes require a delegated JWT with exact space-delimited `scp` token `Operations.Access`, one nonzero UUID `oid` and exact signed `roles` values `Operations.Read.{partnerCode}`, `Operations.Inspect.{partnerCode}`, `Operations.Settings.{partnerCode}` and `Operations.Recover.{partnerCode}` as specified above. Intersect roles on the same partner. No app-only access, local anonymous fallback, caller-supplied actor or implicit permissions from sync. Disable operations in anonymous-only hosts. Store the verified tenant and actor context in audit logs. The single configured tenant makes `oid` the grant actor UUID.

Compute the allowed registered partners before any listing, lookup, aggregation, paging or evidence fetch. Start with configured `oem-a` and `oem-b`. No route permission gives 403. Explicit out-of-scope list filters give 403. For individual resources with route access, return the same 404 for missing, unknown and inaccessible targets, including mismatched partner/UUID pairs. Deny before reading a forbidden prefix. Never derive authorisation from supplier enablement.

**Compatibility.** Keep [health and manual sync](api-contracts.md) exactly as specified, including `Inventory.Sync.{partnerCode}`, empty `{}`, Idempotency-Key, correlation, replay, 409 and Retry-After. No second sync route. Preserve the [ERP API](erp-api-contracts.md), its service credential and SQLite ownership. The separate [operations document](openapi/operations-v1.json) adds the nine operations. The two legacy snapshots and the [009H pin](../tests/backend/contracts.py) remain unchanged. Review any future baseline changes explicitly.

## Requests and reads

Use nonzero hyphenated UUIDs for resource and action IDs, lowercase on output. Preserve original correlation IDs. UTC instants use ISO 8601 seconds, optional 1–7 fractional digits and Z. Partner codes are 1–64 ASCII letters, digits or hyphens, normalised lowercase. Dates filter original acceptance using `fromUtc <= acceptedAtUtc < toUtc`. Omitted bounds are open. Reject empty values, invalid dates and inverted or equal bounds.

- **PageQuery** accepts optional `page` 1–2147483647 default 1, `pageSize` 1–100 default 25, `sort` and `direction` asc or desc. Use checked 64-bit offsets. **Page<T>** returns `{items:T[], page, pageSize, totalCount, totalPages}`. Count authorised matches before slicing. Empty totals give zero pages. Beyond end returns empty items with original totals. Each request reads current data. Changes can shift subsequent pages.
- **SupplierQuery** adds optional partnerCode and search. Sort partnerCode by default or displayName, ascending then partnerCode ascending. Get registered names via ERP GET `/api/v1/suppliers` constrained to each authorised code. Join the approved local configuration and latest terminal ingestion by acceptance order. Missing expected ERP registration is a dependency inconsistency. No invented supplier or default success.
- **InventoryQuery** adds optional partnerCode, search, warehouseCode (trim, invariant uppercase, 1–64), inclusive minQuantity and maxQuantity (integers 0–2147483647, minimum ≤ maximum). Sort ascending by sku by default or inventoryId, partnerCode, warehouseCode, availableQuantity or observedAtUtc. Always tie-break by inventoryId ascending. Both searches follow ERP literal substring semantics, trimmed 1–128 characters, ASCII case folding, supplier code/name or SKU/description respectively. Combine filters with AND.
- Send only validated parameters over authenticated HTTPS to ERP GET `/api/v1/supplier-inventory`. Force the partner filter for a single permitted supplier. Unfiltered paging requires access to the entire configured ERP credential scope. For a proper multi-partner subset require one explicit permitted partner or return 400 `partner_required`. Reject unexpected returned partners. Never filter an already paged broad response. Use the fixed local origin and backend-only bearer. The mock supports one credential, so restrict the query adapter to the two GET operations even when delivery shares its token.
- **RunQuery** adds optional partnerCode, fromUtc, toUtc, ingestionStatus and deliveryState. Match exact enum values below. Sort only by acceptedAtUtc, default desc, then partnerCode and lowercase syncId ascending using ordinal comparison. Overview uses this default order. Example GET `/api/v1/operations/runs?partnerCode=oem-a&deliveryState=confirmation_unknown&page=1&pageSize=25`.

**Bounded lookup.** List only authorised partner prefixes of `integration-runs` (key-hash names) and `integration-deliveries/mock-erp` (sync UUID names). For delivery UUID lookup scan only the requested partner's delivery prefix, then verify the corresponding manifest. Validate names, identity, revisions and linked records. Join by partner and sync ID. Conflicting duplicates fail closed. Cap each request at 250 manifests and 250 deliveries across all selected partners, 25 per listing page, 32 MiB cumulative metadata and four parallel reads. Probe for continuation at the cap. Return 503 `query_limit_exceeded` if completeness cannot be proven, including a possible missing UUID. Never return a partial total or false 404. Apply filters after scoping and before paging. Blob reads span a time window. Pin each read by ETag, retry a changed join once within budget, then 503. Measure calls, bytes and latency at 25, 250 and 251 records before proposing a rebuildable index.

## Response DTOs

Fields are required unless marked `?`, which means present and nullable. IDs are UUIDs except inventoryId. Counts are nonnegative integers. Use separate public DTOs, never persistence objects.

| DTO | Fields and meaning |
| --- | --- |
| Overview | `{readAtUtc, totalRuns, ingestionCounts, deliveryCounts, lastSuccessfulObservationUtc?, lastReceiptCompletedAtUtc?, recentRuns:Run[]}`. Each count map includes every respective enum with zeros. Each sums to totalRuns. Return up to ten recent runs. Maxima come from verified successful observations and confirmed receipts in scope. Read time conveys no source freshness guarantee. |
| Supplier / Setting | Supplier `{partnerCode, displayName, setting:Setting, lastOutcome:Run?}`. Setting `{partnerCode, enabled:boolean, version:string, updatedAtUtc?}`. Version is an opaque strong entity tag for the setting only. |
| InventoryItem | `{inventoryId, partnerCode, sku, warehouseCode, availableQuantity, description?, unitPrice?, unitPriceText?, currencyCode?, sourceUpdatedAtUtc?, observedAtUtc, updatedAtUtc}`. Preserve [ERP types and nullability](openapi/mock-erp-v1.json), including exact decimal display text. |
| Run | `{partnerCode, syncId, correlationId, acceptedAtUtc, observedAtUtc?, ingestionStatus, ingestionCode?, counts?, deliveryId?, deliveryState, quarantined}`. Counts are `{received, accepted, filtered, rejected}`. No manufactured zero counts. |
| RunDetail | Run plus `{ingestionHttpStatus?, attemptIds:uuid[], adapterRevision, rulesRevision, delivery:DeliveryDetail?}`. Preserve ingestion attempt order. |
| DeliveryDetail | `{partnerCode, syncId, correlationId, deliveryId, deliveryState, quarantined, attempt, postAttempts, automaticCycles, cycleAttempt, isLookup, startedAtUtc?, nextEligibleAtUtc?, autoEnabled, code?, statusCode?, retryAfterSeconds?, mappingRevision, payloadHash?, receiptSummary?, grantCount}`. Last attempt and cumulative counters only. No fabricated attempt timeline. |
| ReceiptSummary | `{completedAtUtc, received, inserted, updated, unchanged, stale}`. Only expose on a verified matching completed receipt. Full receipt requires Inspect. |

Ingestion values are `in_progress` (no terminal result), `succeeded`, `partially_succeeded`, `failed`. Delivery values mirror `pending`, `in_progress`, `retry_pending`, `confirmation_unknown`, `failed_permanent`, `no_items`, `delivered`. Add query-only `not_recorded` for successful ingestion without a delivery record and `not_applicable` for nonterminal or failed ingestion without one. Quarantine remains a flag. A delivered record must match the original partner, sync, delivery, correlation, frozen hash, accepted count, receipt status and counter invariants. Inconsistent evidence fails the read. Neither ingestion 200 nor a missing receipt proves an ERP outcome.

The example run query above could return this synthetic page. The two accepted items remain unconfirmed.

```json
{
  "items": [{
    "partnerCode": "oem-a",
    "syncId": "9a1bb70b-3d08-4fdb-8579-83b485ce22f1",
    "correlationId": "41024c4d-874b-4c7c-8712-92d599cef89e",
    "acceptedAtUtc": "2026-12-19T01:00:00Z",
    "observedAtUtc": "2026-12-19T01:00:01Z",
    "ingestionStatus": "succeeded",
    "ingestionCode": "succeeded",
    "counts": {"received": 2, "accepted": 2, "filtered": 0, "rejected": 0},
    "deliveryId": "67b56120-fc5a-4abd-b356-1151352e2d41",
    "deliveryState": "confirmation_unknown",
    "quarantined": false
  }],
  "page": 1, "pageSize": 25, "totalCount": 1, "totalPages": 1
}
```

## Protected evidence

**Evidence** is `{partnerCode, syncId, deliveryId?, kind, data}`. Resolve only committed references linked to the authorised run. Verify identity, checksums and receipt invariants before returning data. Allow failed ingestion's verified raw checkpoint and stored rejections. Never use provisional canonical data. GET evidence makes no ERP calls.

- **raw** returns `{sha256, byteLength, text, truncated, redacted}`. Use a synthetic-only UTF-8 preview capped at 16 KiB on a character boundary after escaping controls. JSON string only, no HTML rendering. Show allowlisted fixture fields only. For malformed JSON mask value tokens and unknown content, retaining safe structural text. If safe rendering cannot be guaranteed return a fixed withheld marker. Never stream arbitrary bytes.
- **canonical** returns `{sha256, observedAtUtc, counts, items:Page<CanonicalItem>}` in snapshot order. CanonicalItem is `{partnerCode, sku, locationCode, availableQuantity, description?, unitPrice?, currencyCode?, sourceUpdatedAtUtc?}`. **rejections** returns `Page<Rejection>` by zero-based index with `{index, wireErrors:[{field,code}], validationErrors:string[]}`, allowlisted names and codes only. These two kinds alone accept page and pageSize.
- **receipt** returns the immutable [ERP Receipt](erp-api-contracts.md#receipt-invariants) including original IDs, status, payloadHash, counters and completedAtUtc. No saved receipt gives 404 without changing state.

Cap source reads at 5 MiB raw and 32 MiB canonical, enforced while reading. Cap encoded Evidence at 512 KiB. Exceeding a cap gives 422 `evidence_too_large`. An absent optional reference gives 404. A dangling committed reference or hash mismatch gives 502 `invalid_evidence`. No blob links, key hashes, credentials, upstream exceptions or payload logging. Use no-store and nosniff.

## Decisions for writes

**Supplier enablement.** [Logic Apps](workflows/inventory-sync.md) owns scheduled selection. [Deployment configuration](workflows/partner-customisation.md) owns registration and routing. Use a local-only additional gate for admission of new sync keys. No changes to schedules, ERP suppliers, URLs, adapters, filters or credentials.

- Persist one private Azurite setting per registered partner, outside ingestion and delivery containers. Initialise explicitly from approved local configuration using conditional creation. Preserve it across restart. Fail closed on unavailable or corrupt configuration. Return effective enablement, which requires both deployment permission and the local flag. Reject an attempt to override a deployment restriction with 409 `supplier_locked`.
- **SetSupplier** accepts only `{"enabled":false}` or true. Require one strong `If-Match` from the supplier setting. Return Setting and ETag. Persist with Blob ETag concurrency, actor and UTC change time. Missing precondition gives 428, stale gives 412. Same value and current version is a no-op. Reject wildcard tags. Serialise admission of new keys against changes under a per-partner lease held only through claim creation.
- Disabled new keys return the existing sync 404 `partner_not_found` before fetching or creating a run. Preserve original-key terminal replay, active 409, interrupted-run resumption, history and existing delivery recovery. Re-enabling triggers no sync.

**Recovery.** **Recover** accepts only `{"actionId":"59341c7a-b008-40d7-bd36-93ec60758fff","expectedAttempt":3}`. Require a fresh action UUID per intent and positive Int32 cumulative attempt. Derive actor from the principal and original identity from scoped evidence. No mode, destination, actor, body or replacement key from the caller.

1. Require local delivery enabled and original run enrolled. Delegate to [OperatorRecovery](../src/AEIH.Core/Integration/OperatorRecovery.cs) with a trusted partner authoriser. Under the existing lease recheck matching delivery and attempt, due time, exhausted three automatic cycles, automation off, closed circuit, no quarantine and state retry_pending or confirmation_unknown.
2. Grant one [009G cycle](workflows/erp-delivery.md) with atomic actor/action/time checkpoint. Uncertainty starts with GET. Only the existing policy may replay the frozen bytes after 404. A permanent refusal of that replay preserves uncertainty and quarantine. No OEM fetch, new identity, direct ERP command or forced override.
3. Return 200 **Grant** `{partnerCode, syncId, deliveryId, actionId, expectedAttempt, grantedAtUtc, outcome:"granted"}` only from a durable matching grant. Repeating the same delivery/action/actor/attempt returns that same acknowledgment, even after completion, with no send. Other reuse gives 409 `action_conflict`. Read delivery detail for current state. After a timeout retry only the identical intent.
4. Busy or in-progress gives 409 `recovery_busy`, changed attempt gives `stale_attempt`, all other ineligible cases give `recovery_ineligible` (including delivered, no_items, pending, permanent, quarantine, not due and circuit open). No rejected action changes evidence or sends HTTP. The processor checks frozen bytes under the delivery lease before saving the grant. Invalid operator evidence gives 502 invalid_evidence without changing delivery state or calling ERP. A racing duplicate rereads the same delivery up to five times. A still-busy response is safe to repeat with the original action ID.

## Error and verification contract

Optional singleton `X-Correlation-ID` UUID, generated when missing or malformed. Echo the request ID on every operations response. Reject malformed values. Errors use `{code:string, message:string, correlationId:uuid}` with fixed safe messages. Use 400 `invalid_request` for invalid IDs, syntax, filters, headers and paging, 401 `unauthorized` with Bearer challenge for invalid/missing authentication, 403 `forbidden`, 404 `not_found`, 412 `version_mismatch`, 413 `payload_too_large`, 415 `unsupported_media_type`, 422 `validation_failed` for missing or invalid body fields, 428 `precondition_required`, 429 `rate_limited`, 500 `internal_error`, 502 `invalid_upstream_response` for malformed ERP data or service credential rejection, 503 `storage_unavailable` or `erp_unavailable`, 504 `timeout`. Specific codes above take precedence. Forward only validated Retry-After seconds on 429/503. Link disconnect cancellation throughout. Use 10 s reads/settings and 30 s recovery request budgets, retaining 009G's own 15 s cycle. A timeout never proves failure.

| AC / TC | Acceptance proof |
| --- | --- |
| 01 | Overview with one forbidden partner, pending, unknown, no_items and absent records. Reconcile separate totals and freshness to scoped evidence. |
| 02 | Registered names, latest outcome, denied/unknown PUT, stale version, restart, disable racing a new key, replay and override rejection. |
| 03 | Real ERP HTTP with restricted token scope, literal wildcard search, warehouse, quantity sort, exact price and beyond-end page. |
| 04 | Mixed run statuses, time boundaries, equal timestamps, authorised totals, duplicate parameters and deterministic pages. |
| 05 | Both UUID lookups, missing and cross-partner 404, duplicate identity, malformed record, storage failure and scan ceiling. |
| 06 | Inspect denial before artifact reads, malformed preview, oversize, corrupt and missing references, receipt provenance and log canaries. |
| 07 | Actual exhausted 009G grant, lookup first, concurrent duplicates, lost acknowledgment, one audit entry and original IDs. |
| 08 | Parameterise all denied, busy and ineligible states, assert unchanged durable evidence and zero outbound calls. |
| 09 | Invalid IDs and bounds, maximum page, cancellation, ERP and Blob failures, safe response schema and no leaked totals. |
| 10 | Compare approved snapshots unchanged, test the operations schema and broken copies, exercise live health, manual sync, replay, partial results and 409. |

## Rollback

Stop admission of new requests and disable local delivery before reverting. Disabling the admission switch restores ordinary ingestion for all configured adapters, including suppliers disabled by the local switch. Keep those suppliers paused at the caller until deployment policy is reconciled. Disable operations and restore the previous Functions build. Retain all private settings, manifests, frozen bodies, receipts and grants. Verify legacy health and replay. Restore delivery only after checking enrollment and reader compatibility. No ERP schema rollback is needed.
