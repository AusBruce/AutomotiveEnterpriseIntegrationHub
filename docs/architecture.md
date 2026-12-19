# Architecture

## Repository baseline

The solution contains six `net10.0` projects. Core has no direct NuGet dependencies or project references. Infrastructure references Core. Functions references Core and Infrastructure. AEIH.Tests references all three. AEIH.MockErp.Api is independent. AEIH.MockErp.Tests references both the API and Infrastructure for adapter integration tests. AEIH.Azurite.Tests references Infrastructure and runs separately. Preserve `AEIH_Functions.csproj`.

| Project | Direct packages observed |
| --- | --- |
| Infrastructure | `Azure.Identity` 1.21.0, `Azure.Storage.Blobs` 12.30.2, `Microsoft.Extensions.Http` 11.0.1, `Microsoft.Extensions.Http.Resilience` 11.1.0 |
| Functions | `Microsoft.Azure.Functions.Worker` 2.52.0, `Microsoft.Azure.Functions.Worker.Sdk` 2.0.7, `Microsoft.Azure.Functions.Worker.Extensions.Http.AspNetCore` 2.1.1, `Microsoft.Azure.Functions.Worker.OpenTelemetry` 1.2.0, `OpenTelemetry.Extensions.Hosting` 1.15.3, `Azure.Monitor.OpenTelemetry.Exporter` 1.7.0, `Microsoft.AspNetCore.Authentication.JwtBearer` and `Microsoft.Bcl.Cryptography` 10.0.16 |
| Mock ERP | `Microsoft.EntityFrameworkCore.Sqlite` and `Microsoft.EntityFrameworkCore.Design` 10.0.16 |
| All three test projects | `Microsoft.NET.Test.Sdk` 17.14.1, `xunit` 2.9.3, `xunit.runner.visualstudio` 3.1.4 |
| AEIH.Tests only | `Moq` 4.21.0, `coverlet.collector` 6.0.4 |
| AEIH.MockErp.Tests only | `Microsoft.AspNetCore.Mvc.Testing` 10.0.16 |

