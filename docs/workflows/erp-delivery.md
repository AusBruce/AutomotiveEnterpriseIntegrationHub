# ERP delivery and recovery

AEIH-009A design for AEIH-009D–I. The [ingestion workflow](inventory-sync.md) remains independently replayable.

## Verified snapshot reader

AEIH-009D implements [IVerifiedSnapshotReader](../../src/AEIH.Core/Integration/IVerifiedSnapshotReader.cs) through [BlobVerifiedSnapshotReader](../../src/AEIH.Infrastructure/Storage/BlobVerifiedSnapshotReader.cs), registered by AddInventoryBlobStorage. Supply the original pinned IntegrationRunIdentity, including the hashed key. The reader derives the manifest path from partner and hash, downloads the persisted manifest again and compares its identity with the supplied pins. Callers cannot submit artifact paths or their own terminal result.

Only a terminal 200 with consistent success status and counts qualifies. The raw archive and canonical document can belong to different recorded attempts after recovery. The reader verifies both against their references and metadata, including the source digest on the snapshot. It returns the original identity, references, counts and read-only accepted rows. An empty result is eligible for downstream no-items handling. The reader performs no discovery, writes, OEM requests or delivery.

Treat InvalidSnapshotException as missing, provisional or inconsistent evidence. Defer an inaccessible store on IntegrationStorageException and propagate caller cancellation. Verification trusts the supplied identity and storage write permissions. SHA-256 detects mismatches but cannot authenticate coordinated replacement of the manifest and both artifacts. Preserve the pinned rules revision across configuration changes. Never recompute eligibility by rerunning current partner filters.

## ERP destination adapter

AEIH-009E adds the [Core port](../../src/AEIH.Core/Integration/IErpDestination.cs) and [Infrastructure adapter](../../src/AEIH.Infrastructure/Erp/ErpDestination.cs). Registration is opt-in. An assigned backend host calls `services.AddErpDestination(configuration.GetSection("ErpDestination"))`. The current Functions ingestion path has no dependency on ERP availability or credentials.

