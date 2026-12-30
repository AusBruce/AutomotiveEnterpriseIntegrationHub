# Sprint 2 — End-to-end ERP integration and inventory dashboard

[Foundation backlog](backlog.md) preserves AEIH-001–008. Apply the shared [Ready](definition-of-ready.md) and [Done](definition-of-done.md) checklists plus the ticket-specific conditions below. Each story's “so I can” clause gives the business value. Priorities are proposed (P0 critical path, P1 supporting, P2 independent). Dependency IDs share the AEIH prefix. No cloud deployment or Service Bus.

## Pause checkpoint

The owner accepted the mandatory native MVP in [PR #49](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/49). [Main CI](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/actions/runs/52641494801) passed fast and integration checks at `f999339`. Development is temporarily paused. See the [handover](project-handover.md) and [acceptance report](full-stack-acceptance.md).

The implemented scope covers 97 baseline points plus 13 local CI and rehearsal points, **110 points** in all. These are estimates of scope. Optional Docker (5), Azure deployment (8), hosted validation (2) and future [tracing](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/33) remain outside this total.

The owner merged all local changes. Items marked **review record outstanding** have implementation and test evidence but lack a recorded separate review of the final revision. Their issues remain open under the [Definition of Done](definition-of-done.md).

## Scope and estimates

[Relative estimation](agile-development.md) applies. The supplied baseline is **102 points** across 19 tickets including optional Docker. Excluding Docker yields 97. Neither total establishes velocity or a sprint commitment.

| Epic or group | Tickets and points | Total |
| --- | --- | ---: |
| AEIH-009 ERP | 009A 5, 009B 8, 009C 8, 009D 5, 009E 5, 009F 8, 009G 8, 009H 5, 009I 8 | 60 |
| Engineering maintenance | 010 3 | 3 |
| AEIH-011 dashboard | 011A 3, 011B 5, 011C 5, 011D 3, 011E 5, 011F 5, 011G 3 | 29 |
| Optional local infrastructure | 013 5 | 5 |
| Acceptance | 012 5 | 5 |

**Refinement recommendations.** Split AEIH-009C (five routes plus write races) and AEIH-009I (history, authorisation, settings, inspection and recovery) into reviewable increments. If retained whole, propose 13 each. Consider 8 each for 009H (multi-host fault injection), 013 (three image builds and persistent networking) and 012 (browser recovery plus release evidence). This would total 121 if adopted. Keep other estimates for now. Revisit 010 if coverage and host setup expand. These baseline recommendations assign no new child IDs.

## Dependencies and evidence

AEIH-009B needs the approved [schema](erp-database-design.md), EF Core 10 provider and design tools, ignored writable path, local HTTPS certificate and synthetic credentials. See [startup](../README.md#run-the-mock-erp-locally). It requires neither Azure nor Docker. AEIH-013 is independent of the native release gate. The verification links below preserve the evidence for each implementation.

## Delivery sequence

**AEIH-011C → AEIH-007A → AEIH-007B → AEIH-007C → AEIH-011D**

[PR #35](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/35) merged at `3101ae2`. Each subsequent ticket requires its own assignment, tests, PR, human review and owner merge before the next starts. AEIH-007D and 007E stay outside this sequence. 007E does not block 007B–D or later business development. See [AEIH-007 in the foundation backlog](backlog.md#aeih-007--continuous-integration-and-delivery) for the complete business rules, acceptance criteria, test cases and completion requirements.

007A–C require no Azure credentials, Azure provisioning, cloud resources or cloud deployments. Run application workloads and tests locally on the developer machine or GitHub Actions runner. Use synthetic data only. No Azure login, live OEM access or deployment secrets. Docker remains optional. Use the existing native test stack.

| Ticket | SP | Depends on | Acceptance scope and evidence |
| --- | ---: | --- | --- |
| [AEIH-007A](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/36) · Merged · review record outstanding · [PR #41](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/41) | 3 | 011C, 010 | Local CI, isolated pre-push validation, installation, failure recovery and preserved Actions configuration. The owner moved original AC-05 / TC-05 to #42. |
| [AEIH-007B](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/37) · Merged · review record outstanding · [PR #43](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/43) | 5 | 007A, 009H/I, 011B/C | [Local suite](testing-strategy.md#integration-and-end-to-end-automation) with dedicated Azurite, two Functions/ERP/SQLite runs and three original browser suites. AEIH-012 added a fourth. Verify access, replay, recovery, interruption, cleanup and clean rerun. Only hosted evidence and execution move to #42. |
| [AEIH-007C](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/38) · Merged · review record outstanding · [PR #44](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/44) | 5 | 007B | [Rehearse locally](deployment.md#local-release-rehearsal) with versioned artifacts in a temporary loopback sandbox. Hosted execution and evidence move to #42. Exercise smoke tests, forced failure, rollback and cleanup. No tags or release publication. |
| [AEIH-007D](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/39) · Deferred | 8 | 007C and future cloud authorisation | Future Bicep validation, OIDC, protected environments, reviewed what-if, smoke tests and rollback. Azure provisioning and deployment each need separate approval. |
| [AEIH-007E](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/42) · Deferred | 2 | 007A workflow, restored runner access | Historical billing restriction. Routine Actions runs have since succeeded. Verify hosted push and PR runs, failure propagation, recovery, permissions, logs and local parity for #36, #37 and #38, including storage, backend and browser suites, packaged smoke, rollback and cleanup. |

The 13 local points are a separate addition to the original estimate. Including them gives 115 points with optional Docker or 110 without it. The 8 Azure and 2 hosted validation points are excluded from both figures. The parent carries no extra points.

## AEIH-009 — End-to-end ERP integration

### AEIH-009A — Requirements and contracts

Task · P0 · 5 points · Done — approved with amendments · [#2](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/2) · Depends on 002, 004, 005 local.

As an integration owner, I want to agree the ERP boundary so I can prevent incompatible updates.

- **Ready** — Approved supplier semantics.
- **Technical requirements** — Separate wire DTOs and version policy.
- **Acceptance criteria** — Review [business cases](erp-requirements.md), [HTTP definitions and sample exchange](erp-api-contracts.md), [schema](erp-database-design.md), [ADR](decisions/002-erp-delivery-architecture.md), [recovery](workflows/erp-delivery.md) and [two OpenAPI baselines and lifecycle](api-versioning.md). No implementation.
- **Done** — Contract review and schema checks.
- **Verification evidence** — Technical Lead approval and [amended ADR](decisions/002-erp-delivery-architecture.md).
- **Out of scope** — Runtime code.

### AEIH-009B — Mock ERP foundation

Enabler · P0 · 8 points · Done · [#3](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/3) · Depends on 009A.

As an ERP developer, I want to start a persistent local ERP so I can test real database integrity.

- **Ready** — Approved amendments, .NET 10, compatible EF packages, local certificate and writable path.
- **Technical requirements** — EF Core 10 SQLite, receipt-first FK, exact price codec, local scoped auth.
- **Acceptance criteria** — Given a new file, when the authenticated local host starts twice, then three STRICT business tables, one migration and exactly two supplier seeds persist. Invalid writes fail, exact decimal extremes round-trip and anonymous health/OpenAPI return 401.
- **Done** — Repeat startup and inspect migrated DDL.
- **Verification evidence** — [Database, authentication and restart results](testing-strategy.md#mock-erp-foundation). Foundation commit `d8ecb62`.
- **Out of scope** — Business routes and delivery.

### AEIH-009C — Transactional inventory

Story · P0 · 8 points · Done · [#4](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/4) · [PR #1](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/1) · Depends on 009A and 009B · Bruce + Codex.

As a supplier operator, I want to apply an absolute batch and query its receipt so I can confirm stock without duplicate writes.

- **Ready** — Migrated file and authorised supplier fixture.
- **Technical requirements** — Five v1 routes, supplier permissions, exact display text and atomic receipt-first writes.
- **Acceptance criteria** — Given earlier stock 30, when an authorised batch reports 50, then GET after restart shows one row at 50. Implement the five business routes. Test stale and conflicting equal updates, zero, absent price, exact prices, case, concurrent replay and atomic rollback without changing on-hand stock.
- **Done** — Test races, rollback and replay with two connections.
- **Verification evidence** — Reverified revision `0f4f36c` against AC-01 through AC-10. The build had zero warnings and errors. All 256 solution tests and five separate Azurite tests passed with no skips. See [HTTP, SQLite and restart evidence](testing-strategy.md#transactional-erp-inventory). Independent review and Foundation commit `d8ecb62`.
- **Out of scope** — AEIH delivery processor.

### AEIH-009D — Verified snapshot reader

Enabler · P0 · 5 points · Merged · review record outstanding · [#5](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/5) · [PR #22](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/22) · Depends on 004, 009A.

As an integration developer, I want to read accepted committed inventory so I can avoid re-fetching a changed feed.

- **Ready** — Valid and tampered Azurite artifacts.
- **Technical requirements** — Verify revision, keys, metadata and checksums through a Core port.
- **Acceptance criteria** — Unit and Azurite tests return committed items with original times, reject corrupt schema, identity, counts, checksums, raw linkage and provisional artifacts.
- **Done** — Prove rejection of provisional artifacts.
- **Verification evidence** — [Reader verification](testing-strategy.md#verified-snapshot-reader) and [issue #5](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/5).
- **Out of scope** — ERP submission.

### AEIH-009E — ERP destination adapter

Story · P0 · 5 points · Merged · review record outstanding · [#6](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/6) · [PR #23](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/23) · Depends on 009A, 009C, 009D.

As an integration operator, I want to submit mapped inventory to the ERP so I can get verifiable confirmations.

- **Ready** — Receipt fixtures and configured test origin.
- **Technical requirements** — Typed DTOs, HttpClientFactory and immutable UTF-8 payloads.
- **Acceptance criteria** — Map typed DTOs. Configure HttpClientFactory, destination auth, cancellation, correlation, stable request bytes and safe logging. Reject invalid receipts in stub tests.
- **Done** — Test matching and conflicting responses.
- **Verification evidence** — [Destination adapter checks](testing-strategy.md#erp-destination-adapter) and [issue #6](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/6).
- **Out of scope** — Scheduling.

### AEIH-009F — Durable processor

Story · P0 · 8 points · Merged · review record outstanding · [#7](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/7) · [PR #25](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/25) · Depends on 009D, 009E.

As an operator, I want to resume interrupted deliveries so I can retain confirmed ingestion results.

- **Ready** — Pinned snapshots and storage ownership cases.
- **Technical requirements** — Conditional creates, ETags, lease fencing and recovery scans.
- **Acceptance criteria** — Independent states, conditional ownership, eligible partial and no-items processing, interrupted claim recovery and discovery of missing delivery records. No OEM refetch or sync contract change.
- **Done** — Prove exclusive state commits under takeover.
- **Verification evidence** — [Durable processor checks](testing-strategy.md#durable-erp-processor) and [issue #7](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/7).
- **Out of scope** — Automated backoff.

### AEIH-009G — ERP recovery

Story · P0 · 8 points · Done · [#8](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/8) · [PR #26](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/26) · [PR #27](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/27) · Depends on 009F.

As an operator, I want to reconcile uncertain writes so I can prevent duplicate ERP effects.

- **Ready** — Lost-response and transient fault fixtures.
- **Technical requirements** — One bounded retry owner and lookup by stable delivery UUID.
- **Acceptance criteria** — Verify bounded attempts, Retry-After, uncertain commit reconciliation, exhausted budgets, permanent refusal and safe recovery after outage.
- **Done** — Exercise retry exhaustion and late responses.
- **Verification evidence** — [Recovery checks](testing-strategy.md#erp-recovery) and [issue #8](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/8). PR #26 merged before the [replay refusal correction](testing-strategy.md#permanent-replay-refusal-regression). PR #27 records independent review of the correction and merged at `da9c783`.
- **Out of scope** — Operator UI.

### AEIH-009H — Backend acceptance

Test · P0 · 5 points · Merged · review record outstanding · [#9](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/9) · [PR #28](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/28) · Depends on 009G.

As a Technical Lead, I want to verify the backend chain locally so I can detect cross-service regressions.

- **Ready** — Stub feeds, local API hosts, Azurite and SQLite.
- **Technical requirements** — Real HTTP with isolated storage and OpenAPI compatibility checks.
- **Acceptance criteria** — Run both HTTP stubs through Azurite and ERP HTTP to real SQLite. Verify four identities, quantity update, replay, outage recovery and contract regression gates offline.
- **Done** — Record repeatable 30 → 50, restart and recovery results.
- **Verification evidence** — [Two isolated backend runs and 471 regression tests](backend-acceptance.md) for [issue #9](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/9).
- **Out of scope** — Browser journeys.

### AEIH-009I — Operations queries

Story · P0 · 8 points · Merged · review record outstanding · [#10](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/10) · [PR #29](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/29) · Depends on 009F.

As an operator, I want to query history and act on failures so I can resolve incidents safely.

- **Ready** — Agreed operator scopes and query examples.
- **Technical requirements** — Scoped v1 DTOs, stable paging, protected artifacts and retry authorisation.
- **Acceptance criteria** — Provide authorised v1 overview, supplier settings, ERP inventory, run and delivery lookup, paged search, inspection, reconciliation and eligible retry. Test partner isolation and denied reads.
- **Done** — Verify denied partner access and retries.
- **Verification evidence** — [Operations API](operations-v1.md) and [486 regression tests and two isolated HTTP runs](testing-strategy.md#aeih-009i-results) for [issue #10](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/10).
- **Out of scope** — React presentation.

## Engineering maintenance

### AEIH-010 — Engineering maintenance

Task · P2 · 3 points · Merged · review record outstanding · [#11](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/11) · [PR #30](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/30) · Depends on Sprint 1.

As a maintainer, I want to remove dead scaffolding and strengthen checks so I can improve regression evidence.

- **Ready** — Baseline suite and identified gaps.
- **Technical requirements** — Isolate cleanup from features and preserve behaviour.
- **Acceptance criteria** — Remove empty scaffolds, update stale docs, review dependencies, measure coverage and add real-host regression checks without losing meaningful tests.
- **Done** — Document coverage and running-host checks.
- **Verification evidence** — [Issue #11](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/11) · [Discovery, dependencies, coverage and HTTP regression results](engineering-maintenance.md#verification-results).
- **Out of scope** — Dependency upgrades without review.

## AEIH-011 — React operations dashboard

### AEIH-011A — React foundation

Enabler · P1 · 3 points · Merged · review record outstanding · [#12](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/12) · [PR #31](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/31) · Depends on 009A.

As a frontend developer, I want to start a typed dashboard so I can build consistent API interactions.

- **Ready** — Node and approved API contracts.
- **Technical requirements** — React, TypeScript, Vite, Router, TanStack Query, Zod.
- **Acceptance criteria** — Vite, routing, shared v1 client, query cache, validated responses, layout and frontend tests without service credentials.
- **Done** — Build and test a validated response.
- **Verification evidence** — [Issue #12](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/12) · [Locked build, client, component and browser results](../frontend/README.md#aeih-011a-results).
- **Out of scope** — Feature pages.

### AEIH-011B — Supplier inventory

Story · P0 · 5 points · Merged · review record outstanding · [#13](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/13) · [PR #32](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/32) · Depends on 011A, 009C, 009I.

As an operator, I want to view persisted supplier availability so I can verify actual quantity changes.

- **Ready** — ERP rows at two observations.
- **Technical requirements** — TanStack Table, server queries and unitPriceText.
- **Acceptance criteria** — Real persisted 30 → 50, SKU/description search, supplier/warehouse filters, server-side sort and paging, loading, empty, success and error states.
- **Done** — Check keyboard use and all feedback states.
- **Verification evidence** — [Issue #13](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/13) · [Inventory, Chrome and persisted delivery results](../frontend/README.md#aeih-011b-results).
- **Out of scope** — Internal stock editing.

### AEIH-011C — Supplier management

Story · P1 · 5 points · Merged · review record outstanding · [#14](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/14) · [PR #35](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/35) · Depends on 011A, 009I.

As an operator, I want to manage registered suppliers and trigger sync so I can control supplier activity.

- **Ready** — Permitted and denied operator scenarios.
- **Technical requirements** — Validated forms and stable idempotency keys.
- **Acceptance criteria** — Show registered suppliers and last outcomes. Authorise manual sync with stable keys and prevent duplicate submission. Validate approved enablement and filters.
- **Done** — Verify duplicate-click prevention and denied edits.
- **Verification evidence** — [Issue #14](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/14) · [Supplier management, authorisation and replay results](../frontend/README.md#aeih-011c-results).
- **Out of scope** — New adapter authoring.

### AEIH-011D — Run history

Story · P1 · 3 points · Merged · review record outstanding · [#15](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/15) · [PR #45](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/45) · Depends on 011A, 009I. Follows 007C (#44).

As an operator, I want to filter integration history so I can locate affected runs.

- **Ready** — Mixed ingestion and delivery states.
- **Technical requirements** — URL filters and stable server pagination.
- **Acceptance criteria** — Page real runs by supplier, date and status with separate ingestion and delivery results and detail navigation.
- **Done** — Verify navigation across pages.
- **Verification evidence** — [Issue #15](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/15) · [Run history verification](../frontend/README.md#aeih-011d-results).
- **Out of scope** — Artifact display.

### AEIH-011E — Run details

Story · P1 · 5 points · Merged · review record outstanding · [#16](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/16) · [PR #46](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/46) · Depends on 011D.

As a support analyst, I want to inspect run evidence so I can diagnose rejected inventory.

- **Ready** — Authorised, forbidden and malformed payload fixtures.
- **Technical requirements** — Render raw text safely and show matching receipt.
- **Acceptance criteria** — Show IDs, timeline, counts, rejections, attempts and receipt. Protect payloads and render malformed text safely.
- **Done** — Verify restricted inspection and malformed input.
- **Verification evidence** — [Run details and verification](../frontend/README.md#run-details).
- **Out of scope** — Storage credentials in browser.

### AEIH-011F — Failed deliveries

Story · P0 · 5 points · Merged · review record outstanding · [#17](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/17) · [PR #47](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/47) · Depends on 011A, 009G, 009I.

As an operator, I want to retry eligible failures so I can recover without new supplier calls.

- **Ready** — Known and uncertain failure examples.
- **Technical requirements** — Authorised mutation and status invalidation.
- **Acceptance criteria** — Explain uncertain and failed states, enforce retry eligibility, prevent double clicks and refresh original delivery.
- **Done** — Verify identity and repeated-click blocking.
- **Verification evidence** — [Recovery tests and screenshots](../frontend/README.md#failed-deliveries).
- **Out of scope** — Override conflicts.

### AEIH-011G — Overview

Story · P1 · 3 points · Merged · review record outstanding · [#18](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/18) · [PR #48](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/48) · Depends on 011B, 011D, 011F.

As an operator, I want to see current integration health so I can prioritise outstanding deliveries.

- **Ready** — Aggregation fixtures and real local runs.
- **Technical requirements** — Accessible query-backed metrics.
- **Acceptance criteria** — Show actual metrics, pending and failed work, freshness and recent activity with accessible refresh and navigation.
- **Done** — Reconcile displayed totals with API results.
- **Verification evidence** — [Dashboard verification and screenshots](../frontend/README.md#operations-overview).
- **Out of scope** — Forecasting.

## Local infrastructure

### AEIH-013 — Optional local Docker and Compose

Enabler · P2 · 5 points · Deferred · [#19](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/19) · Depends on 009B, 011A, 005.

As a developer, I want to start the stack via Compose so I can reproduce local dependencies.

- **Ready** — Stable service entry points and storage paths.
- **Technical requirements** — Multi-stage Functions, mock ERP and React Dockerfiles, Azurite image, Compose networking, persistent SQLite and Blob volumes, health checks.
- **Acceptance criteria** — Given a fresh checkout, when Compose starts then all four services reach documented health checks. Restart retains inventory and archives. Native startup still works without Docker.
- **Done** — Demonstrate clean startup and restart with retained data.
- **Verification evidence** — Pending — attach health and restart logs.
- **Out of scope** — Cloud deployment and mandatory Docker.

## Full-stack acceptance

### AEIH-012 — Full-stack acceptance

Test · P0 · 5 points · Merged · review record outstanding · [#20](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/20) · [PR #49](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/49) · Depends on 009H, 011A–G.

As a product owner, I want to verify the complete local user journey so I can decide release readiness.

- **Ready** — Running native stack and acceptance fixtures.
- **Technical requirements** — Browser tests, API queries, migration and regression gates.
- **Acceptance criteria** — Given a seeded native local stack, when the operator syncs both suppliers then retries after ERP outage, confirm browser and database 30 → 50, raw and canonical evidence, duplicate safety, protected access and receipt reconciliation. Record all applicable gates before recommending release.
- **Done** — Attach reproducible results and review release history.
- **Verification evidence** — [Full-stack acceptance report](full-stack-acceptance.md) and [#20](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/20).
- **Out of scope** — Deployment or creating tags.
