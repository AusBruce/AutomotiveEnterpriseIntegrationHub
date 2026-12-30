# AEIH project handover

**Local MVP accepted — Development temporarily paused.** The owner accepted [PR #49](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/49). The acceptance revision is `f999339b720cdf83f6a5501f4c6d96dcee503472`. [Main CI](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/actions/runs/52641494801) passed both fast and integration jobs. No release or Azure deployment is part of this checkpoint.

## What works

- **Foundation.** The isolated Functions host accepts a partner-scoped inventory sync, preserves the source and maps valid rows into a canonical snapshot. OEM-A and OEM-B use different JSON contracts.
- **ERP integration.** A separate processor delivers verified snapshots to an HTTPS Mock ERP. The ERP enforces version ordering and commits availability and receipts together. The browser can reconcile an uncertain outcome without fetching another feed.
- **Operations.** The React application provides an overview, inventory, supplier management, run history, evidence inspection and checked recovery.
- **Acceptance.** The [ten-criterion report](full-stack-acceptance.md) includes a trace, test counts, OpenAPI compatibility, a disposable SQLite restore and a private release rehearsal. The [Sprint 2 backlog](sprint-2-backlog.md) records the estimates and merge history.

## Run the complete application

Use a trusted full clone on macOS or Linux. The contract checks read historical Git objects.
Install the [native prerequisites](testing-strategy.md#integration-and-end-to-end-automation) and select Node 24.24.0 and npm 11.21.3. Use .NET 10, Python 3.11+ with SQLite, Functions Core Tools v4, Azurite Blob, OpenSSL 3 and Google Chrome. Stop any development Vite server. Leave ports 10000, 4173 and 5173 free.

From the repository root, run these commands in sequence.

```sh
python3 -B scripts/install_hooks.py
python3 -B scripts/fast_ci.py
(cd frontend && npm run test:acceptance)
```

Fast CI restores and builds the solution and installs the locked frontend packages. The [journey](../frontend/tests/acceptance_live.py) creates local HTTPS OEM fixtures, private Azurite storage, a migrated SQLite database, Mock ERP, Functions, Vite and Chrome. Its test proxy attaches delegated identities on the server. It removes the disposable services and files on exit. Look for `AEIH-012 full-stack acceptance and cleanup PASS`.

### Demonstrate OEM to ERP

1. Follow the two supplier syncs in the acceptance output. Each starts from the UI. The verifier compares the original response, canonical snapshot, frozen request and committed receipt using IDs and hashes.
2. Check OEM-A `BRK-001` in MEL. The seed is 30 and the confirmed observation is 50. OEM-B has 35 in BNE. Four distinct rows and three receipts include the seed. Replaying the same key leaves the fetch count at one per supplier.
3. Inspect the mixed, empty and invalid cases. Only the mixed run produces a receipt. After the ordering checks, a disposable restore returns the database to its four-receipt checkpoint. The harness posts the original bytes again and checks for unchanged SQL state.
4. For an interactive inventory view run `(cd frontend && npm run test:live -- --inspect)`. Stay in the opened tab and close it to clean up. This mode uses a separate inventory fixture and skips the recovery cases.

### Demonstrate failure recovery

Run `(cd frontend && npm run test:live)` without the inspection flag. The [live provider test](../frontend/tests/inventory_live.py) and [browser driver](../frontend/tests/recovery.live.mjs) exercise three scenarios.

| Fault | What to verify |
| --- | --- |
| ERP unavailable | Ingestion can succeed while the original 30 remains visible. Delivery confirmation, restart and refresh show 50. |
| Commit followed by a lost reply | `confirmation_unknown` indicates a possible prior write. Reconcile performs a receipt lookup and confirms 51. |
| HTTP 429 | After bounded automatic recovery and the eligibility delay, Retry posts the frozen request and confirms 52. |

Each operator action uses the observed attempt and a unique action ID. A grant only authorises work. Refresh the original delivery for its outcome. The test checks one grant, one receipt per delivery, stable IDs and hash, and no extra OEM fetch. Never edit evidence, force a quarantine or create a new sync to clear an ambiguous response.

For access denial, settings, run history and a lost browser reply, run `(cd frontend && npm run test:suppliers)`. For manual processes see [individual service setup](local-development.md) and [Operations opt-in](operations-v1.md#local-startup-and-isolation). A standalone development server has no sign-in flow. Anonymous ingestion grants no Operations permissions. The manual example can contact external synthetic feeds. Use the native harness for isolated demos.

## Source and data ownership

| Starting point | Responsibility |
| --- | --- |
| [Functions startup](../src/AEIH.Functions/Program.cs) and [sync route](../src/AEIH.Functions/Http/InventorySyncFunction.cs) | Dependency registration, host boundary and request validation |
| [Sync service](../src/AEIH.Core/Integration/InventorySyncService.cs) and [OEM adapters](../src/AEIH.Infrastructure/Oem) | Idempotency, archival, mapping and canonical results |
| [Processor](../src/AEIH.Core/Integration/DeliveryProcessor.cs) and [operator recovery](../src/AEIH.Core/Integration/OperatorRecovery.cs) | Delivery identity, leases, attempt policy and reconciliation |
| [ERP inventory service](../src/AEIH.MockErp.Api/Services/InventoryService.cs) and [database context](../src/AEIH.MockErp.Api/Data/MockErpDbContext.cs) | Transactional updates, ordering and receipt uniqueness |
| [Operations routes](../src/AEIH.Functions/Http/OperationsFunction.cs) and [access checks](../src/AEIH.Functions/Http/ApiAccess.cs) | Partner-scoped queries and protected actions |
| [React routes](../frontend/src/App.tsx) and [Dashboard](../frontend/src/Dashboard.tsx) | Navigation, authorised counts, drill-down and refresh |

**Private blobs** hold raw payloads, canonical snapshots, run manifests, delivery evidence and frozen bodies. Leases and ETags protect ownership. **SQLite** belongs to Mock ERP. Availability is keyed by partner, SKU and warehouse. The receipt links the business effect to its delivery and sync. A database restore alone cannot undo a downstream effect. Preserve both stores and reconcile later receipts before resuming writes. See [architecture](architecture.md), [ERP schema](erp-database-design.md) and [recovery policy](workflows/erp-delivery.md).

## Verification and rollback

Run serially from the root after the setup above.

```sh
git diff --check
python3 -B tests/ci/test_integration_ci.py
python3 -B scripts/integration_ci.py
python3 -B -m unittest discover -s tests/rehearsal
```

The integration runner owns Azurite, runs backend acceptance twice and drives the browser suites. The pre-push hook validates outgoing revisions in isolation. Actions runs fast CI and integration on pushes and pull requests. Use the [runbook](operations/runbook.md) for failures. In a clean checkout, `python3 -B scripts/release_ci.py` verifies private packages, injected failures, rollback and cleanup. Keep the [rehearsal store](deployment.md#local-release-rehearsal) outside the repository.

## Closeout records

[Issue #8](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/8) is complete. [PR #27](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/27) records independent review of the recovery correction. Issues #2–4 were already complete.

The [retrospective review](reviews/sprint-2-retrospective-review.md) covers 17 merged tickets at the [PR #50 baseline](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/50). Four passed without findings and thirteen passed with non-blocking observations. Sixteen met the completion gates. [#15](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/15) passed the technical review but remains open pending confirmation of the author self-review for PR #45. See the [evidence gap](reviews/sprint-2-retrospective-review.md#issue-15).

On resumption, prioritise the processor's behaviour when a single manifest cannot be read, malformed property names in raw previews, and the CI checks for missing test results. See the report for file references, front-end accessibility observations and suggested regression cases. No implementation changes were made in the review.

## Risks and open work

- The first AEIH-012 integration attempt failed after 274.5 seconds. Cleanup removed the child log. Isolation, a full rerun, clean rehearsal and hosted checks passed. The cause is still unknown. On recurrence record the failing stage, allowed source locations, revision and environment before rerunning. Keep credentials and raw logs private.
- Fixtures cover synthetic partners, short-lived test identities, Chrome and local providers. Production identity, throughput, cloud durability and real ERP behaviour are unverified. An interruption before archival may require a new fetch. Do not promise exactly-once network calls.
- [#19](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/19) keeps Docker and Compose optional. Native execution remains the reference.
- [#33](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/33) reserves distributed tracing. Conditional exporter registration alone does not establish end-to-end traces.
- [#39](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/39) defers Azure deployment. Provisioning and deployment need separate approvals. [AEIH-006](backlog.md#aeih-006--orchestrate-scheduled-partner-sync-in-logic-apps) and AEIH-008 retain cloud dependencies.
- [#42](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/42) retains dedicated hosted failure, recovery and parity evidence. Passing routine Actions checks does not exercise all those scenarios.

## Resume deliberately

Fetch main, inspect the working tree and open issues, and compare the last accepted revision with current CI. Recheck tool versions, the hook and the native journey. Review the [foundation backlog](backlog.md) and [Sprint 2 evidence](sprint-2-backlog.md) with the owner before selecting work. No dedicated Sprint 3 plan was found in the tracked documentation. Keep future priorities unassigned until the owner confirms scope. Follow the [Git workflow](git-workflow.md) on a new branch after assignment.
