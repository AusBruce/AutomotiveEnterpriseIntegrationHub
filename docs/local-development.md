# Running individual services

Use the [native demonstration](project-handover.md#run-the-complete-application) for an authorised, fully isolated session.
These optional manual checks start individual processes. Run each section from the repository root.
Keep credentials in the local shell and use only synthetic data. Stop each foreground process with Ctrl+C.

## Run the HTTP API locally

Start Azurite and run the dedicated integration suite once to create or confirm the private development containers. The [Azurite verification commands](testing-strategy.md#azurite-verification) include both steps. Start the Functions host in a second terminal from the Functions project directory. The Worker SDK launches Core Tools from its build output when you use `dotnet run`.

```sh
cd src/AEIH.Functions
cp -n local.settings.example.json local.settings.json
dotnet run -- --address 127.0.0.1 --port 7006
```

If `local.settings.json` already exists, merge the [example's Values](../src/AEIH.Functions/local.settings.example.json) before starting. Check for `FUNCTIONS_WORKER_RUNTIME=dotnet-isolated`, `AzureWebJobsStorage=UseDevelopmentStorage=true`, `Authentication__AllowLocalAnonymous=true`, `Storage__ConnectionString=UseDevelopmentStorage=true`, and both `Oem__oem-a__Endpoint` and `Oem__oem-b__Endpoint`. The [launch profile](../src/AEIH.Functions/Properties/launchSettings.json) selects Development, and the arguments after `--` pass the loopback address and port to Core Tools. Local anonymous mode requires both Development and the local opt-in. Leave operations disabled in this mode. Production and Azure-hosted instances require Entra authentication.

The example endpoints below use external Mocki feeds for new sync keys. Use the [isolated backend checks](backend-acceptance.md#reproduce) for offline regression.

```sh
curl -i http://127.0.0.1:7006/api/health
curl -i http://127.0.0.1:7006/api/v1/inventory/oem-a/sync \
  -H 'Content-Type: application/json' -H 'Idempotency-Key: local-oem-a-001' --data '{}'
curl -i http://127.0.0.1:7006/api/v1/inventory/oem-b/sync \
  -H 'Content-Type: application/json' -H 'Idempotency-Key: local-oem-b-001' --data '{}'
```

Repeat either POST with its original key to replay the saved result. Use a new key for a fresh run. The [deployment guide](deployment.md#functions-http-authentication) describes Entra token and partner role requirements.

## Run the React shell locally

Use Node 24.24.0 and npm 11.21.3. From the repository root, run the following commands. With nvm installed, run `nvm use` after changing directory to select the project version.

```sh
cd frontend
npm ci --ignore-scripts
npm run dev
```

Open [the local workspace](http://127.0.0.1:5173/). **API connection** checks one read on the local Functions host. **Supplier inventory** shows persisted availability with server-side filtering, sorting and paging. **Manage suppliers** shows registered suppliers, manual sync and local enablement. The shell issues no credentials. Expect “Authentication required” on a protected host. For disposable, authorised Chrome tests with synthetic data, stop Vite and follow the [inventory walkthrough](../frontend/README.md#supplier-inventory) or [supplier management instructions](../frontend/README.md#supplier-management).

## Run the Mock ERP locally

The local Mock ERP accepts transactional supplier inventory batches and serves inventory and delivery receipts. For manual checks submit batches directly. For automatic delivery, configure the [ERP destination adapter](workflows/erp-delivery.md#erp-destination-adapter) and explicitly enrol synthetic runs in the [local worker](workflows/erp-delivery.md#local-durable-processor). The standalone ERP needs the .NET 10 SDK, restored packages and a local ASP.NET Core HTTPS development certificate. No Docker, Azure or Functions host is required. Run from the repository root in a local terminal.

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

Expect 401 without credentials, 200 with `{"status":"ok"}` when authenticated and a document listing health plus five [ERP operations](erp-api-contracts.md). The example grants read and write access to both suppliers. For queries only, configure just the read permission. Never pass tokens to React. The local opaque bearer scheme maps a single random token (32–256 ASCII letters, digits, hyphens or underscores) to configured supplier codes and read/write permissions. It is restricted to Development and rejects Azure site markers. Keep the default HTTPS loopback binding. Production Functions authentication is unchanged.

To try a write against a fresh local file, run these commands in the same shell with the server in the background. Repeat the POST unchanged to retrieve the original receipt. The [batch example](erp-api-contracts.md#synthetic-update-fixture) includes the expected hash and required fields.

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

Alternatively, copy [the blank configuration example](../src/AEIH.MockErp.Api/appsettings.Development.example.json) to the ignored `appsettings.Development.json` beside it and set a local random token there. Environment variables override the file. Never track this file. On startup EF migrates the ignored `src/AEIH.MockErp.Api/.local/mock-erp.db` and seeds the two suppliers once. To use another persistent location, set `Erp__DatabasePath` to a writable absolute file path outside source control. Restart with the same path to retain state.

```sh
dotnet test tests/AEIH.MockErp.Tests
sqlite3 -readonly src/AEIH.MockErp.Api/.local/mock-erp.db 'SELECT PartnerCode, DisplayName FROM Suppliers ORDER BY PartnerCode;'
```

The SQLite CLI is optional. See [schema and migration notes](erp-database-design.md#initialmockerp-migration) and [engineering workflow](agile-development.md).
