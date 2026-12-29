# AEIH operations shell

[AEIH-011A · Issue #12](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/12) provides the workspace and a read-only connection check. [AEIH-011B · Issue #13](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/13) adds supplier inventory. [AEIH-011C · Issue #14](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/14) adds supplier management. [AEIH-011D · Issue #15](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/15) adds read-only run history. [AEIH-011E](#run-details) and [AEIH-011F](#failed-deliveries) add evidence inspection and checked delivery recovery. [AEIH-011G](#operations-overview) adds the Dashboard. The shell contains no sample business data.

## Native startup

Use Node 24.24.0 and npm 11.21.3, the toolchain available at the repository root during verification. From `frontend/`, use `nvm use` if you manage Node with nvm. Check `node -v` and `npm -v` in this directory. Shells can select a different default here.

```sh
npm ci --ignore-scripts
npm run dev
```

Open [Workspace](http://127.0.0.1:5173/) or [API connection](http://127.0.0.1:5173/connection). Keep this exact loopback address and port. The server exits on a port collision. Use Ctrl+C to stop it.

## What connection checks do

The [client](src/operations.ts) asks for one item with `GET /api/v1/operations/supplier-inventory?page=1&pageSize=1`. Only the outcome and request ID are displayed. The [Vite configuration](vite.config.ts) forwards the [allowed read](devProxy.ts) to the fixed AEIH Functions origin `http://127.0.0.1:7006`. The browser has no selectable destination. It sends no credentials, refuses redirects and bypasses the HTTP cache. The proxy strips cookies and authorisation headers. Vite loads no local env files and exposes no custom environment prefix.

- A stopped host, disabled operations route or dependency failure shows **API unavailable**. Follow the [backend setup](../docs/operations-v1.md#local-startup-and-isolation) to exercise the real access boundary.
- Enabled operations require delegated `Operations.Access`, an actor ID and a matching partner Read role. This local shell has no sign-in flow and cannot grant those permissions. An uncredentialed check returns **Authentication required**. The existing anonymous ingestion opt-in does not authorise operations. Keep anonymous access off on an operations host.
- The [v1 contract](../docs/openapi/operations-v1.json) governs validation. The client checks the page, partner, dates and price tuple. It compares the original JSON price token against exact decimal text before discarding the numeric field. A browser without JSON reviver source support fails closed on priced rows. Only synthetic tests supply successful responses here.
- The [query cache](src/queries.ts) is in memory. Keys include version, access scope, resource, filters, sort and paging. Identical reads are fresh for 30 seconds. **Check again** invalidates the current query. Leaving the route aborts work. A session change must supply a new opaque, non-secret scope to [App](src/App.tsx) to replace the cache. Scope is local cache isolation only. The backend enforces permissions. Automatic retries are off for both reads and mutations.
- Production preview disables the check and has no API proxy. Never add ERP credentials, signing keys, storage settings or raw fixture payloads to the browser. No production authentication or deployment is configured.

## Supplier inventory

Open [Inventory](http://127.0.0.1:5173/inventory) on the local development server. The same access restrictions apply to this read. With a delegated reader, each row shows one supplier, exact SKU and warehouse. The quantity is the last recorded external availability. A dash indicates missing description or price. Prices use the supplied decimal text and currency.

Apply filters or press Enter to combine literal SKU or description search, supplier, warehouse and inclusive quantity bounds. Select a column heading to sort. The server returns one page of up to 100 rows, breaking ties by inventory ID. Filters, sort and page size changes return to page one. Back and Forward restore the previous URL. Use synthetic search terms only because URLs can appear in history and request logs.

**Refresh** invalidates inventory pages for this access scope and requests the current view. A successful ingestion alone says nothing about delivery. Refresh again after the ERP confirms the update. **Retry** repeats a safe read. **Reset** clears filters and restores ascending SKU order with 25 rows per page.

For an authorised walkthrough, stop the development server and use the [backend acceptance prerequisites](../docs/backend-acceptance.md#reproduce) with Chrome and port 5173 free. Run from this directory after the locked install.

```sh
npm run test:live
```

The [runner](tests/inventory_live.py) starts disposable Functions, Azurite and HTTPS mock ERP hosts with SQLite. It uses the existing local signing fixture and synthetic feeds. The [Chrome driver](tests/inventory.live.mjs) receives a short-lived delegated reader over a private process pipe. Its test-only Vite proxy adds that reader on the server for inventory GETs identified by the isolated page's correlation IDs. The browser receives no token. The application, normal development proxy and backend permissions stay unchanged.

To explore the final dataset in the same Chrome tab, run `npm run test:live -- --inspect` instead. Close the tab to end the session and clean up. The test reader expires after 15 minutes. Use only synthetic data. The harness checks known log markers and fails if they appear. A failed startup or assertion also triggers cleanup. A hard kill may leave local processes to inspect.

## Supplier management

Open [Suppliers](http://127.0.0.1:5173/suppliers). The [Operations list](../docs/operations-v1.md#requests-and-reads) returns registered suppliers in the delegated reader's scope. The two supported partners fit in the default page of 25. The list revalidates on entry. The optional URL parameters are `search` (literal supplier code or name, 1–128 trimmed characters) and `partnerCode` (`oem-a` or `oem-b`). Enter submits search, Back restores filters and Reset removes both. Unknown, empty or duplicate parameters fail before fetch. Keep search terms synthetic.

The list reports effective enablement and the last completed ingestion with its separate ERP state. It does not grant write permissions. The server independently checks `Inventory.Sync.{partnerCode}` for [manual sync](../docs/api-contracts.md) and delegated Read plus Settings roles for [local settings](../docs/operations-v1.md#decisions-for-writes). Keep anonymous ingestion off. The development proxy admits only the fixed supplier and inventory reads and the two exact same-origin JSON write routes with validated headers. The browser has no sign-in or destination override.

- **Sync now** posts `{}` once. A pending request locks both actions. **Retry same sync** reuses the original UUID after a lost reply or a retryable result. Observe the displayed delay. A conflicting key blocks resubmission. Investigate with the operator responsible for the run. Never clear state to bypass a conflict.
- An outstanding key, retry deadline and conflict flag live in tab session storage by access scope and partner. Reload in the same tab to resume. A different tab or a cleared session cannot recover that key. Reconcile the original run before starting another. Denied or corrupt storage blocks a new submission.
- After a confirmed result, choose **New sync** and **Confirm new sync** for a distinct request. Match the result's sync ID to the last ingestion before interpreting delivery. Refresh to check for a later receipt. Viewing inventory shows the persisted destination quantity.
- **Disable supplier** or **Enable supplier** sends only `enabled` with the displayed setting's strong version as `If-Match`. The page refetches scoped data. Review a stale value before another change. Disabling blocks new keys. Existing backend replay and recovery remain available. Enabling never initiates a sync.

To test both access levels, use the [native backend prerequisites](../docs/backend-acceptance.md#reproduce), Chrome and free port 5173. From this directory after the locked install, run the command below separately from the inventory walkthrough.

```sh
npm run test:suppliers
```

The [test runner](tests/suppliers_live.py) creates disposable hosts and synthetic reader and manager principals scoped to OEM-A. A [test-only proxy](tests/suppliers.live.mjs) supplies the delegated token for the matching browser request on the server. It binds each grant to a correlation ID, method and path. The browser and production bundle receive no credential. The runner checks durable evidence, replay and restart, then removes its temporary stack.

## Verification

Run in this directory with local Google Chrome installed and ports 5173 and 4173 free. Stop any manually started Vite server first. Playwright owns both servers and runs Chrome headlessly. No backend is needed for these automated tests.

```sh
npm ci --ignore-scripts
npm run typecheck
npm test
npm run build
npm run test:browser
```

To check for accidental build-time configuration exposure, build with synthetic markers and scan the output. This example uses a POSIX shell. A match fails the check.

```sh
VITE_CANARY=SYNTHETIC_PRIVATE_011A Erp__Token=SYNTHETIC_ERP_011A Storage__ConnectionString=SYNTHETIC_STORAGE_011A npm run build
if grep -rEl 'SYNTHETIC_|AccountKey=|UseDevelopmentStorage|127\.0\.0\.1:7006|localhost:7101|blob\.core\.windows\.net|mocki\.io' dist
then
  exit 1
fi
```

## AEIH-011A results

Verified 2026-12-19 on macOS 26 arm64, Node 24.24.0, npm 11.21.3 and headless Google Chrome. The starting revision `a3b5fde` includes approved ADR 002, the operations API and PR #30. The initial dependency resolution picked a shell running Node 22.11.0 and reported engine warnings. The clean installation used the pinned toolchain with install scripts disabled. The initial build warned about a missing Vite config import extension. The corrected clean build passed without warnings.

| AC / TC | Evidence |
| --- | --- |
| 01 | Fresh temporary copy of the staged frontend. Locked install added 100 packages, audited 101 and reported zero known vulnerabilities. Lockfile unchanged. Strict typecheck, production build and marker scan of all three artifacts passed. |
| 02 | [Components](tests/shell.test.tsx) and [Chrome](tests/shell.browser.ts) verified headings, skip link, keyboard navigation, route focus, back, forward, direct entry, unavailable modules and recovery from a missing route. No horizontal overflow at 320 px. |
| 03 | [Client tests](tests/client.test.ts) verified a single scoped GET, exact headers, correlation, null prices and exact text beyond JavaScript numeric precision. Rejected mismatched prices, wrong partners and unknown inputs. |
| 04 | Tests caught a raw numeric conversion exception on invalid price text and an incorrectly classified 400 before correction. Invalid JSON, non-JSON, missing fields, 401, 403 and 5xx now produce controlled failures. Error markup and secrets stayed out of the UI. |
| 05 | A deferred request was aborted on navigation. Its late response could not replace the new empty state. A rejected mutation executed once. |
| 06 | Equivalent reads reused the cache. Partner and scope changes isolated results. Explicit refresh invalidated only the selected read. |
| 07 | [Proxy tests](tests/proxy.test.ts) rejected writes, other destinations and extra query parameters. A failing offline test exposed a paused loopback read. The corrected query runs even without internet. Chrome saw only local requests in development and no API request in preview. |

The first client, shell and proxy test runs failed on the missing implementations. Final totals were 39 Vitest cases and three Playwright cases, all passed with no skips. No lint script is configured. An additional local Chrome check used the [synthetic host fixture](../tests/backend/hosts.py) with Functions on port 7006. The real proxy returned 401, the UI showed “Authentication required”, no supplier fetch or ERP delivery occurred, and the fixture checked three process logs and cleaned up.

`dotnet build AEIH.sln` passed with zero warnings or errors. `dotnet test AEIH.sln` passed 335 application and 95 mock ERP tests with zero failures or skips. No backend, contract or persistence files changed. The standalone storage and full delivery suites were outside this frontend change. No cloud, live supplier, production identity or deployment checks were performed.

To roll back, stop Vite and revert the frontend commit. No backend, schema, credential or storage changes are required.

## AEIH-011B results

Verified 2026-12-20 on macOS 26 arm64 with Node 24.24.0, npm 11.21.3, headless Chrome and .NET 10.0.405. Base `cf50421` includes the 009C ERP, 009I operations contract and 011A shell. Added TanStack React Table and its core at 8.21.3. Existing package versions and OpenAPI documents are unchanged.

| AC / TC | Observed result |
| --- | --- |
| 01 | `npm run test:live` compared Chrome with Operations GET, ERP GET and SQLite. OEM-A BRK-001/MEL started at 30 and persisted at 50 after delivery, ERP restart and reload. No 80 appeared for that identity. |
| 02 | [Component cases](tests/inventory.test.tsx) and the live page retained three BRK-001 rows across two partners and two warehouses, plus 00AB and 00ab. Each inventory ID identified its own row. |
| 03 | [Query tests](tests/inventoryParams.test.ts) checked bounds, literals, combined filters and cache keys. Chrome submitted `100%_ &` with oem-a and PER. URL and GET matched, one result on page one. Back restored five rows. Reset cleared an unsent edit. |
| 04 | Live Chrome paged five items at size two, changed size and sorted by keyboard. Ascending quantities were 2, 2, 10, 30, 45. Component cases preserved server tie order, navigated all four paging controls, recovered beyond the end and rejected unknown sorts before fetch. |
| 05 | Components rendered the 28-place fractional value, maximum decimal and zero exactly with AUD. Missing price and description used a dash. Zero availability stayed visible. Chrome showed 129.99 AUD after delivery. |
| 06 | Deferred reads, loading, empty, 401, 403, 500, malformed payload and retry passed. Obsolete reads were aborted. Denied rows stayed hidden during retry. [Chrome](tests/shell.browser.ts) exercised keyboard navigation and focus. The live test checked 320 px width and an anonymous 401. |
| 07 | During injected ERP outage the sync succeeded with an uncertain delivery and no receipt. Refresh retained 30. Recovery after Functions restart confirmed the same delivery with one update and one insert. SQLite provenance matched the sync and delivery IDs. Refresh showed 50. Five process logs passed marker checks and cleanup completed. |

The first query tests lacked an implementation and all 15 initial component cases failed before the route existed. Added failing regressions for reset, stale rows during retry and lost keyboard focus before fixing each. Development runs also exposed test typing issues, a Chrome selector mismatch and an incorrect SQLite row-list expectation. The corrected live run passed. The optional interactive session was outside the headless checks.

A fresh copy of the staged frontend passed `npm ci --ignore-scripts --no-fund` with 102 packages installed, 103 audited, zero reported vulnerabilities and unchanged lockfile. `npm run typecheck`, all 77 cases in `npm test`, `npm run build`, the marker scan of three artifacts and all four cases in `npm run test:browser` passed. The initial keyboard run warned about conflicting terminal colour variables. The clean run unset both and emitted no warnings. No lint script is configured.

From the repository root, `dotnet build AEIH.sln` passed with zero warnings and errors. `dotnet test AEIH.sln` passed 335 application and 95 ERP tests. The [standalone Azurite suite](../docs/testing-strategy.md#azurite-verification) passed 55. `python3 -B tests/backend/test_contracts.py` passed three tests. Both [backend acceptance runs](../docs/backend-acceptance.md#reproduce) passed through cleanup. No failures or skips in the final runs.

To roll back, stop the local servers, revert the ticket commit, reinstall from the restored lockfile and check the workspace and connection route. No migrations, stored credentials or backend changes are involved. No production sign-in, external suppliers or Azure services were exercised.

## AEIH-011C results

2026-12-21, macOS arm64, Node 24.24.0, npm 11.21.3, Chrome, .NET SDK 10.0.405, Python 3.13.6 and isolated local providers. The 011C branch resumed the original failing tests on `f772f3c` and fast-forwarded to `38d4518` for the merged 014 backlog document. Both revisions include 009I, 011A and 011B.

| AC / TC | Verified outcome |
| --- | --- |
| 01 | The [supplier list](src/supplierApi.ts) returned just OEM-A to its scoped reader. The [component tests](tests/suppliers.test.tsx) showed partial ingestion and unknown ERP confirmation separately. A missing last outcome showed no completed ingestion. |
| 02 | The [client tests](tests/supplierApi.test.ts) checked the v1 partner path, POST, empty JSON object, UUID key, correlation, omitted credentials and redirect rejection. Chrome submitted real requests and displayed the echoed sync and correlation IDs. |
| 03 | The [live journey](tests/suppliers.live.mjs) double-clicked, dropped the first committed response and reloaded. The retry returned the identical key and summary. A confirmed new action had another key and sync ID. Three browser POSTs produced two OEM-A fetches, no OEM-B fetch and two SQLite receipts. The [runner](tests/suppliers_live.py) verified manifest key hashes, raw and canonical evidence, frozen bodies and receipts. |
| 04 | Partial success linked to partner inventory. Tests covered 401, 403, 404, active and conflicting 409, 429, uncertain 503, terminal 504 and invalid success. No automatic repeat. [Action tests](tests/syncAction.test.ts) kept the key across reloads, isolated scopes, blocked conflicting keys and enforced Retry-After until the deadline. |
| 05 | The manager disabled OEM-A with the current ETag. The fresh GET, reload and Functions restart agreed. A new key returned 404 and original-key replay still succeeded. Component cases covered locked, stale, invalid and unavailable settings. A mismatched acknowledgement never produced a saved state. |
| 06 | The read-only browser received 403 for both actions. Direct out-of-scope list and sync returned 403 and the inaccessible setting returned 404. Invalid, cross-partner and disabled rows could not submit new syncs. Four host logs passed the fixture's sensitive marker scan. |
| 07 | Keyboard entry, search, focus, empty results, Back and a 320 px viewport passed in Chrome. Tests rejected unsupported, blank and repeated parameters, covered loading and errors and verified local access was disabled in preview. |

In the passing supplier journey, the lost response and its replay shared sync ID `f7484078-f395-493c-be2d-69531a79d226` and correlation ID `509ec004-d715-4254-bf92-5b9cef4e4ab0`. The new sync was `efe7baea-00f2-4042-a836-e2adc6ece73e`. Both accepted two records. The first receipt inserted two and the second reported two unchanged. Each manifest held one ingestion attempt.

The first API and action tests lacked implementations. All 18 initial supplier component cases failed against the missing page. Follow-up tests caught a missing inventory link and a misleading retry label after denial. Development runs also exposed a widened fixture type and a synchronous fetch stub. Corrected these before final verification.

The first solution test run recorded two attempts instead of one in the existing permanent-404 OEM test. Under heavy host load, disposable builds exceeded 120 seconds and local HTTP calls timed out. The unchanged checks passed on rerun. `dotnet build AEIH.sln` produced zero warnings and errors, `dotnet test AEIH.sln` passed 335 application and 95 mock ERP cases, the [separate Azurite run](../docs/testing-strategy.md#azurite-verification) passed 55 and `python3 -B tests/backend/test_contracts.py` passed three. Two complete runs of `python3 -B tests/backend/acceptance.py` passed through cleanup. No timeouts or test assertions were relaxed.

A temporary copy of the staged frontend passed `npm ci --ignore-scripts --no-fund` with 103 packages audited, zero reported vulnerabilities and an unchanged lockfile. `npm run typecheck`, all 117 cases in `npm test -- --maxWorkers=1`, `npm run build`, the three-file marker scan and four `npm run test:browser` cases passed. Vitest reported jsdom setup overhead. No lint script is configured. Both `npm run test:suppliers` and the existing `npm run test:live` journey passed separately against disposable providers. Final checks had no failures or skips.

To roll back, stop Vite, reconcile any uncertain sync with the existing run evidence, revert the 011C commit and verify the workspace and inventory routes. Existing settings, runs and receipts remain durable. No backend changes, migration, production credentials or Azure deployment are involved.

## Run history

Open [Run history](http://127.0.0.1:5173/runs) after native startup. The same delegated Read role and local-only restrictions apply. For authorised synthetic results, stop Vite and run `npm run test:suppliers` from this directory with the [integration prerequisites](../docs/testing-strategy.md#integration-and-end-to-end-automation). Only that isolated runner supplies a delegated reader to the proxy.

Filter by partner, acceptance time, ingestion and ERP delivery. Use ISO UTC seconds with up to seven fractional digits and a trailing Z. For one UTC day, enter midnight at the start and midnight of the following day. The start is inclusive and the end exclusive. Invalid URLs block the read until reset. Use synthetic identifiers since links appear in browser history.

The [operations API](../docs/operations-v1.md#requests-and-reads) returns scoped totals and sorts by acceptance time, newest first by default. Ties use ascending partner and sync ID in either direction. Use First if a page falls outside the current results. Refresh invalidates cached history pages for this session and reads the current URL once. Concurrent writes may shift page boundaries.

An absent delivery record has its own state. Only `delivered` confirms ERP delivery. Select a Sync ID to open `/runs/{syncId}?partnerCode=…`. The details page reads the matching run. Back to run history restores the list filters.

![Synthetic filtered run with partial ingestion and uncertain ERP confirmation](../docs/operations/run-history.png)

## AEIH-011D results

| Case | Reproduction and expected evidence |
| --- | --- |
| TC-01 | [Component tests](tests/runs.test.tsx) show mixed outcomes, missing counts and separate ingestion and delivery columns. |
| TC-02 | Component tests check invalid ranges and seven-digit boundaries. [Chrome](tests/runs.browser.ts) combines filters and restores the URL on Back, Forward and reload. |
| TC-03 | Chrome pages through tied timestamps in server order and switches direction. Components exercise the maximum page and beyond-end totals. |
| TC-04 | Chrome activates a Sync ID by keyboard and returns to page two. Invalid identity links trigger no reads. |
| TC-05 | Components check loading, cancellation, cache replacement, malformed responses and safe errors. [Live Chrome](tests/suppliers.live.mjs) checks empty results and denied partner access. |
| TC-06 | The [provider fixture](tests/suppliers_live.py) drops the first ERP acknowledgement. A separate GET-only tab compares counts and states with API responses during refresh while the supplier tab creates two runs. |

Rollback by reverting the frontend and test changes and rebuilding. Verify Inventory and Suppliers still open. No migration, backend configuration, delivery or storage changes are required.

Verification on macOS arm64 with .NET 10.0.405, Python 3.13.6, Node 24.24.0 and npm 11.21.3. The first 18 history tests failed before implementation. The first combined run caught a test matching a select option before refresh. Scoping the assertion to the table fixed it. After extracting shared request and schema logic and expanding scope checks, `python3 -B scripts/fast_ci.py` passed 12 Python checks, solution build (zero warnings or errors), 430 .NET tests (73.8% collector line coverage), locked npm install (zero reported vulnerabilities), typecheck, 138 Vitest tests and production build. No failures or skips in that run.

The first integration run exposed a browser test reading the previous request before filter navigation settled. After waiting for the matching responses, `npm run test:browser -- --repeat-each=3` passed 15/15. Standalone Chrome warned that FORCE_COLOR overrides NO_COLOR. The synthetic build marker scan above found no matches. The final `python3 -B scripts/integration_ci.py` passed in 239.2 seconds with 55 Azurite tests, two backend acceptance runs, 5/5 Playwright tests without skips or flakes, both live Chrome journeys and resource cleanup. The reader saw totals 0 → 1 → 2, the same sync transition from confirmation_unknown to delivered, and 403 for OEM-B. Only the two intended supplier syncs fetched OEM-A, with two persisted ERP receipts and no OEM-B fetches. Hosted verification remains separate.

## Run details

In the local [Run history](http://127.0.0.1:5173/runs), select a sync ID. A direct link takes the form `/runs/{syncId}?partnerCode=oem-a`. The page reads the run summary with delegated Read permission. Use Refresh details to reread the run and its verified receipt summary. Refresh closes open evidence previews. Follow Back to run history to restore the originating filters.

Inspect raw, canonical, rejections or receipt independently with the matching partner Inspect permission. Open two panels for comparison. Raw previews retain backend redaction and truncation indicators. Canonical and rejection panels page through 25 records at a time. The viewer limits displayed text to 65,536 characters per panel. Receipt counters distinguish inserts and updates from unchanged or stale rows.

From the repository root, run `cd frontend && npm ci --ignore-scripts && npm run dev`. For an authorised local demonstration, stop Vite and run `npm run test:suppliers` from frontend. The runner starts disposable providers, creates synthetic runs and checks both reader and inspector views in Chrome.

[Issue #16](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/16) · [Synthetic screenshot](../docs/operations/run-details.png) · [Component and contract cases](tests/details.test.tsx) · [Browser navigation](tests/details.browser.ts) · [Live provider journey](tests/suppliers.live.mjs)

Rollback by reverting the frontend revision and rebuilding. The existing run records and protected operations API require no migration.

The first 11 component cases failed against the placeholder. Fast CI on macOS arm64 (.NET 10.0.405, Node 24.24.0, npm 11.21.3) passed 12 Python checks, 430 .NET tests, 151 Vitest tests, typecheck and the production build. Solution build reported zero warnings and errors. Live verification uses distinct delegated Read and Inspect permissions. Refresh waits for the selected run's response, closes previews and restores the originating URL on return. Standalone Chrome emitted a FORCE_COLOR/NO_COLOR warning.

The [post-merge main run](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/actions/runs/52429753080) failed at backend-1. The child log was temporary and the run retained no artifacts. The merge and its tested second parent have the same Git tree. An independent local execution of the exact backend acceptance command on the merge passed TC-01 through TC-10. The original failure's cause remains undetermined.

The live receipt assertion initially used a run snapshot taken before delivery assignment. It now compares the receipt with the confirmed row for the same sync ID. A component assertion matching both ingestion status and code now checks each labelled field. The production marker scan found no matches.

From the repository root, `python3 -B scripts/fast_ci.py` runs the build, typecheck and component checks above. The final `python3 -B scripts/integration_ci.py` passed in 181.1 seconds with 55 Azurite tests, two backend acceptance runs, seven Playwright cases, both live Chrome journeys and cleanup. No final failures or skips. From frontend, reproduce TC01–06 with `npm test -- tests/details.test.tsx`, TC02/04/05/07 with `npm run test:browser -- details.browser.ts` after building, and the real reader denial, authorised inspection and refresh with `npm run test:suppliers`.

## Failed deliveries

[AEIH-011F · Issue #17](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/17) uses the existing [Operations v1 boundary](../docs/operations-v1.md#api-boundary). From the repository root run `cd frontend && npm ci --ignore-scripts && npm run dev`. Visit [Failed deliveries](http://127.0.0.1:5173/deliveries). The ordinary development server supplies no delegated credentials. Use the disposable test below to exercise authorised requests. Keep production preview disconnected.

1. Filter permitted runs by delivery state and optionally by partner. Select the original delivery ID. The sync link opens Run details. Times are UTC. Refresh delivery after the next eligible time.
2. Review attempts, automatic cycles, quarantine and failure code. **Retry** requests one cycle after a known transient refusal. **Reconcile** checks for an existing receipt first when ERP may already have committed. Confirm with the keyboard or cancel with Escape.
3. The client checks the visible prerequisites. The API exposes no permission or final eligibility flag. The server checks matching Read and Recover roles, enrollment, lease, circuit, attempt and due time. Denial, corruption and conflicts cannot be overridden. Never start a new sync as a recovery action.
4. A grant acknowledges the checked cycle. The panel keeps the original delivery selected even if it leaves the filtered results. Only a verified receipt confirms delivery. Stale and unchanged rows did not update stock. Follow Inventory to check persisted quantities.
5. After a timeout review the refreshed record. The browser never retries the mutation automatically. In the same tab and access scope, an unresolved action retains its UUID and cumulative attempt in session storage. Repeating it requires confirmation. A new attempt requires a fresh intent. Storage failure blocks submission. Across tabs the backend lease and durable attempt checks arbitrate concurrent requests.

[Uncertain delivery](../docs/operations/failed-deliveries.png) · [Confirmed all-stale receipt](../docs/operations/recovery-receipt.png)

Stop Vite before browser tests. Run from frontend with the [local provider prerequisites](../docs/testing-strategy.md#integration-and-end-to-end-automation).

| Cases | Command | Evidence |
| --- | --- | --- |
| TC01–07 | `npm test -- tests/recovery.test.tsx` | State matrix, request identity, duplicate blocking, deferred navigation, grant and receipt checks, scoped invalidation, denial and response loss |
| TC03/04/06/07 | `npm run build && npm run test:browser -- recovery.browser.ts` | Native dialog, focus, Escape, keyboard confirmation, retained selection, all-stale counters, narrow layout and screenshots |
| TC02/03/05/06/07 | `npm run test:live` | [Chrome](tests/recovery.live.mjs) and [provider assertions](tests/inventory_live.py) exercise revoked Recover permission, a stale request, lost acknowledgement and HTTP 429. Compare original IDs, frozen hash, audit grant, ERP calls, OEM fetch count, SQLite receipt and stock with the browser. The optional inventory-only `--inspect` mode skips recovery. |

Rollback by reverting the frontend and test changes and rebuilding. Check history, detail and inventory reads. Keep existing receipts, grants and frozen payloads. No API or database migration is needed.

Local verification on macOS arm64 with Python 3.13.6, .NET 10.0.405, Node 24.24.0 and npm 11.21.3 started with 28 failing focused cases. Additional tests caught an unrelated correlation echo, changed payload hash, corrupt evidence controls and mobile overflow. After fixes, `python3 -B scripts/fast_ci.py` passed 12 Python checks, the solution build with zero warnings or errors, 430 .NET tests, locked install, typecheck, 183 frontend tests and production build. The marker scan was clean. Standalone Chrome warned that FORCE_COLOR overrides NO_COLOR.

`python3 -B scripts/integration_ci.py` passed in 449.2 seconds with 55 Azurite cases, two backend runs, eight Playwright cases and both live suites including cleanup. No final failures or skips. Recovery after the lost acknowledgement used one ERP GET. The known refusal used one POST. Each retained the original delivery ID and hash, made no extra OEM fetch and left one receipt per delivery. Chrome and SQLite agreed on quantities 51 and 52.

## Operations overview

[AEIH-011G · Issue #18](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/18) adds [Dashboard](http://127.0.0.1:5173/dashboard) to the workspace. From the repository root run `cd frontend && npm ci --ignore-scripts && npm run dev`. Ordinary development supplies no delegated identity. Use the disposable browser test below for authorised local data.

The dashboard requests [Operations v1 overview](../docs/operations-v1.md#api-boundary) for all permitted partners or the selected partner. The backend applies Read permissions before aggregation. The counts cover the whole scope. Each bar shows one distribution of that same run total. Select a count to open filtered history or a recent sync ID to inspect its evidence. Recent work includes up to ten runs.

API read time, last successful source observation and last verified ERP receipt are separate UTC timestamps. Hover over a timestamp for the original precision. An observation cannot establish current source freshness. A successful ingestion can still have an unknown ERP outcome. Zero means a reported count of zero. A missing required metric fails validation and a null timestamp shows Unavailable.

The cache separates access scopes and partner filters. Results stay fresh for 15 seconds. Refresh repeats the scoped read. Sync and recovery invalidate affected queries. While loading or after an error the page hides prior totals. Retry is an explicit read. No client-side credential or dashboard write is required.

Stop Vite before running browser tests. From frontend with the [local provider prerequisites](../docs/testing-strategy.md#integration-and-end-to-end-automation):

| Cases | Command | Evidence |
| --- | --- | --- |
| TC01–06 | `npm test -- tests/overview.test.tsx` | Complete metric maps, exact UTC values, empty and invalid responses, permission changes, cancellation and supplier sync invalidation |
| TC01–06 | `npm run build && npm run test:browser -- overview.browser.ts` | [Mixed synthetic fixture](../docs/operations/dashboard.png), keyboard navigation, query filters, scope denial and mobile width |
| TC01/03/05/06 | `npm run test:live` | [Real synthetic backend](../docs/operations/dashboard-live.png), scoped totals and timestamps, direct refresh, recovery invalidation and forbidden OEM-B access |

The [Chrome fixture](tests/overviewFixture.ts) deliberately has more runs than the recent list. The [live driver](tests/recovery.live.mjs) checks each displayed count against the real Functions response. Outside CI it writes the latest desktop view to `test-results/overview-live.png`. Revert the frontend and test revision and rebuild to roll back. Verify the existing history, inventory and recovery pages. There are no migrations or backend changes.

Local verification on macOS arm64 with .NET 10.0.405, Python 3.13.6, Node 24.24.0 and npm 11.21.3 started with 16 failing overview cases. The first browser run exposed a wrapped desktop header and an ambiguous Pending selector. Typecheck caught a layout assertion using an HTML-only property. The corrected assertion uses the element bounding rectangle. Standalone Chrome warned that FORCE_COLOR overrides NO_COLOR.

From the repository root, `python3 -B scripts/fast_ci.py` passed 12 Python checks, solution build with zero warnings or errors, 430 .NET tests, locked npm install, typecheck, 201 frontend tests including 18 overview cases and production build. The marker scan was clean. `python3 -B scripts/integration_ci.py` passed in 279.1 seconds with 55 Azurite cases, two backend acceptance runs, nine Playwright cases, both live Chrome suites and cleanup. No final failures or skips. The live dashboard showed two runs during reconciliation and three during retry. Each recovery added one confirmed delivery without changing ingestion totals.

## Full-stack acceptance

With the [native integration prerequisites](../docs/testing-strategy.md) installed, stop Vite and run
`npm run test:acceptance` in this directory after `npm ci --ignore-scripts`. The test starts its own
local services, Chrome and synthetic delegated session. It checks both supplier syncs, evidence,
inventory and a disposable SQLite restore. Wait for `AEIH-012 full-stack acceptance and cleanup PASS`.
Run the [complete gate](../docs/full-stack-acceptance.md) for outage recovery and permission checks.
