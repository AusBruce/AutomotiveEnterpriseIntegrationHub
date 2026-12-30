# Jira delivery backlog

**Local MVP accepted — Development temporarily paused.** See the [retrospective reviews](reviews/sprint-2-retrospective-review.md). AEIH-001–008 retain the foundation and cloud requirements. The owner accepted the [Sprint 2 local MVP](sprint-2-backlog.md#pause-checkpoint) through [PR #49](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/49). The native stack includes transactional ERP delivery, recovery and the operations dashboard. See the [handover](project-handover.md) for verification, limitations and resumption.

The optional [Compose work](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/19), [distributed tracing](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/33), [Azure deployment](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/39) and [hosted validation](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/42) remain deferred. No Sprint 3 work is assigned here.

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

Implemented and verified against Azurite. Azure deployment, container provisioning, managed identity verification and lifecycle policy configuration remain part of deferred AEIH-007D.

Acceptance criteria

- Complete eligible OEM response bytes are stored unchanged before parsing, including malformed JSON. The private archive has a checksum and is correlated with a run.
- Concurrent equivalent requests share one durable run. In-flight duplicates and terminal replays follow the API contract without repeated processing or writes.
- Fault tests cover interrupted or ambiguous writes at each checkpoint, lease takeover and stale worker fencing. Recovery reuses completed artifacts and terminal success is recorded only after required writes.
- The storage design uses managed identity in Azure, least-privilege data access and retention that supports the published deduplication window.

## AEIH-005 — Implement the standard HTTP endpoints

Depends on AEIH-002 through AEIH-004 for the end-to-end sync.

The HTTP routes, request validation, Entra bearer authentication and partner role checks are implemented. Azure App Service authentication and role assignment verification remain part of deferred AEIH-007D.

Acceptance criteria

- Functions exposes both documented routes in the existing project. Host tests verify health and sync paths, correlation headers, status mappings and response shapes.
- The sync route validates its inputs and partner authorisation, and accepts no caller-supplied URL. An unauthorised cloud caller cannot reach the health or sync handler.
- A run containing valid and invalid rows returns a partial summary with correct counts. Oversized or invalid envelopes fail with the defined error. Empty or all-filtered valid feeds yield empty results.
- Replay and concurrent request tests confirm the same-key contract, including reuse after a lost response and distinction between upstream and platform throttling.

## AEIH-006 — Orchestrate scheduled partner sync in Logic Apps

Partially implemented, deferred. The Technical Lead reports that the standalone OEM-A Logic Apps workflow was manually verified in Azure. Its definition has not yet been added to this repository. Import and review a sanitised definition before claiming reproducibility. Multi-partner orchestration and failure isolation remain unverified. The full workflow depends on AEIH-005 and the managed environment in deferred AEIH-007D.

Acceptance criteria

- A parameterized Logic Apps Consumption workflow uses Recurrence, a stable per-partner key per schedule occurrence, bounded parallelism, and managed-identity HTTP calls.
- The workflow disables HTTP action retries and has explicit Try, Catch and aggregation run-after paths. Its summaries distinguish success, partial success, skips and failure.
- A test run with a failed partner leaves the healthy partner's result intact. Simulated timeout and partial HTTP 200 outcomes reach the expected operational paths.
- A targeted retry reuses the affected partner's key when recovery is appropriate and does not rerun the successful partner.

## AEIH-007 — Continuous integration and delivery

This parent groups five enablers. Track estimates and implementation on the child issues only. The [Sprint 2 sequence](sprint-2-backlog.md#delivery-sequence) adds **13 local points** before run history. The **8 Azure points** and **2 hosted validation points** remain deferred.

**Development sequence** — AEIH-011C → AEIH-007A → AEIH-007B → AEIH-007C → AEIH-011D. [PR #35](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/35) merged into main at `3101ae2`. 007E is outside the delivery sequence and does not block 007B–D or later business work.

**Local boundary** — 007A–C require no Azure credentials, Azure provisioning, cloud resources or cloud deployments. Run application workloads and tests locally on the developer machine or GitHub Actions runner. Use synthetic data only. No Azure login, live OEM access or deployment secrets. The temporary sandbox in 007C runs the packaged applications on loopback and is removed after each run. The [Azure deployment plan](deployment.md) applies to 007D only. Its scope retains the .NET 10 Functions host, private Storage, disabled Logic Apps schedules, identity assignments, Application Insights, diagnostics and alerts.

**Shared delivery rules** — Follow the [ticket template](templates/jira-ticket.md), [Ready](definition-of-ready.md), [engineering standards](engineering-standards.md), [test strategy](testing-strategy.md), [Git workflow](git-workflow.md) and [Done](definition-of-done.md). Use TDD for new behaviour, including failure paths. Record RED, GREEN and refactor evidence, exact commands, revision, tool versions, run links, warnings, failures, skips, residual risks and rollback steps. Update the runbook. Required checks must pass before submission. Use a dedicated branch and one PR per ticket. Stop for separate review, human acceptance and owner merge before starting the next authorised ticket.

### AEIH-007A — Local CI and automated pre-push validation

[Issue #36](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/36) · AEIH-007A · Enabler · P1 (proposed) · 3 Story Points · [PR #41](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/41) · Done

As a contributor, I want automated local checks on the commits I push so a broken revision cannot pass because of an unrelated checkout.

The owner approved a local CI scope for [PR #41](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/41). Original AC-01 through AC-04 remain required. Original AC-05 / TC-05 (real Actions execution, failure and recovery, log review and run links) moved to [AEIH-007E #42](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/42) after the account billing restriction blocked startup. Keep the existing workflow enabled. 007B has a separately approved local acceptance scope below.

**Dependencies** — AEIH-011C ([merged PR #35](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/35)), AEIH-010 and the existing API contract tests.

**Ready** — Use a full Git clone, .NET 10, pinned Node/npm, Python 3.11+ and disposable local Git fixtures on macOS or Linux.

**Business rules**

- Use one documented set of scripts locally and in GitHub Actions. Keep PRs read-only and safe for untrusted contributions. No secret-dependent steps or privileged PR checkout.
- Install a version-controlled pre-push hook idempotently. Reuse scripts/fast_ci.py, validate each distinct outgoing commit tip in isolation and fail closed. Preserve the working tree and existing hooks. Document installation, verification, troubleshooting and removal.
- Preserve the approved ingestion, mock ERP and Operations v1 baselines. Keep the fast checks independent of browsers and running services.

**Acceptance criteria and test cases**

| ID | Given / when / then | Reproducible test and evidence |
| --- | --- | --- |
| AC-01 / TC-01 · Clean checkout | Given a checkout without build outputs, running the documented entry point restores locked frontend dependencies and runs all fast checks without manual setup beyond documented prerequisites. | Run twice, once with empty caches. Compare step names and exit codes. Record tool versions and timings. |
| AC-02 / TC-02 · Backend | Given restored .NET dependencies, build and run both solution test projects. A failed build or test fails the job. | Run `dotnet build AEIH.sln` and `dotnet test AEIH.sln`. In a disposable copy, fail one test and verify a nonzero result. |
| AC-03 / TC-03 · Frontend | Given the committed lockfile, install with `npm ci --ignore-scripts` in `frontend/`, typecheck TypeScript, run Vitest and build React with Vite. | Run `npm run typecheck`, `npm test` and `npm run build`. Introduce a temporary type error and failing assertion separately. Each must fail CI. Verify the lockfile stays unchanged. |
| AC-04 / TC-04 · Contracts | Given the approved Git objects and Operations pin, check all three API documents. Missing baselines or unapproved drift fail visibly. | Run `python3 -B tests/backend/test_contracts.py`. Prove a broken copy and a checkout missing the pinned revision fail. Never regenerate the baseline. |
| AC-05 / TC-05 · Transferred | Hosted execution is deferred to [#42](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/42). | Preserve historical run links. No hosted pass is claimed. |

**Revised local acceptance** — L-01 through L-12 map to the owner's revised AC-01 through AC-12. Original IDs above retain their historical meaning.

| ID | Requirement | Verification |
| --- | --- | --- |
| L-01 | Reusable local CI passes. | Run `python3 -B scripts/fast_ci.py` with cold and warm caches. Check tool versions, suite counts, coverage, timings and exits. |
| L-02 | A good push succeeds. | Install the tracked hook and push a clean commit to a disposable bare remote. Compare object IDs. |
| L-03 | Build errors stop the push. | Commit a synthetic compiler error and expect nonzero exit. |
| L-04 | Failed tests stop the push. | Commit a failing assertion and verify the failed test and nonzero exit. |
| L-05 | Rejection preserves remote state. | Compare remote refs before and after failures, including a mixed push with a deletion. |
| L-06 | A corrected commit succeeds. | Fix the fixture, commit and retry normally. Verify the new remote tip. |
| L-07 | Installation is repeatable and safe. | Install twice. Check repository-local configuration and refusal to shadow existing hooks or conflicting paths. |
| L-08 | Only outgoing commits determine results. | Test staged and unstaged repairs, a dirty unrelated checkout, multiple tips, annotated tags and deletion-only pushes. Preserve the index and files. Reject recursion. |
| L-09 | Keep the existing Actions configuration enabled. | Compare the workflow to `f7d7f62` and review both triggers and permissions. |
| L-10 | No Azure deployment or cloud credentials. | Run local tests using synthetic data and a file-based Git remote. |
| L-11 | Preserve application functionality. | Run solution, contract and frontend regressions and check for application or baseline changes. |
| L-12 | Separate and link hosted validation. | Verify #42, #36, both backlogs and PR #41 reference the approved split. |

**Out of scope** — Provider integration, Playwright, packaging and deployment.

**References** — [Contract tests](../tests/backend/test_contracts.py) · [Frontend scripts](../frontend/package.json) · [Compatibility policy](api-versioning.md)

**Done** — Pass the local gates and document installation, verification, failure recovery and removal in the [runbook](operations/runbook.md#fast-ci). Report hosted status separately.

**Verification evidence** — [PR #41](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/41) retains the initial results and records local acceptance. See [original blocker](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/36#issuecomment-7908594452).

### AEIH-007B — Automated integration and end-to-end tests

[Issue #37](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/37) · AEIH-007B · Enabler · P1 (proposed) · 5 Story Points · Done · [PR #43](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/43)

As a reviewer, I want repeatable tests across the browser, APIs, storage and ERP so I can detect failures that isolated tests miss.

The owner approved local execution and acceptance for AEIH-007B. Keep the Actions configuration enabled and ready for the same suites after fast CI. Only hosted execution and remote evidence transfer to [AEIH-007E #42](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/42) following the original runner billing restriction. All five local gates remain required.

**Dependencies** — AEIH-007A merged through [PR #41](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/41). Reuse AEIH-009H, AEIH-009I and the AEIH-011B/C browser fixtures.

**Ready** — Confirm local availability of Azurite Blob, Functions Core Tools v4, HTTPS mock ERP with SQLite, Python, OpenSSL, Playwright and Chrome. Identify reserved ports and isolated test paths.

**Business rules**

- Automate the existing synthetic harnesses locally and configure them after 007A for pushes and pull requests. Use real loopback providers and temporary test identities. Never call live suppliers or weaken production authentication.
- Preserve receipt, replay, correlation and partner isolation semantics. Give each run its own resources and bounded readiness checks. Serialize jobs that share fixed ports.

**Acceptance criteria and test cases**

| ID | Given / when / then | Reproducible test and evidence |
| --- | --- | --- |
| AC-01 / TC-01 · Storage | Given a fresh runner, start a dedicated Azurite instance, wait for readiness and run the separate storage project. | Run `dotnet test tests/AEIH.Azurite.Tests/AEIH.Azurite.Tests.csproj`. Check lease and ETag races and verify an occupied port fails safely without stopping its owner. |
| AC-02 / TC-02 · Real hosts | Given local Functions, HTTPS mock ERP and disposable SQLite, sync both OEMs and reconcile persisted records and receipts. | Run `python3 -B tests/backend/acceptance.py` twice to completion. Verify each final PASS after cleanup, including 30 → 50 replacement, restart, negative access and contract checks. |
| AC-03 / TC-03 · Browser | Given the built frontend and isolated test principals, run Playwright against the real stack and the preview boundary. | From `frontend/` run `npm run test:browser`, `npm run test:live` and `npm run test:suppliers` separately. Check pending versus delivered stock, denied writes, repeated clicks and same-key replay. |
| AC-04 / TC-04 · Faults | Given an outage or a lost ERP response, distinguish successful ingestion from uncertain delivery. Recovery must preserve identity and produce one business effect. | Use the existing controlled faults. Match original sync and delivery IDs to one receipt. Verify no extra OEM fetch on replay and no cross-partner data. |
| AC-05 / TC-05 · CI and cleanup | Given success, failure or cancellation, release owned listeners and temporary data. A missing suite, timeout or failed assertion cannot appear green. | Exercise a controlled failing job and interruption. Check ports, temporary paths and a subsequent clean run. Record local counts, durations, exit codes and sanitised diagnostics. Hosted results belong to #42. |

**Out of scope** — New business features, a Docker prerequisite, release packaging or changes to retry policy.

**References** — [Native acceptance](backend-acceptance.md) · [Azurite tests](testing-strategy.md#azurite-verification) · [Browser journeys](../frontend/README.md)

**Done** — Document native and CI reproduction, isolation, timeouts, cleanup and safe failure diagnostics. Attach provider and browser results for a clean rerun and both backend passes.

**Verification evidence** — See the [local suite](testing-strategy.md#integration-and-end-to-end-automation) and linked PR on #37.

### AEIH-007C — Release artifacts and temporary local sandbox deployment

[Issue #38](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/38) · AEIH-007C · Enabler · P1 (proposed) · 5 Story Points · Done · [PR #44](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/44)

As a release engineer, I want to run the actual packaged revision in a temporary sandbox and rehearse rollback so I can catch packaging defects before a release.

The owner approved local execution and acceptance for AEIH-007C. Keep all five local gates. Only GitHub-hosted execution and remote evidence move to [AEIH-007E #42](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/42) following the original runner startup failures. No external artifact publication, Azure resources or credentials.

**Dependencies** — AEIH-007B merged through [PR #43](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/43). Use a revision that passed 007A and 007B, plus a known-good rollback bundle.

**Ready** — Agree on artifact contents, a known-good comparison revision, compatible disposable data, local smoke probes and cleanup ownership. Document how to bootstrap the first rollback rehearsal.

**Business rules**

- Deployment means unpacking and running artifacts on loopback in a temporary directory on the developer machine or CI runner. Keep configuration and synthetic credentials outside the bundles.
- Use only tested artifacts. Preserve the previous bundle unchanged and isolate all mutable state. Respect the release policy and the disabled production-preview API proxy.

**Acceptance criteria and test cases**

| ID | Given / when / then | Reproducible test and evidence |
| --- | --- | --- |
| AC-01 / TC-01 · Package | Given a tested commit, produce versioned Functions and mock ERP publish outputs and the built React distribution with a revision manifest and checksums. | Inspect the archive inventory and hashes. Reject local settings, test credentials, databases, raw payloads and unexpected files. |
| AC-02 / TC-02 · Install | Given a new temporary root, verify the manifest and unpack the exact artifacts. Start isolated services with local dependencies and bounded readiness probes. | Launch from the extracted bundle without rebuilding from the checkout. Corrupt one file and confirm verification stops activation. |
| AC-03 / TC-03 · Smoke | Given the running candidate, check frontend assets, host health, access controls and a synthetic sync through to a verified ERP receipt. | Verify expected authorised and denied responses, scoped inventory, replay and a static UI load. Use approved local test identities outside the artifacts. Preserve the preview access restriction. |
| AC-04 / TC-04 · Rollback | Given a working baseline, activate the candidate and force a smoke failure. Restore the prior verified bundle and rerun the same probes. | Record both revision IDs, the failing probe, restored identity and data checks. Fail the candidate job even after successful recovery. Report a failed rollback separately. |
| AC-05 / TC-05 · Cleanup | Given success, failure or cancellation, remove only the sandbox resources created by the run and keep sanitised evidence. | Exercise all three exits. Check for leftover processes, ports, temporary settings and data. Confirm an unrelated sentinel survives and a fresh run works. |

**Out of scope** — Public releases, tags, persistent environments, external endpoints and Azure deployment. Release approval remains separate after AEIH-012.

**References** — [Release policy](api-versioning.md#release-management) · [Functions boundary](api-contracts.md) · [ERP receipts](erp-api-contracts.md) · [Local access](../frontend/README.md)

**Done** — Attach the artifact inventory, checksums, smoke evidence, rollback transcript and cleanup results. Document reproduction and recovery without publishing a release.

**Verification evidence** — Follow the [local release rehearsal](deployment.md#local-release-rehearsal). Record the manifest, smoke outcomes, rollback exits, interruption and clean rerun in the PR linked from #38.

### AEIH-007D — Future Azure deployment with Bicep, OIDC and protected environments

[Issue #39](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/39) · AEIH-007D · Enabler · P2 (proposed) · 8 Story Points · Deferred · Unassigned

As the environment owner, I want reviewed infrastructure and identity-based deployments so I can control access, cost and recovery for a future Azure environment.

**Dependencies** — AEIH-007C accepted and merged, an approved target architecture and explicit owner authorisation to resume cloud work. Coordinate workflow definitions with AEIH-006 and readiness drills with AEIH-008. Independent of AEIH-011D.

**Ready** — Cloud work is paused. Before selection, confirm environment owners, region, supported hosting plan, budget, role boundaries, approved partner configuration, release artifact and rollback plan. Provisioning and deployment each require separate approval.

**Business rules**

- Keep all Azure work deferred. This ticket grants no authority to create resources, configure identities, use credentials or deploy. Never require this ticket for 007A–C or 011D.
- When separately authorised, use protected GitHub environments, trusted refs, scoped OIDC federation and least-privilege managed identities. Keep schedules off pending explicit validation and sign-off.

**Acceptance criteria and test cases**

| ID | Given / when / then | Reproducible test and evidence |
| --- | --- | --- |
| AC-01 / TC-01 · Infrastructure | Given approved environment parameters, validate modular Bicep covering Functions, private storage, identities, role assignments, Logic Apps and monitoring. | Lint and validate templates and sanitised workflow definitions. Reject missing parameters and public storage. Document retention, environment separation and cost controls. |
| AC-02 / TC-02 · Identity | Given a protected target, only an authorised ref and approved job may request an OIDC deployment identity. Separate runtime and deployment access. | Check that untrusted PRs and unapproved jobs cannot deploy. Verify scoped permissions, reviewer controls and absence of long-lived credentials. |
| AC-03 / TC-03 · Provisioning gate | Given an authorised environment review, record the Bicep what-if and block unexpected deletions, privilege expansion or unreviewed changes. | Demonstrate a blocked change. Apply only a reviewed plan with explicit provisioning approval. Record the approved scope and verify resulting access. |
| AC-04 / TC-04 · Deployment gate | Given separate deployment approval, deploy the verified revision and matching configuration to the protected target with schedules disabled. | Reject a mismatched package or missing approval. Verify allowed and denied calls, managed-identity access, archive correlation, deduplication and telemetry in the approved environment. |
| AC-05 / TC-05 · Recovery | Given a failed smoke probe, stop promotion, restore the approved previous revision and preserve durable evidence. | Rehearse rollback and verify health, retained data and disabled schedules. Before schedule approval, verify both approved mock suppliers and a partial workflow failure. Hand off the runbook to AEIH-008. |

**Out of scope** — Current sprint execution, automatic schedule activation, unapproved changes and production rollout.

**References** — [Deployment plan](deployment.md) · [Workflow design](workflows/inventory-sync.md) · [Operations runbook](operations/runbook.md)

**Done** — Only after future authorisation, attach sanitised Bicep validation, what-if, identity and approval records, protected workflow runs, smoke checks and rollback evidence. Unavailable environment checks remain pending.

**Verification evidence** — Pending implementation and review. This is a planning ticket.

### AEIH-007E — GitHub-Hosted CI Validation and Recovery

[Issue #42](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/42) · AEIH-007E · Enabler · P2 (proposed) · 2 Story Points (estimate) · Deferred · Unassigned

**User story**
As a contributor, I want verified GitHub-hosted checks on pushes and pull requests so reviewers can trust the outcome for each revision.

**Business value**
Detect runner drift and failed gates before integration while keeping local development independent of runner availability.

**Scope and dependencies**
The owner transferred original AC-05 / TC-05 from [AEIH-007A #36](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/36) and [PR #41](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/41). Reuse the existing fast workflow and local entry point. An account-level billing restriction prevented runner startup. Confirm hosted access again when the owner assigns this ticket. This is no prerequisite for 007B–D or later business development.

**Technical requirements and business rules**
Keep the same fast checks on push and pull_request, full contract history, pinned actions, matching toolchains, read-only contents access and no persisted checkout credentials. Use unprivileged hosted runners with synthetic data. Do not expose secrets, upload raw payloads or require Azure access. Use an isolated test revision on the assigned branch for failure injection.

**Acceptance criteria and test cases**

| ID | Acceptance criterion | Test and evidence |
| --- | --- | --- |
| AC-01 / TC-01 | A hosted runner starts and checks out the intended revision. | Inspect event filters, job permissions, pins, depth and cache settings. Confirm the first step runs, the expected Git object exists and checkout credentials are absent. |
| AC-02 / TC-02 | A branch push runs the shared entry point to completion. | Push a clean candidate. Record head SHA, run URL, runner, versions, step results, test totals, coverage and duration. |
| AC-03 / TC-03 | A pull request independently runs the same checks. | Open or update the ticket PR. Verify the event, head and tested merge SHA, check conclusion and run URL. Compare commands, tool pins, results and exit codes with a local run of the tested revision. Explain differences. |
| AC-04 / TC-04 | A controlled failure reaches the job result. | Use a disposable shallow clone missing the contract pin or a synthetic failing assertion. Record the failing command, nonzero exit, skipped downstream work, failed check and URL. A startup failure cannot demonstrate propagation. |
| AC-05 / TC-05 | A correction restores both event checks. | Remove the fault. Verify local exit 0, both green runs on the corrected head and matching results. Inspect success and failure logs, summaries and any artifacts for sensitive data. Attach sanitised evidence for every run. |

**Failure scenarios**
If scheduling, checkout or tool setup fails, capture the annotation and keep the ticket blocked. Investigate unexpected passes, mismatched revisions, missing suites or parity gaps before acceptance. Restrict and escalate any sensitive output without copying it to the ticket.

**Definition of Done**
Record actual event and job links, revisions, timing, local comparison, red and corrected green evidence, warnings, skips, security review and recovery instructions. Update the runbook, follow repository TDD and submission rules and obtain independent review, owner acceptance and manual merge.

**Out of scope**
Billing changes, protection changes, privileged execution, new application features, provider or browser automation, packaging and Azure provisioning or deployment.

**Historical evidence**
[Failure probe](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/actions/runs/50775976762), [push](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/actions/runs/50776536193) and [PR](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/actions/runs/50776746241) stopped before checkout. Hosted acceptance remains unverified.

**Pause checkpoint** — [Main CI](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/actions/runs/52641494801) passed after PR #49. The earlier billing restriction is historical. The dedicated hosted failure, recovery and parity evidence below remains open.

**AEIH-007B hosted validation**

[AEIH-007B #37](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/37) also defers hosted execution and run evidence here under the owner-approved local scope. Retain the AC-01–05 checks above. For both push and pull_request, verify the integration job follows fast CI on a clean hosted runner with Core Tools v4, Azurite Blob, OpenSSL, SQLite, Playwright and Chrome. Compare the storage counts, two completed backend passes, three browser suites and recovery results to local evidence. Verify timeouts, cancellation, occupied ports and assertion failures cannot appear green or leak listeners, files or sensitive data. Demonstrate a clean corrected rerun and attach event links, revisions, timings, exit codes, counts and sanitised diagnostics. This work requires restored runner access and separate assignment. It is not a prerequisite for local 007B acceptance or subsequent business development.

**AEIH-007C hosted validation**

[AEIH-007C #38](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/38) retains all local release gates. When this ticket is assigned and runner availability is confirmed, verify the rehearsal against independently tested baseline and candidate SHAs on a hosted runner. Record event links, tool versions, bundle names, checksums, integrity rejection, smoke, preserved failure exits, successful and failed rollback, cancellation, resource isolation and clean rerun evidence. Compare to local results. Keep archives private to the runner and share only sanitised diagnostics. No tags, publication, Azure access or deployment. This does not gate local #38 or subsequent business work.

## AEIH-008 — Verify operational readiness

Depends on AEIH-003 through AEIH-007, including the deferred Azure environment in AEIH-007D.

Acceptance criteria

- An approved development exercise covers both external OEMs and every failure in the requirements, including partial workflow failure and lost responses.
- Operators can trace a sampled sync by partner and correlation ID from workflow history to Function telemetry, manifest and raw archive without retrieving payloads through logs.
- A drill exercises same-key recovery, targeted workflow recovery, schedule pause and resumption, and escalation for terminal schema errors.
- Owners sign off on cadence, retention, alert thresholds, approved replay procedures and escalation contacts, with evidence linked to the ticket.

## AEIH-014 — OpenTelemetry & End-to-End Distributed Tracing

[GitHub Issue #33](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/33) · Enabler · P1 · Future backlog · Not started · Unassigned and unestimated.

**Start gate** — Complete current integration development and obtain owner acceptance of [AEIH-012 — Full-stack acceptance](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/20) before starting AEIH-014.

As an operator, I want to trace a supplier sync from its HTTP request to the ERP receipt so I can locate delays, diagnose failures and verify recovery without opening business payloads.

**Scope** — Extend the [existing conditional OpenTelemetry registration](../src/AEIH.Functions/Program.cs) in the .NET isolated Azure Functions worker. Reuse the Azure Monitor exporter for Application Insights. AEIH-007D owns Azure infrastructure and AEIH-008 owns operational readiness drills. This ticket covers instrumentation, investigation and verification. Preserve [API correlation and idempotency](api-contracts.md), [operations access](operations-v1.md) and [ERP delivery semantics](workflows/erp-delivery.md).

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
