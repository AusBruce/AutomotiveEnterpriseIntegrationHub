# AEIH-009H backend acceptance

[Issue #9](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/9) depends on [#26](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/26) and [#27](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/27). Both merges are present at the starting revision `da9c783`. The harness uses the existing [ingestion API](api-contracts.md), [delivery processor](workflows/erp-delivery.md), [ERP contract](erp-api-contracts.md) and migrations.

## Combined automation

[AEIH-007B](testing-strategy.md#integration-and-end-to-end-automation) runs this harness twice against independent temporary stacks via `python3 -B scripts/integration_ci.py`. Each invocation checks its own host logs, SQL integrity, foreign keys and eleven receipts before the post-cleanup PASS. TC-04 now repeats the partially successful key and compares the full original summary, OEM fetch counters and database snapshot. TC-06 repeats the original key after each outage and lost-response recovery. It requires one B fetch, no A fetch, stable identifiers, a single additional receipt and unchanged SQL on replay. The historical #9 evidence below predates the Operations recovery case.

## Reproduce

Use a POSIX checkout containing the approved commit, .NET 10 with restored packages, Azure Functions Core Tools v4, Azurite Blob, OpenSSL 3 and Python 3.11+ with SQLite. Put `git`, `dotnet`, `func`, `azurite-blob`, `openssl` and `python3` on PATH. From the repository root run the solution gates, then follow the [separate Azurite instructions](testing-strategy.md#azurite-verification) with a dedicated emulator on port 10000. Stop that emulator after the regression.

```sh
dotnet build AEIH.sln
dotnet test AEIH.sln
dotnet test tests/AEIH.Azurite.Tests/AEIH.Azurite.Tests.csproj --logger 'console;verbosity=detailed'
```

Run each acceptance invocation to completion. Each must exit zero and print the final PASS line after cleanup. An assertion failure, missing tool, absent baseline or incomplete run blocks acceptance. Keep Python assertions enabled.

```sh
python3 -B tests/backend/acceptance.py
python3 -B tests/backend/acceptance.py
```

The [runner](../tests/backend/acceptance.py) needs no local settings, external OEM, Entra, cloud storage, Docker or developer certificate. [Host setup](../tests/backend/hosts.py) copies tracked source and project inputs into a private temporary tree. Builds use cached packages with package sources cleared. Core Tools starts the actual isolated worker. One guarded insertion before host construction adds [test-only registrations](../tests/backend/LocalFixture.cs) to the disposable copy. They supply static JWT signing metadata, pin the generated TLS certificate, direct Blob traffic to this run's Azurite account and trace successful writes. A 400 ms poll replaces the worker's 30 s one-shot idle delay. UTC, retry delays, leases and delivery budgets remain real. Revisit the timer override if another 30 s one-shot timer is introduced.

The [HTTPS fixture and proxy](../tests/backend/proxy.py) serve both captured feeds and forward only the configured ERP operations to Kestrel. SQL probes open the ERP file read-only. Only ERP runs migrations and writes business data. Each run generates credentials, selects loopback ports, checks readiness, terminates its own process groups and removes its private tree on normal exit, failure or handled interruption. A port collision can fail startup. A hard kill may leave resources requiring inspection. Never clean a shared emulator or terminate a process based solely on its port.

The [compatibility gate](../tests/backend/contracts.py) reads both approved JSON documents from the pinned Git object. It compares working candidates and the ERP host's embedded document by structure. AEIH has a static specification and live route probes. Even additive changes require review under the [version policy](api-versioning.md). [Mutation tests](../tests/backend/test_contracts.py) edit independent copies in memory. Run them separately with `python3 -B tests/backend/test_contracts.py`. Never regenerate the baseline from the candidate.

## Recorded verification

2026-12-19, macOS 26 arm64, SDK 10.0.405, Core Tools 4.17.0, Azurite 3.38.0, Python 3.13.6, SQLite probe 3.50.4 and OpenSSL 3.5.2. Solution build passed with zero warnings or errors. All 327 application, 95 ERP and 49 separate Azurite tests passed, 471 total with zero failures or skips.

The contract tests first failed without the comparator and the HTTP cases failed without the host fixture. Development runs caught missing write-order evidence, a SKU repeated by request logging from a search URL and a mixed fixture whose invalid row collided with its valid sibling. The harness now records successful SDK writes, selects by partner and warehouse and uses distinct mixed keys. Keep sensitive data out of query strings. Redaction checks cover known synthetic markers in responses and captured host logs, with raw product values forbidden in logs. They cannot certify external logging systems.

Both final runs passed all ten cases with zero skips. Each built both disposable projects with zero warnings or errors. The table maps each AC to the same-numbered TC in the runner.

| AC / TC | Probe | Observed in each run |
| --- | --- | --- |
| 01 | `initial`, `check_run` | Both health calls returned ok. Each unfiltered sync returned 200 with 2 received, 2 accepted, 0 filtered and 0 rejected. Raw writes preceded canonical writes. Manifest, artifact SHA-256, frozen bytes, correlation, delivery and receipt matched. |
| 02 | `initial`, `integrity` | Seeded 30 via batch. OEM-A updated MEL BRK-001 to 50 and inserted SYD FLT-002 at 120. B inserted BNE BRK-001 at 35 and MEL FLT-002 at 80. SQL and GET retained 50 across ERP restart, four unique supplier identities, three receipts, no stock table. |
| 03 | `initial` | Original sync IDs and result on replay, one fetch per OEM. Four concurrent exact POST replays returned the original receipt. A trailing byte and another delivery ID for the same sync each gave 409. SQL unchanged. |
| 04 | `variants` | Mixed 3/1/1/1 returned partial success and one unchanged row. Empty returned zero counts, no_items and receipt 404. All-invalid returned 502 with one rejection and no delivery. Unrelated rows identical. |
| 05 | `ordering` | Newer 50 unchanged 1 with advanced provenance. Intermediate 35 stale 1. Equal conflict 409 rolled back the entire two-row batch. Zero updated 1 and retained description and AUD 129.99. |
| 06 | `recovery` | Both ingestions returned 200. POST 503 then GET 503 persisted uncertainty. After restart GET 404 led to exact POST 200. After a committed POST lost its reply, GET 503 persisted uncertainty and restart GET 200 returned the original receipt. Quantities 36 then 37, each with one new receipt, one update and one unchanged row. |
| 07 | `resilience`, `storage_unavailable` | Malformed archived once, 502. OEM 429 and 500 gave 502 after three attempts each. Timeout gave 504 after three. No phantom delivery. B delivered independently. Stopping Azurite gave 503 before any fetch or write. |
| 08 | `security`, `Backend.safe` | 401 for missing or invalid credentials, 403 for denied partner or write, hidden receipt 404, two visible rows under A scope. URL overrides 400. No unexpected calls or writes. No ERP or SQLite assembly in worker output. Eight process logs passed marker checks. |
| 09 | `OpenApiTests`, `initial`, `variants` | Both candidates and served ERP matched. Eight deliberate operation, required header, schema and security mutations detected. Live active sync 409 with Retry-After 5 and original IDs. Health, partial, replay, paging, item and receipt queries passed. |
| 10 | `integrity`, `run` | Each fresh file applied 20261217100716_InitialMockErp. Unique indexes present, integrity ok, zero foreign key violations, four rows and ten receipts. Both temporary trees removed. |

### Sample trace evidence

Each run prints sync, correlation and delivery IDs plus raw, canonical and receipt hashes for successful deliveries. Receipt hashes cover exact request bytes. The following samples identify both initial feeds and the lost response in each run.

| Run / case | Sync ID | Delivery ID | Receipt payload SHA-256 |
| --- | --- | --- | --- |
| 1 / A | `66197079-7f5b-4305-ba58-d473da6f2e95` | `1a236e25-07d9-4fdf-afe2-ea2111fcc973` | `920692670587104749cbf1693955e8a29e6f10edcbb37879c3cb3acc61e0c7e5` |
| 1 / B | `6ce1deb3-ceea-4a5a-a153-d945ba72cca3` | `0ae86596-1fc4-4fd6-8c0d-ae4f1b9fd3e7` | `48bba4684f7c1f3e0a229d9e07213b656e2c7b28dd8eeec8462a8d9f16b64328` |
| 1 / B lost reply | `980a7601-91d5-40fc-956f-8ae92c4f0c36` | `f4f3d379-838d-48ce-95f1-92126f192d10` | `d103f01c548ca1d77d0a73158da2a1e9f7a96daa90132bf5bc0a872ec781a590` |
| 2 / A | `8c8221e7-e198-4da7-9422-c0fba2c8cb39` | `49f111fb-bcb0-434b-a256-9de248ad6072` | `446855e11a14a326ac2249dfb45202a3f0e00a8baf5468a77eb5aa9fcdb9c94b` |
| 2 / B | `30118fa8-e05e-45b8-a521-d1bd8abd66b2` | `f1b84e4e-ec86-4611-8361-0e541e6a5b7f` | `93ad25b022f14fd8e4b2740b23fc330c57d1b0446c7174f67b474c530a00c376` |
| 2 / B lost reply | `96e87551-0efc-45a5-a74c-ae6bca0cc0b7` | `6aac1e54-47f9-4fa4-ad8a-77ed1899d0c8` | `b60c0425687cd6947a6408a10a5910d9a31a30a6ce14b8f24b05d3e70ea88abd` |

Run 1 A correlation `d15a0f95-9a5f-43a7-8393-98cf7bb36c1b` linked raw `e5732fd03a3d2e8b972369e958dbb6f21436421ae7b5d11d2957c8648e5d4457` to canonical `f6aea94509dd6b1d705d64bbfb0d89a0e54d8740cc26f2b4329f3b87c1cb0f76`.

## Limits and rollback

No production code, routes, specifications, package references, migrations or cloud resources changed. Browser, deployed identity, live OEM, cloud and release checks are outside #9. To roll back, revert the harness and documentation changes and rerun the existing solution and Azurite gates. No data migration or service rollback is necessary. Keep issue #9 open pending independent review, owner acceptance and merge.
