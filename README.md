# Automotive Enterprise Integration Hub

AEIH is a .NET 10 and Azure integration platform for connecting automotive OEMs through a common inventory API. Each OEM keeps its source contract. AEIH archives the source response, maps eligible inventory to a canonical format, and uses Azure Logic Apps to schedule and monitor partner runs.

AEIH-001 defines the platform design. AEIH-002 verifies the two external mock contracts and specifies how to map them. The repository contains four projects, Functions host configuration, and a placeholder xUnit test. The routes, adapters, workflows, and Azure resources are planned.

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

| Project | Responsibility |
| --- | --- |
| [AEIH.Core](src/AEIH.Core/) | Canonical inventory, contracts, validation and sync rules |
| [AEIH.Infrastructure](src/AEIH.Infrastructure/) | OEM adapters, outbound HTTP and Azure Blob Storage |
| [AEIH.Functions](src/AEIH.Functions/) | Azure Functions v4 isolated worker, HTTP endpoints and dependency injection |
| [AEIH.Tests](tests/AEIH.Tests/) | Unit and integration tests |

## Documentation

- [Requirements](docs/requirements.md), [architecture](docs/architecture.md), and [architecture decision](docs/decisions/001-integration-architecture.md)
- [API contracts](docs/api-contracts.md), [inventory sync](docs/workflows/inventory-sync.md), and [partner customisation](docs/workflows/partner-customisation.md)
- [Testing strategy](docs/testing-strategy.md), [deployment](docs/deployment.md), and [operations runbook](docs/operations/runbook.md)
- [Onboard an OEM](docs/onboarding-new-oem.md) and [delivery backlog](docs/backlog.md)
