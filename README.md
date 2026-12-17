# Automotive Enterprise Integration Hub

AEIH is a .NET 10 and Azure integration platform for connecting automotive OEMs through a common inventory API. Each OEM keeps its source contract. AEIH archives the source response, maps eligible inventory to a canonical format, and records integration results. See [AEIH-006](docs/backlog.md#aeih-006--orchestrate-scheduled-partner-sync-in-logic-apps) for the current Logic Apps scope.

AEIH exposes liveness and inventory synchronisation through the .NET 10 Functions worker. The sync route fetches the configured OEM feed, archives the source payload and persists its canonical snapshot and run result.

## Verified mock feeds

Both Mocki feeds returned two synthetic inventory records on 2026-12-15. The fixtures are the unmodified response bodies.

| Partner | Fixture | Record collection |
| --- | --- | --- |
| `oem-a` | [OEM-A inventory](mocks/oem-a/inventory.json) | `inventory[]` |
| `oem-b` | [OEM-B inventory](mocks/oem-b/inventory.json) | `products[]` |

See the [mapping contract](docs/api-contracts.md#oem-field-mapping) for the complete field paths and validation rules.

## Work locally

Use the .NET 10 SDK. Install Azure Functions Core Tools v4 when you need to run the Functions host locally.

```sh
dotnet build AEIH.sln
dotnet test AEIH.sln
```

The solution tests cover canonical validation, OEM adapters, HTTP resilience and integration orchestration. Run the [separate Azurite suite](docs/testing-strategy.md#azurite-verification) for actual storage and lease verification. Keep local credentials and `local.settings.json` out of Git.

### Run the HTTP API locally

Start Azurite and run the dedicated integration suite once to create or confirm the private development containers. The [Azurite verification commands](docs/testing-strategy.md#azurite-verification) include both steps. Start the Functions host in a second terminal from the Functions project directory. The Worker SDK launches Core Tools from its build output when you use `dotnet run`.

```sh
cd src/AEIH.Functions
cp -n local.settings.example.json local.settings.json
dotnet run -- --address 127.0.0.1 --port 7006
```

If `local.settings.json` already exists, merge the example's `Values` before starting. Check for `Authentication__AllowLocalAnonymous=true`, `Storage__ConnectionString=UseDevelopmentStorage=true`, and both `Oem__oem-a__Endpoint` and `Oem__oem-b__Endpoint`. The launch profile selects Development, and the arguments after `--` pass the loopback address and port to Core Tools. Local anonymous mode requires both Development and the local opt-in. Production and Azure-hosted instances require Entra authentication.

```sh
curl -i http://127.0.0.1:7006/api/health
curl -i http://127.0.0.1:7006/api/v1/inventory/oem-a/sync \
  -H 'Content-Type: application/json' -H 'Idempotency-Key: local-oem-a-001' --data '{}'
curl -i http://127.0.0.1:7006/api/v1/inventory/oem-b/sync \
  -H 'Content-Type: application/json' -H 'Idempotency-Key: local-oem-b-001' --data '{}'
```

Repeat either POST with its original key to replay the saved result. Use a new key for a fresh run. The [deployment guide](docs/deployment.md#functions-http-authentication) describes Entra token and partner role requirements.

| Project | Responsibility |
| --- | --- |
| [AEIH.Core](src/AEIH.Core/) | Canonical inventory, contracts, validation and sync rules |
| [AEIH.Infrastructure](src/AEIH.Infrastructure/) | OEM adapters, outbound HTTP and Azure Blob Storage |
| [AEIH.Functions](src/AEIH.Functions/) | Azure Functions v4 isolated worker, HTTP endpoints and dependency injection |
| [AEIH.Tests](tests/AEIH.Tests/) | Unit and integration tests |

## Documentation

- [Sprint 2 plan](docs/sprint-2-backlog.md), [ERP requirements](docs/erp-requirements.md), [ERP API design](docs/erp-api-contracts.md) and [version policy](docs/api-versioning.md)
- [Requirements](docs/requirements.md), [architecture](docs/architecture.md), and [architecture decision](docs/decisions/001-integration-architecture.md)
- [API contracts](docs/api-contracts.md), [inventory sync](docs/workflows/inventory-sync.md), and [partner customisation](docs/workflows/partner-customisation.md)
- [Testing strategy](docs/testing-strategy.md), [deployment](docs/deployment.md), and [operations runbook](docs/operations/runbook.md)
- [Onboard an OEM](docs/onboarding-new-oem.md) and [delivery backlog](docs/backlog.md)