- Set `ErpDestination__Origin` to the local HTTPS origin, for example `https://localhost:7101`. Use a trusted certificate. Paths, credentials in URLs, redirects, cookies and proxies are disabled. Certificate validation remains enabled.
- Supply `ErpDestination__Token` privately from the same synthetic scoped credential as the [local ERP](../../README.md#run-the-mock-erp-locally). Grant write for submission and read for lookup. Never place the token in frontend settings or log it. Restart to rotate the configuration.
- Call `Prepare` with the verified snapshot and the caller's stable delivery UUID. Handle zero accepted rows before mapping. `ErpMappingException` means no batch can be submitted. The adapter checks the [batch bounds](../erp-api-contracts.md#batch-mapping-and-validation) and never splits or repairs data. Store the exact bytes from `CopyBody()` with the SHA-256 and original identity before sending. The adapter owns no durable state.
- Pass the prepared descriptor to `SubmitAsync` or `LookupAsync`. Each invocation makes one application attempt with the earlier of caller cancellation and five seconds, including response reads. For logs, each call represents a single attempt. Caller cancellation propagates. Treat cancellation after a possible send as uncertain.
- Only a matching completed receipt confirms evaluation. Parsed JSON responses are capped at 64 KiB, including streams without a declared size. A malformed confirmation returns `invalid_confirmation`. A lookup 404 returns `receipt_absent` with unknown outcome. Preserve uncertainty on lookup denial or unavailability. A definitive POST refusal retains HTTP status and safe classification. Only recognised, correlated conflict codes are surfaced from a 409 body. For 429 and 503, unsigned delay seconds saturate at the maximum signed 32-bit integer. No automatic retries occur.

## Local durable processor

AEIH-009F adds an opt-in [Functions worker](../../src/AEIH.Functions/DeliveryWorker.cs). Leave it disabled for normal ingestion. No ERP configuration is required then. For a synthetic local exercise, start [Azurite](../testing-strategy.md#azurite-verification), the [mock ERP](../../README.md#run-the-mock-erp-locally) and the [Development host](../../README.md#run-the-http-api-locally). Use the private destination settings above. Configure the following in the local Functions environment and restart the host.

| Setting | Value |
| --- | --- |
| `Storage__ConnectionString` | `UseDevelopmentStorage=true`. Hosted Azure environments are excluded. |
| `ErpDelivery__Enabled` | `true` to enable. Omission or `false` disables the worker. |
| `ErpDelivery__SyncIds` | Comma-separated nonzero sync UUIDs from known synthetic terminal runs, with hyphens. |
| `ErpDelivery__CutoverUtc` | An explicit UTC instant ending in Z, e.g. `2030-01-01T00:00:00Z`. Choose the actual boundary deliberately. All qualifying runs accepted at or after this time are enrolled. |

Supply at least one selection setting. Setting both takes their union. For the smallest exercise, enroll just one sync and omit the cutover. Invalid enabled settings fail startup. A scan starts immediately and then 30 seconds after each page. It examines up to 25 manifests per page, one work item per scope, sequentially. The continuation is in memory and wraps at the last page. A restart begins at the first page. Large histories increase discovery latency. Storage faults defer work to a later scan. Keep eligibility configured through recovery.

Inspect private Azurite container `integration-deliveries`. The record contains the original identity, canonical reference including counts and observation, mapping revision `mock-erp-v1`, state and attempt evidence. Compare the SHA-256 of `bodies/{deliveryId}.json` to `body.sha256` and a completed receipt’s payload hash. The processor verifies exact byte equality with the pinned mapping before reusing an orphaned body. It checkpoints the reference and first attempt in one conditional write. A crash from that point forward can produce uncertainty even if no bytes left the process. A takeover preserves the attempt and marks it uncertain. Corrupt evidence requires investigation. Never edit or delete records to trigger a resend.

**Rollback** Disable the worker and restart, or restore the prior host with delivery disabled. Preserve the private container, source evidence and ERP receipts. Check that repeated sync requests still replay the original result and delivery attempts stop advancing. Disabling the worker cannot reverse an ERP commit. No schema migration or public API change is required.

## Work discovery and ownership

1. On local startup and periodic bounded scans, reconcile terminal ingestion manifests against `integration-deliveries/mock-erp/{partnerCode}/{syncId}.json`. Start with explicitly enrolled runs or a configured cutover instant based on original acceptance time. Do not silently publish historical test runs. Until configured, leave discovery disabled. Never publish from a Blob listing of provisional snapshots.
2. Apply [ERP-05](../erp-requirements.md#mvp-business-rules). For a usable terminal manifest verify the partner, sync, attempt membership, schema, pinned revisions, original observation time, referenced raw and canonical SHA-256 values and linkage. Check counts, item and rejection lengths and canonical row validity including uniqueness. An inaccessible store defers processing. Corrupt or inconsistent evidence blocks sending and requires investigation.
3. Conditionally create one record with If-None-Match *, stable deliveryId, destination, partner, sync and original correlation IDs, snapshot reference and hash, observation, mapping revision and state. Losing creators reload the winner. A valid zero-item result ends as `no_items`. A scan repairs a crash after ingestion commit but before delivery creation.
4. Acquire a renewable lease, reread state and require both the lease ID and current ETag on every change. Only one owner advances an eligible record. Link worker shutdown and lease loss to cancellation. Stop on ownership loss. A stale worker cannot commit status, even if an external call completed.
5. Under ownership, map only verified accepted items. Save the exact immutable UTF-8 body privately, conditional on creation, and checkpoint its reference and SHA-256 before the first POST. Verify and reuse an existing artifact after an uncertain write. Never send uncheckpointed bytes. Record attempt number, start time, next eligibility, safe failure classification and receipt when confirmed. Do not log the body, keys or credentials.

## State transitions

The [processor](../../src/AEIH.Core/Integration/DeliveryProcessor.cs) performs at most one submission. For a transient refusal the recorded eligibility is the response time plus the adapter’s retry hint, or the response time without a hint. This is evidence only. Automatic retries, receipt lookup and backoff in the design below belong to AEIH-009G. Repeated scans skip settled, refused and uncertain records.

| Current event | Durable action |
| --- | --- |
| New eligible work | pending → in_progress before sending. Retry claimants must recheck state under the lease. |
| Valid 200 POST or GET | Verify [receipt invariants](../erp-api-contracts.md#receipt-invariants), then save delivered and the original receipt. Expose stale counts separately. |
| Known transient refusal such as 429 | retry_pending with a bounded next eligible time. |
| Timeout, connection loss after possible send, 5xx, cancelled in-flight call, expired in_progress ownership, lost state acknowledgement or invalid success body | Treat as confirmation_unknown. Re-read durable state first. If still uncertain, look up the original deliveryId. |
| GET receipt returns 404 | Commit may still be in flight. Only retry the same frozen request under the original identity within budget. |
| GET unavailable or unauthorised | Preserve uncertainty. Back off or require operator intervention. Never invent a success or allocate a replacement identity. |
| Receipt identity or hash mismatch on lookup | Quarantine as confirmation_unknown, disable automatic writes and investigate. |
| Definitive write refusal (400, 401, 403, 404, 409, 413, 415, 422) or invalid mapping | failed_permanent with safe reason. Escalate. Never silently remove a bad row or override a conflict. |

A failed status save leaves the last durable state authoritative. After reacquiring ownership, reconcile a possibly sent request before replay. Never rerun ingestion for delivery recovery. Only a confirmed receipt establishes delivered. A prior delivered or no_items record cannot be retried.

## Bounded recovery policy

Approved starting budget per cycle is 15 seconds, at most 5 seconds per attempt, at most two additional HTTP attempts including reconciliation. Permit up to three automatic cycles total per delivery. Use one retry owner, exponential backoff with jitter, honour Retry-After and defer waits that exceed the budget. Isolate the ERP circuit from OEM clients. Never reuse the OEM GET policy blindly for writes. Track sends durably, count a possibly sent attempt against the budget and never retry caller cancellation inline.

On exhaustion retain retry_pending or confirmation_unknown with automatic retries disabled. An authorised, audited operator action may grant another bounded cycle after checking cause and eligibility. Reconcile uncertain confirmation first. Require the same immutable input, ownership and receipt checks. Corrected data requires a new approved source run. Log partner, sync, delivery and correlation IDs, attempt, duration, status and failure class. Surface pending, failed and uncertain outcomes separately in the dashboard.
