# Automotive Enterprise Integration Hub

[![Fast CI on main](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/actions/workflows/fast-ci.yml/badge.svg?branch=main)](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/actions/workflows/fast-ci.yml?query=branch%3Amain)

Two automotive suppliers can sell the same brake pad under the same SKU, report stock in different formats and ship from different warehouses. AEIH converts those feeds into supplier-specific availability and lets an operator trace each quantity back to its source and ERP receipt.

**Local MVP accepted — Development temporarily paused.** The owner accepted the native local MVP in [PR #49](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/49). It runs with synthetic OEM feeds, Azurite and a SQLite-backed Mock ERP. No production environment or live customer data is involved.

![Operations dashboard showing ingestion outcomes, ERP delivery states and recent activity](docs/operations/dashboard.png)

*React dashboard with mixed synthetic outcomes from the browser suite.* [View the same dashboard against the local backend](docs/operations/dashboard-live.png).

## How inventory reaches the ERP

```mermaid
flowchart LR
    UI["React operations"] -->|Sync| API["Functions HTTP API"]
    API -->|Fetch| OEM["OEM-A and OEM-B fixtures"]
    OEM -->|Source JSON| API
    API -->|Map| MAP["Adapters and validation"]
    API -->|Raw archive| B[("Private blobs in Azurite")]
    MAP -->|Canonical snapshot| B
    B -->|Committed snapshot| W["Delivery worker"]
    W -->|Frozen batch| ERP["Mock ERP"]
    ERP -->|Atomic transaction| DB[("SQLite")]
    ERP -->|Receipt| W
    W -->|Delivery state| B
    UI -->|Read and recover| OPS["Operations API"]
    OPS -->|Checked recovery| W
    OPS -->|Run evidence| B
    OPS -->|Inventory query| ERP
```

1. **Ingest.** The operator requests a sync for a configured partner. Functions checks access and claims the idempotency key. It archives the source response before committing the mapped snapshot and run outcome.
2. **Map.** [OEM-A](mocks/oem-a/inventory.json) reports `inventory[].sku` and `stock`. [OEM-B](mocks/oem-b/inventory.json) reports `products[].partNumber` and `availability.quantity`. Both map to [canonical inventory](docs/api-contracts.md#oem-field-mapping) with separate counts for accepted, filtered and rejected rows.
3. **Deliver.** The opt-in worker verifies the committed snapshot and freezes the batch. The ERP replaces availability by partner, SKU and warehouse. In acceptance, 30 brake pads in Melbourne became **50**. Another supplier's 35 in Brisbane stayed separate.
4. **Confirm.** The ERP commits stock and receipt together. A lost acknowledgement can leave ingestion successful and delivery uncertain. Recovery looks up the receipt first. An eligible replay reuses the original bytes, delivery ID and key. Conflicts and quarantines stay protected.

## Operations dashboard

Operators can filter persisted stock, manage supplier settings, inspect a run and request checked recovery. The overview counts authorised runs and separates ingestion from ERP confirmation.

| [Run history](docs/operations/run-history.png) | [Run details](docs/operations/run-details.png) |
| --- | --- |
| [![Filtered run history with separate delivery states](docs/operations/run-history.png)](docs/operations/run-history.png) | [![Run details with processing counts and evidence](docs/operations/run-details.png)](docs/operations/run-details.png) |

[Failed delivery controls](docs/operations/failed-deliveries.png) · [Receipt after recovery](docs/operations/recovery-receipt.png) · [Frontend guide](frontend/README.md)

## Work locally

Use a full Git clone on macOS or Linux with .NET 10, Python 3.11+ with SQLite, Node 24.24.0, npm 11.21.3, Functions Core Tools v4, Azurite Blob, OpenSSL 3 and Chrome. Follow the [native prerequisites](docs/testing-strategy.md#integration-and-end-to-end-automation). Start at the repository root with ports 10000, 4173 and 5173 free.

```sh
python3 -B scripts/install_hooks.py
python3 -B scripts/fast_ci.py
(cd frontend && npm run test:acceptance)
```

Fast CI builds the solution and installs the locked frontend packages. The acceptance command starts disposable services, drives Chrome through both supplier syncs and checks the restored database before cleanup. For an interactive inventory tab use `(cd frontend && npm run test:live -- --inspect)`. See the [handover](docs/project-handover.md) for the recovery demonstration.

### Run the HTTP API locally

Use the [Functions setup and health probes](docs/local-development.md#run-the-http-api-locally) for manual ingestion. The example configuration references external synthetic feeds. The acceptance suite uses local fixtures.

### Run the Mock ERP locally

Follow the [HTTPS, SQLite and replay instructions](docs/local-development.md#run-the-mock-erp-locally). Only the Mock ERP writes supplier stock and receipts.

### Run the React shell locally

After the locked install, run `(cd frontend && npm run dev)` and open [the workspace](http://127.0.0.1:5173/). The shell has no sign-in flow. Protected reads need a delegated session. Use the acceptance harness for authorised data.

## Security and verification

Functions validates bearer tokens and enforces partner permissions. Operations requires delegated access and checks Read, Inspect, Settings and Recover separately. The browser never holds the ERP credential or accesses Blob storage directly. The native harness injects short-lived synthetic identities at a test proxy. Keep local settings and databases outside Git.

| [Accepted test evidence](docs/full-stack-acceptance.md) | Result |
| --- | --- |
| Solution and frontend | 430 .NET and 201 frontend tests passed |
| Providers and browser | 55 Azurite tests, two backend passes, nine Playwright cases and three live Chrome suites passed |
| Recovery and compatibility | SQLite restore and replay verified. Eight deliberate OpenAPI breaks detected. |

The pre-push hook runs fast CI. [GitHub Actions](.github/workflows/fast-ci.yml) runs fast checks followed by integration on pushes and pull requests. Both jobs passed on [the accepted main revision](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/actions/runs/52641494801).

Run `python3 -B scripts/integration_ci.py` for the full provider and browser suite. In a clean checkout, `python3 -B scripts/release_ci.py` rehearses packaging and rollback on loopback. [Testing strategy](docs/testing-strategy.md) · [Private rehearsal](docs/deployment.md#local-release-rehearsal)

## Projects

| Location | Responsibility |
| --- | --- |
| [Core](src/AEIH.Core) | C# validation, sync, ordering of delivery steps and recovery policy |
| [Infrastructure](src/AEIH.Infrastructure) | OEM adapters, resilient HTTP clients, Blob storage and ERP transport |
| [Functions](src/AEIH.Functions) | .NET 10 isolated HTTP worker, access checks and local processor registration |
| [Mock ERP](src/AEIH.MockErp.Api) | ASP.NET Core, EF Core, SQLite transactions and receipt queries |
| [Frontend](frontend) | React, TypeScript, Vite, TanStack Query and Zod |
| [Tests](tests) and [scripts](scripts) | xUnit, native providers, CI and rehearsal. [Frontend tests](frontend/tests) use Vitest and Playwright. |

## Limits and roadmap

The local MVP demonstrates deterministic recovery with simulated partners. Production identity, cloud operations, load and disaster recovery remain unverified. One intermittent integration failure remains unexplained despite successful reruns. Optional Compose, distributed tracing, Azure deployment and dedicated hosted failure validation remain deferred. No next sprint is active.

[Retrospective reviews](docs/reviews/sprint-2-retrospective-review.md) · [Project handover](docs/project-handover.md) · [Architecture](docs/architecture.md) · [OEM onboarding](docs/onboarding-new-oem.md) · [Delivery policy](docs/workflows/erp-delivery.md) · [Operations API](docs/operations-v1.md) · [Sprint 2 backlog](docs/sprint-2-backlog.md) · [Runbook](docs/operations/runbook.md)
