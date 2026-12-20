# Jira delivery backlog

AEIH-001–008 cover the foundation and cloud work. See the [Sprint 2 backlog](sprint-2-backlog.md) for AEIH-009A–I, AEIH-010, AEIH-011A–G and AEIH-012. AEIH-009A is approved with amendments. AEIH-009B and AEIH-009C are in review. AEIH-009C provides the transactional ERP destination. AEIH-013 reserves optional local containerisation. [AEIH-014](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/33) reserves distributed tracing for after integration development and AEIH-012 acceptance.

The Sprint 1 checkpoint also includes AEIH-005-FIX-001 (local development authentication startup, completed) and AEIH-AUDIT-001 (technical audit, completed). The audit verified the local build, 162 application tests and five Azurite tests. Deployed controls remain outside that evidence.

## AEIH-001 — Establish the OEM Integration Platform Foundation

Acceptance criteria

- The README and eleven requested documentation files are present and cross-linked.
- The repository baseline identifies the four projects, reference direction, direct packages and current test coverage.
- The target design specifies the standard routes, both external mock contracts, canonical data, partner adapters, raw archives, workflow scheduling and recovery, managed identities, observability and delivery controls.
- Each planned ticket has measurable acceptance criteria. The existing solution build and tests are executed and their results reported.
- Existing projects and source remain intact. Azure resources are not provisioned.

## AEIH-002 — Requirements Engineering and API Contracts

Depends on AEIH-001. This ticket covers contract verification, fixtures and documentation.

| Jira subtask | Acceptance criteria |
| --- | --- |
| Verify the two external OEM APIs | Both supplied HTTPS URLs are queried. Document the observed method, status, content type, envelope, row count and absent metadata. If an endpoint is unreachable, record the blocker and leave its fixture absent. |
| Capture verified regression fixtures | Save each successful JSON response body unchanged in the requested partner directory. Verify both files parse and match the captured bytes. |
| Define canonical mapping and public routes | Map every observed source field, identify required and nullable data, define normalization and duplicate handling, and document expected unfiltered rows. Specify auth, request headers, summaries, status codes and replay semantics for both routes. |
| Define platform responsibilities and failure behaviour | Document adapters, Functions, Logic Apps, Blob Storage, Application Insights, managed identity, Bicep and GitHub Actions. Assign detection, outcome and recovery for each requested failure. |
| Verify the repository baseline | Run the solution build and tests, record the results and scaffold coverage, preserve the existing project files and avoid cloud changes. |

## AEIH-003 — Implement canonical inventory validation and OEM adapters

Depends on AEIH-002. The Core contract and the two mock feed adapters are delivered incrementally.

| Subtask | Acceptance criteria |
| --- | --- |
| AEIH-003A | Canonical records, typed composite keys, required field and price validation, UTC normalization and snapshot duplicate rejection are covered by Core tests. |
| AEIH-003B | OEM-A validates its identity and array and maps the captured flat rows to validated inventory. |
| AEIH-003C | OEM-B validates its identity and array and maps nested availability and optional pricing. |
| AEIH-003D | The adapter interface separates fetching original bytes from transformation. Both adapters register through DI and resolve by normalized partner code. Stub tests cover one-attempt HTTP failures, response size, timeouts and cancellation. |
| AEIH-003E | Implemented. Eligible GET retries respect Retry-After and the total budget. Tests verify deadline enforcement, cancellation during retry waits, isolated circuits and redacted structured logs. |

Acceptance criteria

