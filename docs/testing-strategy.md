# Testing strategy

Use xUnit and TDD in the [application, mock ERP and separate Azurite projects](../README.md#projects). See [AEIH-010](engineering-maintenance.md) for test discovery, application coverage and dependency review. Use the captured [OEM-A](../mocks/oem-a/inventory.json) and [OEM-B](../mocks/oem-b/inventory.json) bodies as deterministic inputs for adapter tests. Use separate synthetic cases, a controllable clock and HTTP handler, and inject faults at Storage boundaries. Avoid live OEM calls in pull-request tests.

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

## Local CI and push validation

Run `python3 -B scripts/fast_ci.py` as described in the [CI runbook](operations/runbook.md#fast-ci). It includes `python3 -B tests/ci/test_pre_push.py`, which uses disposable Git repositories and a small substitute runner to exercise real push transport without recursively running the suite. Verify idempotent installation, conflict refusal, independent ref tips, tag deduplication, mixed deletion, dirty files, staged repairs and recursive invocation.

For hook changes, also use a disposable full clone and a local bare receiver with the real runner. Push a passing commit, then commit a compiler error and separately a failing test. Attempt each push with a local repair left uncommitted. Compare `git ls-remote` before and after both rejections, verify the checkout and index remain intact, then commit the correction and verify the receiver advances. Record timings and exit codes. Never send the fault commits to a shared remote.

[AEIH-007A #36](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/36) retains local and configuration checks. Hosted runner parity, negative controls, recovery and log inspection moved to [AEIH-007E #42](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/42). Record unavailable runs as such.

## Integration and end-to-end automation

[AEIH-007B #37](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/37) runs separately from fast CI. From a full trusted checkout use the [fast toolchain](operations/runbook.md#fast-ci) plus Functions Core Tools v4, Azurite Blob, OpenSSL 3, Python with SQLite and Google Chrome on macOS or Linux. Keep assertions enabled. Use the pinned Node/npm in the calling shell. The locked frontend install supplies Playwright. No Docker, running emulator, credentials or live suppliers are needed. Allow NuGet and npm restores.

```sh
python3 -B scripts/integration_ci.py
```

The [runner](../scripts/integration_ci.py) owns Blob port 10000, uses temporary loopback backend ports and serializes browser use of 5173 and 4173. Start with all three fixed ports free. Each suite has its own deadline. The runner rebuilds the solution for the backend's offline package cache and runs `npm ci --ignore-scripts` and `npm run build` in frontend before browser verification.

| Gate | Required evidence |
| --- | --- |
| Storage | The [separate Azurite project](#azurite-verification) produces a fresh TRX report with at least 55 passing results and no skips, including stale ETags, lease breaks and restart. |
| Backend | Two [native passes](backend-acceptance.md#combined-automation) each print the final cleanup marker. Both cover synthetic OEMs, 30 → 50 replacement, contracts, authorisation, SQLite, replay, uncertainty and restart recovery. |
| Browser | In frontend, `npm run test:browser` with JSON reporting requires all four or more passing cases and no skipped or flaky results. `npm run test:live` and `npm run test:suppliers` separately verify pending versus delivered inventory, scoped access, repeated clicks, same-key replay and persisted changes through the real APIs. The inventory suite also exercises [checked recovery](../frontend/README.md#failed-deliveries) after a lost ERP acknowledgement and a transient refusal. The same browser compares [overview counts and timestamps](../frontend/README.md#operations-overview) with authorised API responses before and after recovery, then checks partner denial. The supplier suite also checks [run history](../frontend/README.md#run-history) in a read-only Chrome tab through a lost ERP acknowledgement and its subsequent confirmation. Each must confirm cleanup. |
| Full stack | In frontend, `npm run test:acceptance` syncs both OEMs from Chrome, checks scoped history, evidence and inventory against native providers, then restores a disposable SQLite backup. Require the [journey and cleanup marker](full-stack-acceptance.md). |
| Failure paths | Run `python3 -B tests/ci/test_integration_ci.py` separately with the ports free. Check listener ownership, timeout, missing evidence and sanitisation. A temporary test command fails or waits for interruption while the real emulator runs. Verify the next complete invocation passes. |

The existing [Actions workflow](../.github/workflows/fast-ci.yml) schedules the integration job after fast CI on push and pull_request. The owner deferred hosted execution and run evidence to [#42](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/42). All local gates still apply. See [troubleshooting](operations/runbook.md#integration-failures).

## Release verification

Follow the [local release guide](deployment.md#local-release-rehearsal). The release harness stays separate from pre-push checks. Run the packaging and rollback regression cases with `python3 -B -m unittest discover -s tests/rehearsal`. Run `python3 -B scripts/release_ci.py` to test both revisions, package, verify, inject faults and finish with a clean activation. After packaging, run the [interruption and retry checks](operations/runbook.md#release-rollback).

The [smoke driver](../tests/rehearsal/smoke.py) selects extracted application paths in the 009H harness, avoiding its source build. A [separate adapter](../tests/rehearsal/StartupHook.cs) supplies the existing synthetic JWT metadata, local certificate pin and private Blob endpoint only to the test worker. Production projects have no reference to this adapter. Core Tools uses the published output with `--no-build`. The ERP runs its packaged DLL. Static HTTP must serve the packaged page and assets and return 404 on the inventory API path.

Each activation starts with an empty SQLite database. Check both health endpoints, missing authentication, denied B access and an authorised A sync. Compare archived and canonical hashes, frozen delivery bytes, one receipt and inventory provenance. Verify same-key replay, one fetch, no B fetch, SQLite integrity and state after an ERP restart. Recheck the baseline with identical probes during rollback. Fresh data verifies compatibility with a new database only. A downgrade against retained production data needs separate migration testing.

## Backend acceptance

Use the [native runbook](backend-acceptance.md#reproduce) for authenticated HTTP verification. After the solution and separate Azurite regressions, run `python3 -B tests/backend/acceptance.py` twice from the root. Each invocation owns a fresh local backend. A missing prerequisite, assertion failure, redaction failure or incomplete run blocks submission.

## Operations API

Run the [backend acceptance commands](backend-acceptance.md#reproduce) twice for the isolated HTTP gate after the solution and separate Azurite regressions. The suite also exercises [the nine local operations](operations-v1.md) with delegated tokens and the real ERP HTTP service. The original 009H fixture still checks ten receipts. One extra eligible operator recovery must produce the eleventh, with no further receipt or OEM fetch on duplicate requests.

Run `python3 -B tests/backend/test_contracts.py` independently to check both approved baselines, the eight negative copies and the separate operations candidate. The [response checks](../tests/backend/ops_contract.py) exercise required fields, types, alternatives and bounds for the HTTP samples. They cover the schema features used by these operations. The existing baselines and comparator remain pinned.

### AEIH-009I results

On 2026-12-19, macOS 26 arm64, .NET SDK 10.0.405, Core Tools 4.17.0, Azurite 3.38.0 and Python 3.13.6, `dotnet build AEIH.sln` succeeded with zero warnings or errors. `dotnet test AEIH.sln` passed 336 application and 95 ERP tests. `dotnet test tests/AEIH.Azurite.Tests/AEIH.Azurite.Tests.csproj --logger 'console;verbosity=detailed'` passed 55 on a disposable emulator. Total 486, zero failed or skipped.

The [unit cases](../tests/AEIH.Tests/Http/OperationsTests.cs) first failed on missing types. Real HTTP returned 404 on the missing overview and settings routes. The [provider regressions](../tests/AEIH.Azurite.Tests/RecoveryTests.cs) initially observed changed ETags after missing or damaged frozen bytes. Concurrent requests exposed a race before the first grant checkpoint became visible. Self-review cases first exposed an untrusted stored reason and the wrong rejection code for no_items. All passed after correction. Development runs also exposed proxy response ordering, a schema checker assumption about price alternatives and an MSBuild child exit. The disposable builds now use a single node and no shared build servers.

| AC | Actual evidence from [native HTTP](../tests/backend/operations.py) and [Azurite](../tests/AEIH.Azurite.Tests/OperationHistoryTests.cs) |
| --- | --- |
| 01 | A-only overview returned one initial run, both partners returned two. Separate counts later showed five failed A ingestions and one no_items. |
| 02 | Denied, stale, absent, wildcard and malformed updates rejected. Disabled new keys returned 404 after restart. The original replay retained its response and fetch count. The lease race admitted a key only when a manifest existed. |
| 03 | ERP HTTP returned two authorised rows versus four with both roles. MEL quantity filtering preserved 129.99 display text. Literal percent search and maximum page returned empty items. |
| 04 | Combined status filters, out-of-window dates, beyond-end paging, invalid sorting, repeated parameters and wrong-partner filters exercised. |
| 05 | UUID lookup preserved original IDs, update count and matching detail. Hidden IDs returned 404. Scoped reads ignored a corrupt sibling prefix. |
| 06 | Missing Inspect permission returned 403. All four evidence forms exercised. Malformed raw redacted, all-invalid rejection count one, damaged or missing content 502, oversized raw 422. |
| 07 | Three cycles exhausted. Two concurrent requests and a terminal repeat shared one grant. Exactly one GET 404 and one replay POST 200 followed. One new receipt and no supplier fetch. |
| 08 | Actor and attempt conflicts, stale, denied, busy, terminal, no_items and quarantined cases covered. Missing and altered frozen bodies preserved ETags, grant count and call counts. |
| 09 | Cancellation, malformed evidence, invalid input and simulated ERP 401, 429, 503, 504 and malformed 200 mapped safely. An unauthorised filter still returned 403 after stopping Azurite, authorised reads returned 503. |
| 10 | Three contract tests passed. Live operation samples matched the candidate. Legacy health, sync, partial, active 409, Retry-After and exact replay remained green. |

The separate scan measurement returned 25 manifests at 13,873 stored bytes in 27 calls and 12 ms, and 250 at 138,729 bytes in 261 calls and 164 ms. A 251st manifest at 139,284 total stored bytes triggered query_limit_exceeded after 261 calls in 109 ms. The measurements apply to small local manifests. Larger documents may reach the byte limit earlier. No new index was introduced. No browser, external identity, live supplier or cloud verification was in scope.

Two consecutive `python3 -B tests/backend/acceptance.py` runs passed with no failures or skips, zero temporary build warnings or errors, nine checked process logs per run and successful cleanup. Initial OEM-A sync IDs were `d5bdee04-d413-4fe8-828a-63e23a2e56cb` and `3db2918f-7de4-413d-a9e1-88962ecb2c6b`. Each run retained four inventory rows and passed SQLite integrity and foreign-key checks after the operator recovery.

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

AEIH-009B evidence: the runnable pre-migration scaffold failed 37 tests. The first green run passed 42 including auth tests. Two additional strict datatype and cross-receipt tests brought the suite to 44. Two process starts against one disposable file retained two suppliers and one migration. Invalid credentials return 401 and invalid correlation returns 400. Database constraint tests exercise writes directly.

## Transactional ERP inventory

Run from the repository root with the local Blob emulator running for the separate Azurite project.

```sh
dotnet build AEIH.sln
dotnet test AEIH.sln --no-build
dotnet test tests/AEIH.Azurite.Tests
dotnet test tests/AEIH.MockErp.Tests --filter 'FullyQualifiedName~InventoryHttpTests|FullyQualifiedName~InventoryOrderingTests'
```

[HTTP tests](../tests/AEIH.MockErp.Tests/InventoryHttpTests.cs) start ASP.NET Core hosts against temporary migrated SQLite files. [Ordering tests](../tests/AEIH.MockErp.Tests/InventoryOrderingTests.cs) compare effective values and observations one tick apart. The initial 26 HTTP cases compiled and failed with 404 before route registration. All 26 subsequently passed. An additional failing test exposed unknown query parameters accepted by health. Shared GET validation now rejects them.

| Acceptance criteria | Verification |
| --- | --- |
| AC-01, AC-02 | Submit 30 then 50, restart the host and check quantity, retained fields, exact decimal text and receipt. |
| AC-03, AC-04 | Compare the saved receipt after replay with a different trace header. Change one byte or reuse a partner sync under another delivery ID and expect 409. |
| AC-05, AC-06 | Check stale skips, equal conflicts, newer equivalent observations, zero stock, malformed batches, duplicate keys, exact prices and bounds. |
| AC-07, AC-08 | Abort an inventory update via a SQLite trigger and verify rollback. Race independent hosts and hold a write lock to exercise 503 and retry. |
| AC-09, AC-10 | Check literal search, ordering, pagination, scoped totals, hidden details, missing credentials and read/write permissions. Compare required fields with embedded OpenAPI. |

On 2026-12-18 the solution built with zero warnings or errors. All 162 application tests, 94 ERP tests and five separate Azurite tests passed with zero failures or skips. The ERP suite includes 44 foundation tests, 43 HTTP cases and seven ordering cases.

A separate loopback HTTPS check used a disposable SQLite file and a temporary backend token. The client disabled certificate verification for this local check. OEM-A BRK-001/MEL changed from 30 to 50. Restart, replay and receipt lookup preserved the original receipt. A trailing space on the same request produced 409. OEM-B inserted 10,000 rows in one batch. Replay returned the same receipt and page 10,000 at size one returned quantity 10,000 in ascending quantity order. SQLite contained 10,001 inventory rows and three receipts. Integrity and foreign key checks passed. The captured host log contained neither the token nor the full OEM-A update body. This exercised direct ERP submission. See [adapter verification](#erp-destination-adapter) for the outbound timeout and TLS checks.

## Verified snapshot reader

Run `dotnet test tests/AEIH.Tests --filter FullyQualifiedName~SnapshotVerifierTests` and the complete [Azurite suite](#azurite-verification). Use only the local emulator. The tests tamper with unique synthetic runs, including deleting artifacts belonging to those test cases.

AEIH-009D began with 28 failing unit cases and 21 failing Azurite cases. After the first green run a further test exposed acceptance of malformed raw content-type metadata. Sharing archive verification with ingestion recovery fixed it. Final verification passed 198 application tests (36 new reader cases), 94 Mock ERP tests and 27 separate Azurite tests (22 new cases), zero failures or skips. The solution built with zero warnings and errors.

- [Unit cases](../tests/AEIH.Tests/Storage/SnapshotVerifierTests.cs) exercise identity, pinned revisions, attempt membership, precise timestamps and prices, invalid rows, duplicate keys, status and count consistency.
- [Blob cases](../tests/AEIH.Azurite.Tests/VerifiedSnapshotTests.cs) check unchanged ETags, zero extra fetches, partial and empty results, cancellation, missing artifacts, altered bytes, references and metadata. Rehashed documents still fail schema, count, row and rejection validation.
- [Recovery cases](../tests/AEIH.Azurite.Tests/InventoryBlobIntegrationTests.cs) reject a persisted snapshot before terminal commit, accept it after recovery and verify reuse across attempts with the original observation.

## ERP destination adapter

Run `dotnet test tests/AEIH.Tests --filter FullyQualifiedName~ErpDestinationTests` from the repository root. The [72 deterministic cases](../tests/AEIH.Tests/Erp/ErpDestinationTests.cs) use a generated test credential, synthetic snapshots, a controlled HTTP handler and captured logs. No live service or cloud credentials are required.

| Issue #6 | Evidence |
| --- | --- |
| AC-01, AC-02 | Compare v1 fields, original instants, ordered keys, nulls, zero and exact decimal extrema. Compare preparations, defensive copies, transmitted bytes and SHA-256. |
| AC-03 | Accept 1 and 10,000 rows. Reject zero, 10,001, excessive UTF-8 size, invalid scalar values, duplicate keys, mixed partners and malformed values before transport. |
| AC-04 | Inspect method, URI, headers and bearer. Reject invalid origins and credentials. Inspect the default transport for disabled redirects and cookies. |
| AC-05, AC-06 | Verify matching and all-stale receipts. Reject incomplete, malformed, oversized, mismatched and inconsistent confirmations on both paths. |
| AC-07, AC-08 | Assert one attempt for refusal, throttling, server faults, transport errors and timeout. Check bounded retry hints, allowlisted conflicts, lookup absence and cancellation. |
| AC-09 | Resolve the registered client and check log identifiers, status and outcome. Exclude credentials, idempotency headers, inventory and server text. |

The corrected RED run had 66 failing cases. After the first green pass, three additional failures exposed lost conflict detail and a discarded large retry delay. Final regression passed 270 application, 94 Mock ERP and 27 separate Azurite tests with no skips. The solution built without warnings or errors.

A temporary local smoke harness used two partial synthetic ingestion runs, the verified reader and a disposable ERP SQLite file. The default client correctly refused an untrusted localhost certificate. With the exact public development certificate pinned in the harness only, POST, GET and replay confirmed both batches. SQLite held one row at 50 after 30 and two receipts. Foreign keys passed. The adapter retains standard TLS validation. This smoke exercise did not run a durable processor.

## Durable ERP processor

For [issue #7](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/7), run `dotnet build AEIH.sln`, `dotnet test AEIH.sln` and the separate [Azurite command](#azurite-verification). The [processor tests](../tests/AEIH.Tests/Erp/DeliveryProcessorTests.cs) use a fixed clock. The [worker tests](../tests/AEIH.Tests/Erp/DeliveryWorkerTests.cs) check host configuration and scopes. The [storage cases](../tests/AEIH.Azurite.Tests/DeliveryTests.cs) use isolated container prefixes, real leases, a controlled destination and synthetic feeds. Detailed output includes delivery IDs and hashes. See [local operation and rollback](workflows/erp-delivery.md#local-durable-processor).

| AC / TC | Reproducible checks |
| --- | --- |
| 01, 04 | Disabled discovery makes zero requests. Inclusive acceptance cutover and explicit enrollment exclude historical, provisional and failed runs. Interrupt creation after commit, page from restart and compare identity, manifest ETag and fetch count. |
| 02, 05 | Race independent clients. Inspect a single record and ID, one lease, a rejected stale ETag and the next owner's reread. |
| 03, 07 | Compare accepted rows for 4/2/1/1 counts. Inspect private bytes, SHA-256, observation and checkpoint before submission. Verify empty runs have no receipt. Preserve incomplete attempt evidence. |
| 06, 10 | Cancel preparation, break a lease, trigger failed renewal, reject stale completion and interrupt status storage. Repeat recovery with one POST and unchanged ID. |
| 08 | Fail checkpoint persistence after upload. Compare the reused bytes and ETag. Block altered or inaccessible bodies. |
| 09 | Exercise mapping failure, valid and inconsistent receipts, permanent refusal, rate limit and uncertain outcome. Check persisted attempts, counts and no early retry or lookup. See the recovery tests below for eligible retries. |
| 11 | Inject list, read and create failures. Check bounded scans, cancellation, scope isolation and safe logs. |

On 2026-12-18, macOS 26 arm64, .NET SDK 10.0.405 and Azurite 3.38.0, the build had zero warnings or errors. All 283 application, 94 mock ERP and 42 Azurite tests passed with zero skips. Tests first exposed missing processor, storage and worker types. Provider tests then caught an empty final continuation token and a conditional create racing a lease. A further failing case caught incomplete in-progress evidence being overwritten. Regression includes 13 new application and 15 new storage cases. No live ERP, OEM or cloud service is required for these cases.

## ERP recovery

For [issue #8](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/8) run `dotnet build AEIH.sln`, `dotnet test AEIH.sln` and the separate [Azurite suite](#azurite-verification). The [adapter and processor cases](../tests/AEIH.Tests/Erp/ErpRecoveryTests.cs) script HTTP responses, UTC, monotonic time, jitter and waits. [Storage tests](../tests/AEIH.Azurite.Tests/RecoveryTests.cs) use independent Azurite clients. The [commit fault test](../tests/AEIH.MockErp.Tests/DeliveryRecoveryTests.cs) uses the real adapter and an in-process ERP server with disposable SQLite and a simulated delivery store. See [recovery and rollback](workflows/erp-delivery.md#bounded-recovery-policy).

| AC / TC | Observable result |
| --- | --- |
| 01 | Discard successful POST response after commit. One GET confirms the same ID and hash. SQLite contains one receipt and quantity 50. |
| 02 | Delta and HTTP date honored. Invalid and missing hints use backoff. Long waits defer across scans without early HTTP. |
| 03, 04 | Timeout, disconnect, 503 and malformed success persist uncertainty before lookup. A 404 permits identical replay. Throttled replay still requires lookup next cycle. |
| 05, 06 | Lookup denial or outage never resends. Wrong sync or hash quarantines. All eight definitive refusal codes, missing and modified bodies stop writes. |
| 07 | Check the five-second deadline, 15-second cycle, three attempts including GET and three cycles. Resume legacy evidence with its first attempt counted. |
| 08 | Shutdown during HTTP or delay, lease break during backoff and a late successful response cannot cause inline replay or stale writes. |
| 09 | Check authorized grant, actor and action evidence, concurrency, expected attempt, exhausted state, terminal and quarantine exclusions. |
| 10 | While the ERP circuit defers a second delivery, a named OEM client still fetches successfully. Check cooldown, safe logs and request counts. |

On 2026-12-18, macOS 26 arm64, .NET SDK 10.0.405 and Azurite 3.38.0, the build had zero warnings or errors. All 319 application, 95 mock ERP and 48 storage tests passed without skips. The initial red run had 10 missing reconciliation behaviors. Later failing cases exposed premature handling of a throttled replay and missing eligibility on legacy uncertain responses. Two additional failures distinguished an interrupted response after 200 headers from an invalid receipt. Regression passed after the fixes.

### Permanent replay refusal regression

For the [PR #26](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/26) review finding, run `dotnet test AEIH.sln --filter FullyQualifiedName~PermanentReplayRefusal` and the separate [Azurite suite](#azurite-verification). Before the correction, all eight HTTP cases and one storage case returned failed_permanent. The new [decision](workflows/erp-delivery.md#state-transitions) applies when the original POST is still uncertain.

- TC-04 / TC-06 cover a lost acknowledgement, GET 404 and the same frozen POST refused with 400, 401, 403, 404, 409, 413, 415 or 422. Each preserves the original ID, bytes and safe refusal evidence. The record remains confirmation_unknown with quarantine enabled, no receipt and no next eligible time. The existing first-POST refusal cases still end in failed_permanent.
- The Azurite case defers after a 503, restarts, observes GET 404 and replay 422, then scans again one hour later. The stored record remains unchanged with two POSTs, one GET and one OEM fetch.

The corrected branch passed the solution build with zero warnings and errors on macOS arm64, .NET SDK 10.0.405 and Azurite 3.38.0. The full runs passed 327 application, 95 mock ERP and 49 storage tests, zero failures or skips. The correction does not reclassify previously persisted terminal records. Investigate historical refusals with possible earlier sends using the original ERP receipt evidence.
