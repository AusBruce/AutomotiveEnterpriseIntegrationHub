# Architecture

## Repository baseline

The solution contains four `net10.0` projects. Core has no direct NuGet dependencies or project references. Infrastructure references Core. Functions references Core and Infrastructure. Tests references all three. Preserve `AEIH_Functions.csproj`.

| Project | Direct packages observed |
| --- | --- |
| Infrastructure | `Azure.Identity` 1.21.0, `Azure.Storage.Blobs` 12.30.2, `Microsoft.Extensions.Http` 11.0.1, `Microsoft.Extensions.Http.Resilience` 11.1.0 |
| Functions | `Microsoft.Azure.Functions.Worker` 2.52.0, `Microsoft.Azure.Functions.Worker.Sdk` 2.0.7, `Microsoft.Azure.Functions.Worker.Extensions.Http.AspNetCore` 2.1.1, `Microsoft.Azure.Functions.Worker.OpenTelemetry` 1.2.0, `OpenTelemetry.Extensions.Hosting` 1.15.3, `Azure.Monitor.OpenTelemetry.Exporter` 1.7.0 |
| Tests | `Microsoft.NET.Test.Sdk` 17.14.1, `xunit` 2.9.3, `xunit.runner.visualstudio` 3.1.4, `Moq` 4.21.0, `coverlet.collector` 6.0.4 |

Functions configures ASP.NET Core integration and conditionally registers the Azure Monitor OpenTelemetry exporter. Core contains canonical inventory validation and the OEM adapter interfaces. Infrastructure contains the OEM-A and OEM-B adapters and their registration extension. The test project covers canonical validation and adapter behaviour with captured fixtures and stub HTTP handlers.

## Target design

```mermaid
flowchart LR
  Ops[Authorised operator] -->|HTTPS| Fn[Azure Functions v4]
  La[Logic Apps Consumption] -->|Entra token and partner sync request| Fn
  Fn --> Sync[Sync service]
  Sync --> Adapters[Partner C# adapters]
  Adapters --> A[External OEM A mock]
  Adapters --> B[External OEM B mock]
  Sync --> Raw[(Raw Blob container)]
  Sync --> Results[(Run and result Blob containers)]
  Fn --> Ai[Application Insights]
  La --> Mon[Azure Monitor diagnostics]
```

| Component | Responsibility |
| --- | --- |
| AEIH.Core | Owns the Azure-independent canonical model, shared validation, sync rules and interfaces. |
| C# integration adapters in AEIH.Infrastructure | Validate source envelopes, deserialize typed DTOs and apply mapping and filters. Use configured `HttpClientFactory` clients, bounded OEM retries and cancellation. Infrastructure also implements the storage interfaces. |
| Azure Functions | Hosts both standard HTTP routes, applies input validation and partner authorisation, resolves services through DI and maps outcomes to HTTP responses. |
| Azure Logic Apps Consumption | Runs schedules, fans out calls by partner, handles Try/Catch paths, aggregates independent outcomes and routes notifications. |
| Azure Blob Storage | Holds original OEM bytes, canonical output and durable idempotency and run state in separate private containers. |
| Application Insights | Receives Function request, dependency and error telemetry. Correlate it with Logic Apps diagnostics using partner, run and correlation identifiers. |
| Managed Identity | Lets the Logic App obtain an Entra token for the Function App and the Function access Storage through scoped Azure RBAC. |
| Bicep | Defines repeatable Azure resources, access roles and environment settings. |
| GitHub Actions | Builds and tests code, validates infrastructure and coordinates approved releases using federated authentication. |

Both verified mocks return one object containing an array. OEM-A uses a flat row shape, and OEM-B nests availability and pricing. Each adapter uses the [field mapping contract](api-contracts.md#oem-field-mapping). Treat each mock response as one snapshot in v1. Start with a proposed 5 MiB body and 10,000 item cap. Confirm production feed limits and paging before relying on full-snapshot semantics. Reject incomplete or oversized feeds and record the reason with any available evidence. Never treat a truncated archive as complete. The output is a per-run canonical inventory artifact and a manifest. A future consumer should read results only once the manifest reaches a successful terminal state.

The adapter exposes `FetchAsync` and `Transform` separately. Fetch returns the complete response body, content type and acquisition time for archival. Transform retains that time, returns one result per source row in source order and distinguishes wire errors, Core validation errors and configured filtering. The resolver selects a registered adapter by normalized partner code. The named HTTP clients disable redirects, and one configurable deadline covers both the headers and the response body. Throttling retains upstream status and Retry-After metadata for AEIH-003E. The adapters make no automatic retries.

The future host composition root can call `AddOemInventoryAdapters(configuration.GetSection("Oem"))` and provide the `oem-a` and `oem-b` subkeys. Each requires `Endpoint` from the approved environment configuration. Optional settings are `ExpectedIdentity` (defaults to the OEM envelope identity), `RequestTimeout` (defaults to eight seconds), and `AllowedLocations` (an empty list keeps all valid locations). The registration is available to hosts and tests. Functions does not call it yet.

## Storage and recovery

Separate private raw, canonical result and run-state containers. Derive a run lookup from the normalized partner and a hash of the idempotency key. Store the request fingerprint, original sync and correlation IDs, phase, attempt ownership, archive reference, counts and terminal outcome. Create the run record with `If-None-Match: *`. Use a renewable lease on the run blob to serialize claims, and require both the current lease ID and ETag for manifest updates.

Record each attempt ID before writing data. Use deterministic, attempt-scoped object names and conditionally create immutable archive and result objects. On takeover, verify any complete artifacts from prior attempts against their run identity, checksum and applicable rules revision before adopting them. A stale attempt can leave an unreferenced object but cannot commit the manifest. Only publish result references through the terminal manifest, after all required writes succeed. Reconcile unreferenced objects under the retention policy. This sequence allows recovery between writes without a cross-blob transaction.

An interrupted or storage-blocked run may resume with the same key when the lease is free. Reuse an existing archive before fetching again. If a response never made it to durable storage, that exact response may be unavailable after process loss. Record the incident through telemetry where possible, fail closed, and fetch again only as part of controlled recovery. A stored terminal upstream or data failure is replayed as recorded. Retain run state for at least the published deduplication window.

See the [API contracts](api-contracts.md), [sync workflow](workflows/inventory-sync.md) and [architecture decision](decisions/001-integration-architecture.md). [Azure Blob concurrency](https://learn.microsoft.com/en-us/azure/storage/blobs/concurrency-manage)
