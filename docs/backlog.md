# Jira delivery backlog

AEIH-001 is the documentation ticket. AEIH-002 through AEIH-008 are proposed follow-on tickets. Dependencies are listed where they affect delivery order.

## AEIH-001 — Establish the OEM Integration Platform Foundation

Acceptance criteria

- The README and eleven requested documentation files are present and cross-linked.
- The repository baseline identifies the four projects, reference direction, direct packages and current test coverage.
- The target design specifies the standard routes, both external mock contracts, canonical data, partner adapters, raw archives, workflow scheduling and recovery, managed identities, observability and delivery controls.
- Each planned ticket has measurable acceptance criteria. The existing solution build and tests are executed and their results reported.
- Existing projects and source remain intact. Azure resources are not provisioned.

## AEIH-002 — Define canonical inventory and validation

Depends on AEIH-001. Proposed next implementation ticket.

Acceptance criteria

- Core defines a canonical v1 inventory record with the fields, composite identity and UTC semantics in the API contract.
- xUnit tests cover a valid record, zero stock, negative and out-of-range stock, missing required values, invalid timestamps and duplicate canonical keys.
- Validation produces deterministic row decisions and safe rejection codes. A rejected row can be reported without invalidating a valid sibling.
- Core builds without any dependency on Azure SDKs or Infrastructure. The solution builds and tests pass.

## AEIH-003 — Integrate both external OEM mock APIs

Depends on AEIH-002.

Acceptance criteria

- Two separately configured external HTTPS mock APIs serve the approved, distinct synthetic schemas. Each has an owner and a versioned fixture set.
- The corresponding typed C# adapters produce the documented canonical mapping. OEM A subtracts reservations and filters warehouses. OEM B maps facility codes, normalizes offset timestamps and filters inactive items.
- Requests use configured endpoints and HttpClientFactory, propagate cancellation, honour 429 Retry-After within budget, and retry eligible HTTP 500, connection failures and timeouts within configured limits.
- Tests distinguish malformed or incompatible envelopes, missing row fields, negative quantities and additive schema changes. All upstream fixtures remain synthetic.

## AEIH-004 — Add raw archives, durable runs and idempotency

Depends on AEIH-002. Integrates with AEIH-003 and AEIH-005.

Acceptance criteria

- Complete eligible OEM response bytes are stored unchanged before parsing, including malformed JSON. The private archive has a checksum and is correlated with a run.
- Concurrent equivalent requests share one durable run. In-flight duplicates and terminal replays follow the API contract without repeated processing or writes.
- Fault tests cover interrupted or ambiguous writes at each checkpoint, lease takeover and stale worker fencing. Recovery reuses completed artifacts and terminal success is recorded only after required writes.
- The storage design uses managed identity in Azure, least-privilege data access and retention that supports the published deduplication window.

## AEIH-005 — Implement the standard HTTP endpoints

Depends on AEIH-002 through AEIH-004 for the end-to-end sync.

Acceptance criteria

- Functions exposes both documented routes in the existing project. Host tests verify health and sync paths, correlation headers, status mappings and response shapes.
- The sync route validates its inputs and partner authorisation, and accepts no caller-supplied URL. An unauthorised cloud caller cannot reach the health or sync handler.
- A run containing valid and invalid rows returns a partial summary with correct counts. Oversized or invalid envelopes fail with the defined error. Empty or all-filtered valid feeds yield empty results.
- Replay and concurrent request tests confirm the same-key contract, including reuse after a lost response and distinction between upstream and platform throttling.

## AEIH-006 — Orchestrate scheduled partner sync in Logic Apps

Depends on AEIH-005. Azure smoke execution also depends on AEIH-007.

Acceptance criteria

- A parameterized Logic Apps Consumption workflow uses Recurrence, a stable per-partner key per schedule occurrence, bounded parallelism, and managed-identity HTTP calls.
- The workflow disables HTTP action retries and has explicit Try, Catch and aggregation run-after paths. Its summaries distinguish success, partial success, skips and failure.
- A test run with a failed partner leaves the healthy partner's result intact. Simulated timeout and partial HTTP 200 outcomes reach the expected operational paths.
- A targeted retry reuses the affected partner's key when recovery is appropriate and does not rerun the successful partner.

## AEIH-007 — Deliver Azure infrastructure and CI/CD

Enables Azure environment checks for AEIH-003 through AEIH-008. Coordinate initial deployment with the Functions entry point and leave scheduling disabled until validation.

Acceptance criteria

- Environment-parameterized Bicep covers the .NET 10 Functions host, Storage, Logic Apps Consumption, identities and roles, Application Insights, diagnostics and alerts.
- PR CI builds, tests and validates infrastructure. A protected GitHub Actions deployment uses OIDC, reviews what-if and deploys the Functions artifact and matching workflow definitions.
- An approved development deployment demonstrates allowed and denied authentication, identity-based storage access, correlation across services, and the rollback procedure.
- Schedules stay disabled until both mock syncs and a partial-failure workflow smoke test have passed.

## AEIH-008 — Verify operational readiness

Depends on AEIH-003 through AEIH-007.

Acceptance criteria

- An approved development exercise covers both external OEMs and every failure in the requirements, including partial workflow failure and lost responses.
- Operators can trace a sampled sync by partner and correlation ID from workflow history to Function telemetry, manifest and raw archive without retrieving payloads through logs.
- A drill exercises same-key recovery, targeted workflow recovery, schedule pause and resumption, and escalation for terminal schema errors.
- Owners sign off on cadence, retention, alert thresholds, approved replay procedures and escalation contacts, with evidence linked to the ticket.
