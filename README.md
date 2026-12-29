# Automotive Enterprise Integration Hub

AEIH is a .NET 10 and Azure integration platform for connecting automotive OEMs through a common inventory API. Each OEM keeps its source contract. AEIH archives the source response, maps eligible inventory to a canonical format, and records integration results. See [AEIH-006](docs/backlog.md#aeih-006--orchestrate-scheduled-partner-sync-in-logic-apps) for the current Logic Apps scope.

AEIH exposes liveness and inventory synchronisation through the .NET 10 Functions worker. The sync route fetches the configured OEM feed, archives the source payload and persists its canonical snapshot and run result. A separate [local delivery worker](docs/workflows/erp-delivery.md#local-durable-processor) can send verified snapshots to the mock ERP. The [operations API](docs/operations-v1.md) provides authorised queries, inspection, supplier settings and recovery. Both features require explicit local opt-in.

## Verified mock feeds

Both Mocki feeds returned two synthetic inventory records on 2026-12-15. The fixtures are the unmodified response bodies.

| Partner | Fixture | Record collection |
| --- | --- | --- |
| `oem-a` | [OEM-A inventory](mocks/oem-a/inventory.json) | `inventory[]` |
| `oem-b` | [OEM-B inventory](mocks/oem-b/inventory.json) | `products[]` |

See the [mapping contract](docs/api-contracts.md#oem-field-mapping) for the complete field paths and validation rules.

## Work locally

After cloning, follow the [CI prerequisites and hook guide](docs/operations/runbook.md#fast-ci). On macOS or Linux run these commands from the root with the pinned Node and npm versions active.

```sh
python3 -B scripts/install_hooks.py
python3 -B scripts/fast_ci.py
```

Each normal push runs the same checks on isolated copies of the outgoing commits. Fix failures before retrying. No application host, browser or Azure account is required. The [Git workflow](docs/git-workflow.md) covers review and manual merge.

Use the .NET 10 SDK. Install Azure Functions Core Tools v4 when you need to run the Functions host locally.

```sh
dotnet build AEIH.sln
dotnet test AEIH.sln
```

The solution runs application tests and mock ERP tests with SQLite. Run the [separate Azurite suite](docs/testing-strategy.md#azurite-verification) for actual storage and lease verification. Keep local credentials and `local.settings.json` out of Git.

### Local integration and end-to-end tests

With the [native prerequisites](docs/testing-strategy.md#integration-and-end-to-end-automation) installed, run the complete provider and browser suite from the repository root.

```sh
python3 -B scripts/integration_ci.py
```

It runs dedicated Blob tests, two backend passes, Playwright, real inventory and supplier journeys. The heavier suite runs separately from pre-push CI. See [failure recovery](docs/operations/runbook.md#integration-failures).

### Rehearse a release locally

From a clean, trusted feature checkout, use the [local release guide](docs/deployment.md#local-release-rehearsal). Run this separately from development and pre-push CI.

```sh
python3 -B scripts/release_ci.py
```

The rehearsal verifies two revisions, tests the packaged applications on loopback and exercises rollback. It leaves private bundles and sanitised reports on this machine. It creates no tag, public release or Azure resources.

### Verify the local backend with synthetic data

For authenticated HTTP checks without external OEM calls, follow the [native test setup](docs/backend-acceptance.md#reproduce). Use a POSIX shell, restored .NET packages, Core Tools v4, Azurite Blob, OpenSSL 3 and Python 3.11+ with SQLite. Stop the separate test emulator when finished with it. From the repository root run the contract tests and two independent acceptance runs.

```sh
python3 -B tests/backend/test_contracts.py
python3 -B tests/backend/acceptance.py
python3 -B tests/backend/acceptance.py
```

Each acceptance run starts its own Functions host, HTTPS fixtures, mock ERP, SQLite database and Azurite. It verifies health, authenticated sync, replay, access failures, delivery and operations, then removes its fixtures. Look for the final PASS line after cleanup. See [coverage and dependency checks](docs/engineering-maintenance.md) for the separate maintenance gates.

### Run the HTTP API locally

Start Azurite and run the dedicated integration suite once to create or confirm the private development containers. The [Azurite verification commands](docs/testing-strategy.md#azurite-verification) include both steps. Start the Functions host in a second terminal from the Functions project directory. The Worker SDK launches Core Tools from its build output when you use `dotnet run`.

```sh
cd src/AEIH.Functions
cp -n local.settings.example.json local.settings.json
dotnet run -- --address 127.0.0.1 --port 7006
```

If `local.settings.json` already exists, merge the [example's Values](src/AEIH.Functions/local.settings.example.json) before starting. Check for `FUNCTIONS_WORKER_RUNTIME=dotnet-isolated`, `AzureWebJobsStorage=UseDevelopmentStorage=true`, `Authentication__AllowLocalAnonymous=true`, `Storage__ConnectionString=UseDevelopmentStorage=true`, and both `Oem__oem-a__Endpoint` and `Oem__oem-b__Endpoint`. The [launch profile](src/AEIH.Functions/Properties/launchSettings.json) selects Development, and the arguments after `--` pass the loopback address and port to Core Tools. Local anonymous mode requires both Development and the local opt-in. Leave operations disabled in this mode. Production and Azure-hosted instances require Entra authentication.

The example endpoints below use external Mocki feeds for new sync keys. Use the [isolated backend checks](#verify-the-local-backend-with-synthetic-data) for offline regression.

```sh
curl -i http://127.0.0.1:7006/api/health
curl -i http://127.0.0.1:7006/api/v1/inventory/oem-a/sync \
  -H 'Content-Type: application/json' -H 'Idempotency-Key: local-oem-a-001' --data '{}'
curl -i http://127.0.0.1:7006/api/v1/inventory/oem-b/sync \
  -H 'Content-Type: application/json' -H 'Idempotency-Key: local-oem-b-001' --data '{}'
```

Repeat either POST with its original key to replay the saved result. Use a new key for a fresh run. The [deployment guide](docs/deployment.md#functions-http-authentication) describes Entra token and partner role requirements.

### Run the React shell locally

Use Node 24.24.0 and npm 11.21.3. From the repository root, run the following commands. With nvm installed, run `nvm use` after changing directory to select the project version.

```sh
cd frontend
npm ci --ignore-scripts
npm run dev
```

Open [the local workspace](http://127.0.0.1:5173/). **API connection** checks one read on the local Functions host. **Supplier inventory** shows persisted availability with server-side filtering, sorting and paging. **Manage suppliers** shows registered suppliers, manual sync and local enablement. The shell issues no credentials. Expect “Authentication required” on a protected host. For disposable, authorised Chrome tests with synthetic data, stop Vite and follow the [inventory walkthrough](frontend/README.md#supplier-inventory) or [supplier management instructions](frontend/README.md#supplier-management).

## Projects

| Project | Responsibility |
| --- | --- |
| [AEIH.Core](src/AEIH.Core/AEIH.Core.csproj) | Canonical inventory, validation, ingestion, delivery and recovery rules |
| [AEIH.Infrastructure](src/AEIH.Infrastructure/AEIH.Infrastructure.csproj) | OEM and ERP adapters, outbound HTTP and Blob Storage |
| [AEIH_Functions](src/AEIH.Functions/AEIH_Functions.csproj) | Functions v4 isolated worker, HTTP endpoints and service registration |
| [AEIH.MockErp.Api](src/AEIH.MockErp.Api/AEIH.MockErp.Api.csproj) | Local HTTPS ERP service and SQLite owner |
| [AEIH.Tests](tests/AEIH.Tests/AEIH.Tests.csproj) | Application and HTTP boundary tests |
| [AEIH.MockErp.Tests](tests/AEIH.MockErp.Tests/AEIH.MockErp.Tests.csproj) | ERP API, adapter, migration and SQLite provider tests |
| [AEIH.Azurite.Tests](tests/AEIH.Azurite.Tests/AEIH.Azurite.Tests.csproj) | Separate Blob integration and lease tests |
| [React dashboard](frontend/package.json) | Local operations shell, typed AEIH read client and supplier inventory |

## Documentation

- [Sprint 2 plan](docs/sprint-2-backlog.md), [ERP requirements](docs/erp-requirements.md), [ERP API design](docs/erp-api-contracts.md) and [version policy](docs/api-versioning.md)
- [Requirements](docs/requirements.md), [architecture](docs/architecture.md), and [architecture decision](docs/decisions/001-integration-architecture.md)
- [API contracts](docs/api-contracts.md), [inventory sync](docs/workflows/inventory-sync.md), and [partner customisation](docs/workflows/partner-customisation.md)
- [Testing strategy](docs/testing-strategy.md), [deployment](docs/deployment.md), and [operations runbook](docs/operations/runbook.md)
- [Onboard an OEM](docs/onboarding-new-oem.md) and [delivery backlog](docs/backlog.md)

## Run the Mock ERP locally

The local Mock ERP accepts transactional supplier inventory batches and serves inventory and delivery receipts. For manual checks submit batches directly. For automatic delivery, configure the [ERP destination adapter](docs/workflows/erp-delivery.md#erp-destination-adapter) and explicitly enrol synthetic runs in the [local worker](docs/workflows/erp-delivery.md#local-durable-processor). The standalone ERP needs the .NET 10 SDK, restored packages and a local ASP.NET Core HTTPS development certificate. No Docker, Azure or Functions host is required. Run from the repository root in a local terminal.

```sh
dotnet dev-certs https --check
dotnet restore src/AEIH.MockErp.Api
export ASPNETCORE_ENVIRONMENT=Development
export Erp__Token="$(openssl rand -hex 32)"
export Erp__Partners__0=oem-a Erp__Partners__1=oem-b
export Erp__Permissions__0=read Erp__Permissions__1=write
dotnet run --project src/AEIH.MockErp.Api --no-launch-profile
```

If the certificate is missing, set up a development certificate first. Use a trusted localhost certificate for curl. Keep the token private. To run the checks below in the same terminal, start the final command in the background with `&` and save `erp_pid=$!`. Wait for the listening message. Stop that process with `kill "$erp_pid"` when finished.

```sh
curl -i https://localhost:7101/api/v1/health
printf 'Authorization: Bearer %s\n' "$Erp__Token" | curl -i -H @- https://localhost:7101/api/v1/health
printf 'Authorization: Bearer %s\n' "$Erp__Token" | curl -fsS -H @- https://localhost:7101/openapi/v1.json
```

Expect 401 without credentials, 200 with `{"status":"ok"}` when authenticated and a document listing health plus five [ERP operations](docs/erp-api-contracts.md). The example grants read and write access to both suppliers. For queries only, configure just the read permission. Never pass tokens to React. The local opaque bearer scheme maps a single random token (32–256 ASCII letters, digits, hyphens or underscores) to configured supplier codes and read/write permissions. It is restricted to Development and rejects Azure site markers. Keep the default HTTPS loopback binding. Production Functions authentication is unchanged.

To try a write against a fresh local file, run these commands in the same shell with the server in the background. Repeat the POST unchanged to retrieve the original receipt. The [batch example](docs/erp-api-contracts.md#synthetic-update-fixture) includes the expected hash and required fields.

```sh
erp_url=https://localhost:7101/api/v1
batch='{"schemaVersion":1,"deliveryId":"67b56120-fc5a-4abd-b356-1151352e2d41","syncId":"9a1bb70b-3d08-4fdb-8579-83b485ce22f1","partnerCode":"oem-a","observedAtUtc":"2026-12-17T05:00:00Z","items":[{"sku":"BRK-001","warehouseCode":"MEL","availableQuantity":50,"description":"Front Brake Pad","unitPrice":129.99,"currencyCode":"AUD","sourceUpdatedAtUtc":null}]}'
printf 'Authorization: Bearer %s\n' "$Erp__Token" | curl -fsS -H @- \
  -H 'Content-Type: application/json' \
  -H 'Idempotency-Key: 67b56120-fc5a-4abd-b356-1151352e2d41' \
  -H 'X-Correlation-ID: 41024c4d-874b-4c7c-8712-92d599cef89e' \
  --data-binary "$batch" "$erp_url/supplier-inventory/batches"
printf 'Authorization: Bearer %s\n' "$Erp__Token" | curl -fsS -H @- "$erp_url/supplier-inventory?partnerCode=oem-a&search=BRK-001"
printf 'Authorization: Bearer %s\n' "$Erp__Token" | curl -fsS -H @- "$erp_url/deliveries/67b56120-fc5a-4abd-b356-1151352e2d41"
```

On an empty database expect one insert and quantity 50. The contract example assumes an existing row at 30 and therefore counts one update.

Alternatively, copy [the blank configuration example](src/AEIH.MockErp.Api/appsettings.Development.example.json) to the ignored `appsettings.Development.json` beside it and set a local random token there. Environment variables override the file. Never track this file. On startup EF migrates the ignored `src/AEIH.MockErp.Api/.local/mock-erp.db` and seeds the two suppliers once. To use another persistent location, set `Erp__DatabasePath` to a writable absolute file path outside source control. Restart with the same path to retain state.

```sh
dotnet test tests/AEIH.MockErp.Tests
sqlite3 -readonly src/AEIH.MockErp.Api/.local/mock-erp.db 'SELECT PartnerCode, DisplayName FROM Suppliers ORDER BY PartnerCode;'
```

The SQLite CLI is optional. See [schema and migration notes](docs/erp-database-design.md#initialmockerp-migration) and [engineering workflow](docs/agile-development.md).