[Functions startup](../src/AEIH.Functions/Program.cs) configures ASP.NET Core integration and conditionally registers the Azure Monitor OpenTelemetry exporter. Core contains canonical inventory validation and the OEM adapter interfaces. Infrastructure contains the OEM-A and OEM-B adapters and their registration extension. [Mock ERP startup](../src/AEIH.MockErp.Api/Program.cs) applies migrations and serves the embedded [ERP OpenAPI document](openapi/mock-erp-v1.json). See the [dependency review](engineering-maintenance.md#dependency-review) for resolved versions and findings.

## Sprint 2 delivery boundary

Sync ends at the terminal ingestion manifest. The opt-in [local processor](workflows/erp-delivery.md#local-durable-processor) implements [ADR 002](decisions/002-erp-delivery-architecture.md). It reads verified committed snapshots and uses the [ERP destination adapter](workflows/erp-delivery.md#erp-destination-adapter) to submit frozen batches and confirm receipts. [Delivery recovery](workflows/erp-delivery.md#bounded-recovery-policy) is independent of supplier sync replay. The [local operations API](operations-v1.md) checks delegated partner permissions before queries, inspection, settings changes or recovery. Only the [mock ERP](../README.md#run-the-mock-erp-locally) writes SQLite.

[ERP endpoints](../src/AEIH.MockErp.Api/Http/InventoryEndpoints.cs) check permissions and supplier scope. BatchReader validates and fingerprints the original bytes. [InventoryService](../src/AEIH.MockErp.Api/Services/InventoryService.cs) applies observation ordering and atomically commits receipts and supplier availability. [InventoryQueries](../src/AEIH.MockErp.Api/Http/InventoryQueries.cs) restricts reads to authorised suppliers and performs filtering, ordering and paging in SQLite.

The [AEIH-006 status](backlog.md#aeih-006--orchestrate-scheduled-partner-sync-in-logic-apps) distinguishes the manually verified standalone OEM-A workflow from the multi-partner Azure target below. Cloud deployment is paused.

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

Both verified mocks return one object containing an array. OEM-A uses a flat row shape, and OEM-B nests availability and pricing. Each adapter uses the [field mapping contract](api-contracts.md#oem-field-mapping). Treat each mock response as one snapshot in v1. The adapters enforce a 5 MiB body and 10,000 item cap. Confirm production feed limits and paging before relying on full-snapshot semantics. Reject incomplete or oversized feeds and record the reason with any available evidence. Never treat a truncated archive as complete. The output is a per-run canonical inventory artifact and a manifest. Consumers must read results only once the manifest reaches a successful terminal state.

The adapter exposes `FetchAsync` and `Transform` separately. Fetch returns the complete response body, content type and acquisition time for archival. Transform retains that time, returns one result per source row in source order and distinguishes wire errors, Core validation errors and configured filtering. The resolver selects a registered adapter by normalized partner code. JSON parsing and schema validation occur outside the HTTP retry pipeline.

The Functions host calls `AddOemInventoryAdapters(configuration.GetSection("Oem"))` with the `oem-a` and `oem-b` subkeys. Each requires `Endpoint` from the approved environment configuration. `ExpectedIdentity` defaults to the OEM envelope identity. An empty `AllowedLocations` list keeps all valid locations.

### OEM HTTP resilience

Each named client has its own resilience pipeline. The order is total timeout, circuit breaker, retry, and attempt timeout. Both timeouts include reading the complete response body. The total also includes retry waits. The client disables redirects and uses this pipeline for its deadlines. Any resilience handlers previously configured on the client are removed to keep a single retry layer. [Microsoft .NET HTTP resilience](https://learn.microsoft.com/en-us/dotnet/core/resilience/http-resilience)

| Named setting | Default | Effect |
| --- | --- | --- |
| `RequestTimeout` | 8 seconds | Maximum duration of one attempt, including the body |
| `TotalRequestTimeout` | 30 seconds | Overall deadline. Configurable up to 30 seconds. |
| `MaxRetryAttempts` | 2 | Extra attempts for eligible GET requests. Set 0 to disable retries. |
| `RetryBaseDelay` | 250 milliseconds | Base delay for exponential backoff with jitter |
| `CircuitFailureRatio` | 0.5 | Failure ratio that opens the circuit after minimum throughput |
| `CircuitMinimumThroughput` | 5 requests | Minimum completed request volume used to evaluate the ratio |
| `CircuitSamplingDuration` | 60 seconds | Window used to evaluate the breaker |
| `CircuitBreakDuration` | 30 seconds | Open period before allowing a recovery probe |

Eligible failures include 429, 500, 502, 503 and 504 responses, transient connection faults and attempt timeouts. Use the OEM's delay for a valid 429 Retry-After header. If it cannot fit within the remaining budget, return the throttling classification and original header values immediately. The breaker observes the outcome of a fetch after its retries and rejects requests while open with the existing upstream-error classification. Breaker state is local to the process and isolated by OEM. These settings take effect when the client pipeline is initialized. Restart the host to apply configuration changes consistently.

Structured attempt logs carry the configured partner, correlation ID when available, HTTP status when received, zero-based retry attempt, elapsed milliseconds and classification. The request summary records the attempt count and total elapsed time including retry waits. The caller can set the UUID on the current activity using `aeih.correlation_id`. The logger can also use a W3C trace ID. It records no request URLs, credentials or raw payloads.

## Storage and recovery

Separate private raw, canonical result and run-state containers. Derive a run lookup from the normalized partner and a hash of the idempotency key. Store the request fingerprint, original sync and correlation IDs, phase, attempt ownership, archive reference, counts and terminal outcome. Create the run record with `If-None-Match: *`. Use a renewable lease on the run blob to serialize claims, and require both the current lease ID and ETag for manifest updates.

Record each attempt ID before writing data. Use deterministic, attempt-scoped object names and conditionally create immutable archive and result objects. On takeover, verify any complete artifacts from prior attempts against their run identity, checksum and applicable rules revision before adopting them. A stale attempt can leave an unreferenced object but cannot commit the manifest. Only publish result references through the terminal manifest, after all required writes succeed. Reconcile unreferenced objects under the retention policy. This sequence allows recovery between writes without a cross-blob transaction.

An interrupted or storage-blocked run may resume with the same key when the lease is free. Reuse an existing archive before fetching again. If a response never made it to durable storage, that exact response may be unavailable after process loss. Record the incident through telemetry where possible, fail closed, and fetch again only as part of controlled recovery. A stored terminal upstream or data failure is replayed as recorded. Retain run state for at least the published deduplication window.

AEIH-004 implements the reusable `InventorySyncService`. It validates a typed v1 request, resolves the adapter, claims the run, archives and checkpoints the raw bytes, transforms the archived payload, writes the canonical snapshot when usable, and publishes the terminal outcome. The Functions host validates Entra bearer tokens and partner roles, parses the wire request, and maps the service outcome to the public HTTP response.

| Container | Naming and content |
| --- | --- |
| `integration-runs` | `{partner}/{SHA-256-of-key}.json` stores the request fingerprint, original IDs, pinned revisions, attempt IDs, artifact references and terminal outcome. |
| `raw-payloads` | `{partner}/{sync-id}/{attempt-id}.json` stores the original bytes, even for malformed JSON. Metadata includes the SHA-256, original content type when present, observation time, run IDs and revisions. |
| `canonical-snapshots` | Same attempt-scoped naming. Stores canonical v1 records, counts and safe row rejection diagnostics. Metadata links the artifact to the source SHA-256. |

The run lease lasts 60 seconds and renews every 20 seconds. Manifest writes require the current lease ID and ETag. An ambiguous write returns `storage_unavailable` when its outcome cannot be confirmed. A repeat with the same key can adopt verified artifacts from recorded attempts or replay an already committed terminal outcome. Recovery checks the pinned adapter and rules revisions before continuing. Changes to mapping code require an adapter revision bump. A worker can refetch when interruption leaves no durable archive, so the lease bounds manifest ownership without guaranteeing exactly-once upstream calls. [Azure blob leases](https://learn.microsoft.com/en-gb/azure/storage/blobs/storage-blob-lease)

See the [API contracts](api-contracts.md), [sync workflow](workflows/inventory-sync.md) and [architecture decision](decisions/001-integration-architecture.md). [Azure Blob concurrency](https://learn.microsoft.com/en-us/azure/storage/blobs/concurrency-manage)
