# AEIH operations shell

[AEIH-011A · Issue #12](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/12) provides the workspace and a read-only connection check. Inventory, supplier management, history and delivery pages are unavailable. The shell contains no sample business data.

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
- The [query cache](src/queries.ts) is in memory. Keys include version, access scope, resource, partner and paging. Identical reads are fresh for 30 seconds. **Check again** invalidates the current query. Leaving the route aborts work. A session change must supply a new opaque, non-secret scope to [App](src/App.tsx) to replace the cache. Scope is local cache isolation only. The backend enforces permissions. Automatic retries are off for both reads and mutations.
- Production preview disables the check and has no API proxy. Never add ERP credentials, signing keys, storage settings or raw fixture payloads to the browser. No production authentication or deployment is configured.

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
