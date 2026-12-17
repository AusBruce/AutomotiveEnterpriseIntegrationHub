# Testing strategy

Use xUnit and TDD in the existing test project. The current empty fact verifies test discovery only. Use the captured [OEM-A](../mocks/oem-a/inventory.json) and [OEM-B](../mocks/oem-b/inventory.json) bodies as deterministic inputs for adapter tests. Use separate synthetic cases, a controllable clock and HTTP handler, and inject faults at Storage boundaries. Avoid live OEM calls in pull-request tests.

| Level | What to verify |
| --- | --- |
| Unit | The four unfiltered canonical rows in the mapping contract, case and leading-zero preservation in SKUs, normalized location and currency, decimal prices without rounding, null source timestamps, filtering order, counts, zero and negative values, missing fields, duplicates and incompatible source shapes |
| HTTP and resilience | Response mapping, missing and invalid headers, disabled partners, arbitrary URL rejection, OEM 429 in both Retry-After formats, transient 5xx, connection failure, body and total deadlines, cancellation in flight and during backoff, OEM circuit isolation and recovery, and safe structured logs |
| Storage integration | Byte-for-byte archive including malformed JSON, concurrent claims, terminal replay, lease expiration, and injected failures before archive, between archive and result, and between result and completion |
| Functions host | Real HTTP route discovery, 200 health, sync summary and error envelope, response correlation, idempotency under parallel calls, and no secret or payload exposure |
| Workflow | One healthy partner plus one failed partner, a partial HTTP 200, Catch after failure and timeout, skipped and all-failed outcomes, and targeted recovery with the original key |
| Development Azure smoke | Both external mocks reachable, authorised managed-identity access, unauthorised callers denied, Storage write with runtime identity, Logic Apps recurrence, and correlated Application Insights and workflow telemetry |

Use a local Azure Storage emulator where it supports the specific conditional-write and lease semantics being tested. Confirm cloud RBAC and identity behavior in an approved development environment. Exercise response loss after completion as well as process interruption before completion. Assert at most one terminal result per key and that valid sibling work survives partial failures. For schema evolution, test tolerance of an extra field and rejection of removed or retyped required fields. Verify `observedAtUtc` stays stable after replay and is never substituted for a missing source timestamp.

In CI, run `dotnet build AEIH.sln` and `dotnet test AEIH.sln`. Publish test results and coverage. Keep cloud smoke tests separate from deterministic PR checks. Use [backlog acceptance criteria](backlog.md) to trace behaviour to tickets.

## Azurite verification

With Azurite 3.38.0 or a compatible version installed, start the Blob emulator from the repository root.

```sh
mkdir -p .azurite
azurite-blob --silent --location .azurite --blobHost 127.0.0.1 --blobPort 10000
```

Run the dedicated project from another terminal. It connects to loopback using `UseDevelopmentStorage=true` and creates the three private development containers when missing. It uses unique synthetic run keys and retains the blobs for inspection. The separate project keeps `dotnet test AEIH.sln` independent of the emulator. Emulator connectivity failures fail the dedicated test run.

```sh
dotnet test tests/AEIH.Azurite.Tests/AEIH.Azurite.Tests.csproj --logger 'console;verbosity=detailed'
```

The detailed output identifies persisted blob names, checksums, counts and recovered runs. Tests download the raw payload, canonical snapshot and manifest through the SDK, check container access, and exercise two independent providers and a stale lease. The stale-owner scenario breaks a real lease to simulate takeover without waiting for expiry. Unit tests inject ambiguous write acknowledgements and lost responses.

## Functions HTTP verification

Run the solution suite for request validation, status and response mapping, correlation replay, and authentication and partner authorization tests. The signing tests use locally generated tokens and test issuer metadata, so they run without Entra connectivity.

For a live local check, follow the [Functions startup commands](../README.md#run-the-http-api-locally). Call health and POST a fresh key for each OEM. Repeat each POST with its original key and a different `X-Correlation-ID`. Confirm the response retains the same body, sync ID and original correlation header. In Azurite, compare the raw and canonical checksums to the terminal manifest and verify one attempt per completed key. Local signed-token tests and the live local smoke serve different purposes. Production Entra and platform throttling require validation in the deployed environment.

Run `dotnet run -- --address 127.0.0.1 --port 7006` from `src/AEIH.Functions` using the default launch profile. If local startup asks for `Authentication:TenantId` and `Authentication:Audience`, check that the ignored `local.settings.json` includes `Authentication__AllowLocalAnonymous=true` from the example and that the Development profile loaded. The sample also includes the application storage and both OEM endpoint values needed for sync.

## Mock ERP foundation

Run `dotnet test tests/AEIH.MockErp.Tests` or the full solution. Tests use independent temporary SQLite files and actual migrations. Inspect `sqlite_schema`, `pragma_table_list`, foreign key actions and constraint errors. Check exact decimal conversion, a second connection during a receipt-first transaction, rollback, reopening, seed count and authentication claims. See [local startup](../README.md#run-the-mock-erp-locally) for HTTPS checks. No supplier HTTP calls, Azurite or Docker are needed for ERP-only tests.

AEIH-009B evidence: the runnable pre-migration scaffold failed 37 tests. The first green run passed 42 including auth tests. Two additional strict datatype and cross-receipt tests brought the suite to 44. Two process starts against one disposable file retained two suppliers and one migration. Invalid credentials return 401, invalid correlation returns 400 and the runtime document lists only health. Database constraint tests simulate writes directly. There is no inventory submission endpoint yet.
