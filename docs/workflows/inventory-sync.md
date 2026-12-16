# Inventory sync workflow

## Schedule and orchestration

Use an Azure Logic Apps Consumption Recurrence trigger. Start with an hourly UTC schedule in development, subject to OEM limits and owner approval. Set an explicit start time, cap trigger concurrency at one where supported, and bound per-partner fan-out. Begin with parallelism of two for the two mock partners. Track missed schedules through last-success monitoring.

1. Read the enabled partner list from deployment-managed configuration. For each partner, derive an idempotency key from the environment, partner and logical UTC schedule occurrence. Establish that occurrence once per run and preserve the key for recovery. For a manual fresh snapshot, use a new key.
2. In each partner's **Try** scope, call the standard sync route using the Logic App managed identity and capture the correlation ID, HTTP status, sync ID when returned, and counts. Disable automatic retries on this HTTP action. Inspect a `200 partially_succeeded` result explicitly.
3. Run **Catch** after Try fails or times out. Record a sanitized failure with the run and partner IDs, the key and the available correlation information. Record skipped branches explicitly. Let other partners finish.
4. Run the final aggregation after all partner branches settle. Persist or emit one sanitized outcome per partner and one workflow summary. Use `succeeded` when all branches succeed cleanly, `partially_succeeded` when usable results coexist with rejections or failed branches, and `failed` when no branch produces a usable result. Alert on partial or failed outcomes and on aggregation failures. Business outcomes must remain visible even when a caught exception leaves the underlying workflow execution marked successful.

[Recurrence schedules](https://learn.microsoft.com/en-us/azure/logic-apps/concepts-schedule-automated-recurring-tasks-workflows) · [Scopes and run-after conditions](https://learn.microsoft.com/en-us/azure/logic-apps/error-exception-handling)

## Function processing

1. Authorise the partner, validate the request, and claim or read the durable run. A concurrent duplicate receives `409 sync_in_progress`. A terminal duplicate receives the same recorded outcome.
2. Fetch the configured OEM snapshot unless a complete archive already exists for this run. Use a typed client with cancellation. Neither verified mock currently supplies a source schema identifier.
3. Conditionally archive the original completed response body before deserialisation. Save the checksum, retrieval timestamp and content type separately. Keep the pinned adapter revision in the run record and leave malformed JSON bytes intact.
4. Verify the envelope identity and collection, map rows to the [canonical contract](../api-contracts.md#oem-field-mapping), validate required values and detect duplicate canonical keys before applying filters. Persist the canonical artifact for usable results. Record rejected rows using safe error codes and source row positions. Use the recorded retrieval time as `observedAtUtc` and preserve null source update timestamps.
5. Commit the terminal manifest and return the recorded outcome. For storage faults, fail closed and leave recovery evidence wherever Storage or telemetry is available.

## Failure behaviour

| Condition | Response and recovery |
| --- | --- |
| Duplicate or lost response | Repeat the same key. Recover an interrupted nonterminal run using the existing archive when available. Return the existing terminal outcome without a fresh fetch. |
| OEM 429 | Honour `Retry-After` within budget. If the delay exceeds the remaining budget or attempts are exhausted, return `502 upstream_throttled`. |
| OEM 500 or connection failure | Retry transient GET failures within budget, then return `502 upstream_error`. |
| OEM circuit open | Fail fast as `502 upstream_error` for that partner. Let the configured circuit recovery probe assess upstream health. |
| OEM timeout | Retry within budget. Return `504 upstream_timeout` after exhaustion. Treat caller cancellation separately and allow same-key recovery. |
| Malformed JSON or incompatible envelope | Archive first. Return `502 invalid_upstream_payload` and alert on schema incompatibility. For valid JSON with additive fields, proceed if all known contract rules still hold. |
| Missing row fields, negative stock or duplicate canonical IDs | Reject affected rows and persist eligible rows. If every source row is invalid, return `502 invalid_upstream_payload`. |
| Archive, result or state write failure | Return `503` when storage prevents a confirmed outcome. Resume the same key after recovery and reconcile deterministic artifacts. |
| One partner or aggregation fails | Keep successful manifests. Use workflow history and partner outcomes to rerun only the affected work. |

The [OEM HTTP pipeline](../architecture.md#oem-http-resilience) defaults to 30 seconds including waits and up to three attempts of eight seconds each. The future end-to-end workflow budget is 60 seconds. Leave time for Storage writes and the response, and configure the Logic Apps HTTP timeout to cover the function budget within platform limits. Keep automatic retries on the Logic Apps HTTP action disabled. Bound Storage SDK retries within the remaining workflow budget and verify timing in development before enabling schedules.