- Core defines the canonical record and composite identity in the [mapping contract](api-contracts.md#oem-field-mapping) without depending on Azure SDKs or Infrastructure. Tests cover required fields, quantity bounds, optional decimal prices and currency pairs, null source timestamps, valid UTC conversion when a future source supplies a timestamp, and duplicate canonical keys.
- Both configurable typed adapters validate the source identity and produce all four expected canonical rows from the captured fixtures. Partner allowlist tests distinguish filtered records from validation rejections. A rejected row does not invalidate a valid sibling.
- Requests use configured endpoints and HttpClientFactory, propagate cancellation, and preserve status and Retry-After data. AEIH-003E adds [the bounded retry and circuit policies](architecture.md#oem-http-resilience) and verifies them with stub handlers.
- Tests distinguish malformed or incompatible envelopes, missing row fields, negative quantities and additive schema changes. Use a stub HTTP handler in deterministic tests. Both approved external URLs are checked separately during development smoke testing.

## AEIH-004 — Implement Azure Blob Storage, durable integration runs, idempotency and orchestration

Depends on the canonical contract in AEIH-002. Integrates with AEIH-003 and AEIH-005.

Implemented and verified against Azurite. Azure deployment, container provisioning, managed identity verification and lifecycle policy configuration remain part of AEIH-007.

Acceptance criteria

- Complete eligible OEM response bytes are stored unchanged before parsing, including malformed JSON. The private archive has a checksum and is correlated with a run.
- Concurrent equivalent requests share one durable run. In-flight duplicates and terminal replays follow the API contract without repeated processing or writes.
- Fault tests cover interrupted or ambiguous writes at each checkpoint, lease takeover and stale worker fencing. Recovery reuses completed artifacts and terminal success is recorded only after required writes.
- The storage design uses managed identity in Azure, least-privilege data access and retention that supports the published deduplication window.

## AEIH-005 — Implement the standard HTTP endpoints

Depends on AEIH-002 through AEIH-004 for the end-to-end sync.

The HTTP routes, request validation, Entra bearer authentication and partner role checks are implemented. Azure App Service authentication and role assignment verification remain part of AEIH-007.

Acceptance criteria

- Functions exposes both documented routes in the existing project. Host tests verify health and sync paths, correlation headers, status mappings and response shapes.
- The sync route validates its inputs and partner authorisation, and accepts no caller-supplied URL. An unauthorised cloud caller cannot reach the health or sync handler.
- A run containing valid and invalid rows returns a partial summary with correct counts. Oversized or invalid envelopes fail with the defined error. Empty or all-filtered valid feeds yield empty results.
- Replay and concurrent request tests confirm the same-key contract, including reuse after a lost response and distinction between upstream and platform throttling.

## AEIH-006 — Orchestrate scheduled partner sync in Logic Apps

Partially implemented, deferred. The Technical Lead reports that the standalone OEM-A Logic Apps workflow was manually verified in Azure. Its definition has not yet been added to this repository. Import and review a sanitised definition before claiming reproducibility. Multi-partner orchestration and failure isolation remain unverified. The full workflow depends on AEIH-005 and the managed environment on AEIH-007.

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

## AEIH-014 — OpenTelemetry & End-to-End Distributed Tracing

[GitHub Issue #33](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/33) · Enabler · P1 · Future backlog · Not started · Unassigned and unestimated.

**Start gate** — Complete current integration development and obtain owner acceptance of [AEIH-012 — Full-stack acceptance](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/20) before starting AEIH-014.

As an operator, I want to trace a supplier sync from its HTTP request to the ERP receipt so I can locate delays, diagnose failures and verify recovery without opening business payloads.

**Scope** — Extend the [existing conditional OpenTelemetry registration](../src/AEIH.Functions/Program.cs) in the .NET isolated Azure Functions worker. Reuse the Azure Monitor exporter for Application Insights. AEIH-007 owns infrastructure and AEIH-008 owns operational readiness drills. This ticket covers instrumentation, investigation and verification. Preserve [API correlation and idempotency](api-contracts.md), [operations access](operations-v1.md) and [ERP delivery semantics](workflows/erp-delivery.md).

**Ready** — After the start gate, inventory the HTTP, messaging, storage and ERP boundaries actually in use. Agree on telemetry fields, sampling, volume and cost limits, synthetic fixtures and a verification environment. Follow the [Definition of Ready](definition-of-ready.md).

### Acceptance criteria and verification

| AC / test | Observable outcome |
| --- | --- |
| 01 · Signals | For a synthetic sync, capture structured logs, metrics and traces from the isolated worker. Verify custom `ActivitySource` spans for business steps such as validation, checkpointing and delivery. Check that automatic instrumentation and custom spans do not double-count requests or dependencies. |
| 02 · Propagation | Follow W3C Trace Context across inbound and outbound HTTP, existing message producers and consumers, Blob operations and ERP calls. Verify parentage or span links across deferred work and restarts. Show the Trace ID and the distinct Business Correlation ID (`X-Correlation-ID`) in correlated telemetry. A same-key replay preserves the original business ID even when the Trace ID changes. |
| 03 · Failures and recovery | Inject a dependency failure, timeout and lost ERP response. Distinguish ingestion from delivery, individual retries from terminal outcomes, and uncertainty from confirmed recovery. Reconcile attempt counts, durations and outcomes with durable records and the ERP receipt. Verify one business effect across replay. |
| 04 · Investigation | Document Application Map dependencies and runnable KQL queries to locate a run by either ID, identify the failing dependency, inspect latency and retries, and confirm recovery. Validate against a known synthetic run in an approved Application Insights environment and attach sanitised results. |
| 05 · Protection and cost | Verify exported signals exclude secrets, credentials, raw payloads, idempotency keys and sensitive URL values using synthetic markers. Keep per-run IDs out of metric dimensions. Compare sampled and unsampled traffic for a fixed workload, document failure visibility and estimate ingestion and retention costs against the agreed budget. |
| 06 · TDD and end-to-end evidence | Start with failing tests for propagation, redaction and outcomes. Run local exporter tests plus end-to-end success, failure and restart recovery through real local hosts, Azurite and the mock ERP. Confirm disabled or unavailable telemetry leaves API responses, persistence and retry behaviour unchanged. Record test commands, results, limitations and rollback in the runbook. |

**Exclusions** — No new messaging platform, business contract changes or changes to retry policy. Azure provisioning and deployment each require separate approval. Record any unavailable cloud verification as pending.

**Evidence and completion** — Planned only. Follow the [testing strategy](testing-strategy.md) and [Definition of Done](definition-of-done.md) when assigned. Link sanitised local and Application Insights evidence, independent review and owner acceptance.
