# AEIH-012 full-stack acceptance

[Issue #20](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/20) covers the native synthetic MVP.
The test revision is `d4554342f88a7a6181afaa4d405cf2194140417e`. The issue records the final documentation revision and hosted checks.

## Starting point

Main `7f0e81f452c30f7b01dd2d2844dacf5f18014757` passed [both CI jobs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/actions/runs/52509805277).
Verified merged ancestry for [backend acceptance](backend-acceptance.md) and Operations (#28, #29),
then [frontend evidence](../frontend/README.md) for 011A–G (#31, #32, #35, #45, #46, #47, #48).
The owner accepted and merged [PR #49](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/49) at `f999339b720cdf83f6a5501f4c6d96dcee503472`. [Main CI](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/actions/runs/52641494801) passed fast and integration checks. See the [handover](project-handover.md) for the pause checkpoint.

## Reproduce

Use the [native toolchain](testing-strategy.md#integration-and-end-to-end-automation) from a full checkout.
The run used macOS 26 arm64, .NET SDK 10.0.405, Functions Core Tools 4.17.0, Azurite 3.38.0,
Python 3.13.6, Node 24.24.0, npm 11.21.3 and Playwright with Chrome.
Free ports 10000, 4173 and 5173 first. Run serially with Python assertions enabled.

```sh
git diff --check
git diff --exit-code da9c7834aa3e8bcc16a5c4445acef459f9cc1d6f HEAD -- docs/openapi/aeih-v1.json docs/openapi/mock-erp-v1.json
python3 -B tests/backend/test_contracts.py
python3 -B -m unittest discover -s tests/rehearsal
python3 -B scripts/fast_ci.py
python3 -B tests/ci/test_integration_ci.py
(cd frontend && npm run test:acceptance)
python3 -B scripts/integration_ci.py
```

Fast CI runs the solution build and tests with coverage, then `npm ci --ignore-scripts`,
`npm run typecheck`, `npm test` and `npm run build` in frontend.
Repeat the [production bundle marker scan](../frontend/README.md) after building with the documented synthetic variables.
Integration owns Azurite for `dotnet test tests/AEIH.Azurite.Tests`, executes
`python3 -B tests/backend/acceptance.py` twice and rebuilds the browser client.
Its four frontend commands are `npm run test:browser` with JSON reporting,
`npm run test:live`, `npm run test:suppliers` and `npm run test:acceptance`.
The last requires `AEIH-012 full-stack acceptance and cleanup PASS`.
The runner requires each suite to complete and releases its ports before reporting success.

## Acceptance evidence

The [browser driver](../frontend/tests/acceptance.live.mjs) and [provider checks](../frontend/tests/acceptance_live.py)
reuse the [native harness](../tests/backend/acceptance.py). The browser sends real requests.
A test-only loopback proxy attaches short-lived delegated credentials by request ID, method and path.
The Python verifier reads blobs, ERP HTTP and SQLite independently of React.

| AC / TC | Result | Observed evidence |
| --- | --- | --- |
| 01 | Pass | Fresh Functions and ERP health returned ok. Private Blob operations succeeded. Chrome loaded an empty scoped overview and both authorised supplier cards before the first fetch. |
| 02 | Pass | Seeded 30 through ERP HTTP. Browser syncs traced raw bytes, canonical counts, frozen hash, sync, correlation and delivery IDs through the receipt. A had BRK-001/MEL 50 and FLT-002/SYD 120. B had BRK-001/BNE 35 and FLT-002/MEL 80. Three receipts include the seed. ERP restart, Operations refresh and Chrome agreed with SQL. |
| 03 | Pass | Two double clicks produced two POSTs and one fetch per OEM. Same-key sync replay reused the result. Four concurrent frozen replays returned the original receipt. Changed bytes and a replacement ID each gave 409 with identical SQL snapshots. The supplier suite also lost the browser reply and retried the same sync. |
| 04 | Pass | History and detail agreed on received/accepted/filtered/rejected counts of 3/1/1/1, 0/0/0/0 and 1/0/0/1. Only the mixed run posted one accepted row, unchanged. Empty had no body, attempts or receipt. Invalid failed without delivery. Inspect showed raw, canonical and rejection evidence where applicable. |
| 05 | Pass | [Live recovery](../frontend/tests/inventory_live.py) kept stock at 30 until confirmation, then 50 after restart. After three automatic cycles the operator used the current attempt. Lost acknowledgement required one lookup and 429 required one POST. Each retained its ID and frozen hash, one grant, one receipt and no OEM refetch. SQL and UI showed 51 then 52. |
| 06 | Pass | Later unchanged observation advanced provenance. Earlier stock was stale. Equal-time conflict rolled back the whole batch including a new SKU. Zero persisted with Front Brake Pad and exact 129.99 AUD in the browser. |
| 07 | Pass | Anonymous, wrong scope and missing Inspect or Recover rights were refused. Browser actions exposed safe errors. The malformed source was redacted before display. The [hostile preview test](../frontend/tests/details.browser.ts) separately challenges React with untrusted text. Log and bundle marker checks passed. |
| 08 | Pass | Keyboard navigation, filtered history across two pages, detail links, refresh and recovery worked. Five runs reconciled to three delivered, one no_items and one not_applicable. The recovery suite checked scoped counters and UTC stamps against the API. A 503 inventory fault showed an alert without a stock table. |
| 09 | Pass | Both pinned v1 documents were unchanged. All eight deliberate operation, input, schema and security breaks were caught. Operations retained its independent schema pin. Fresh EF migration, restarts, rollback and restore passed as below. |
| 10 | Pass | See regression and readiness below. |

### Sample trace

The standalone run recorded OEM-A sync `223526b0-b9ca-4198-9837-65a748ea3026` and delivery
`b6173bca-0577-4124-8ab3-5b6c8ad97566`. The frozen body and SQL receipt shared SHA-256
`43d4ea37d1486efaa29ae0f58454d8a80949a95010fcdcd8caeaedfb70e8c494`.
The receipt counted two received, one inserted and one updated. OEM-B delivery
`42e7e797-a88d-4b75-8373-3fe324522927` inserted both rows. Each took one attempt.
Six host logs passed the marker check. IDs and observation-dependent hashes change on each run.
The verifier removes the private host logs and fixtures after checking them.

## Database recovery

The sole applied migration was `20261217100716_InitialMockErp`. Checked the supplier FK, inventory uniqueness
by partner/SKU/warehouse and receipt uniqueness by partner/sync. Integrity returned ok with zero FK violations.
The test took a SQLite online backup after four receipts, applied ordering fixtures to reach seven,
stopped ERP, restored into a fresh path and restarted against it. All inventory and receipt columns matched
the checkpoint. Replaying the original OEM-B delivery left them unchanged. Chrome showed 50 again.

For rollback, stop the disposable hosts, preserve the source and use a verified backup in a new database.
Check migration history, integrity, keys, receipts and API reads before resuming. Discard the isolated namespace
after the test. No schema downgrade was needed. Restoring a single database cannot reverse external effects.
A real recovery would require reconciling any later deliveries with storage and the ERP before enabling writes.

## Regression and readiness

Totals below count one complete pass. Reruns and nested suites are listed separately to avoid double counting.

| Gate | Outcome |
| --- | --- |
| Fast CI | 12 Python tests including three contract cases. Solution built with zero warnings and errors. 335 application and 95 Mock ERP tests passed, zero failed or skipped, 73.8% collector line coverage. |
| Frontend | Typecheck, 201 tests in 12 files and production build passed. npm reported zero vulnerabilities. No marker hits across HTML, JS and CSS. |
| Integration | Six failure controls passed. The complete 308.0 s rerun passed 55 Azurite tests, both backend runs, nine Playwright cases and three live Chrome suites with cleanup. No failures, skips or flaky Playwright results in that run. |
| Rehearsal | 14 runner tests passed. Clean baseline and candidate passed fast and integration gates. Candidate integration took 290.5 s. Local rehearsal exited 0 after 711.53 s. |
| History | `git tag --list`, `git ls-remote --tags origin` and GitHub release history were empty. Added an [Unreleased changelog](../CHANGELOG.md). No version was assigned. |

During development the browser smoke first used the launch route. The dashboard route then exposed an expected
403 with only OEM-A sync permission. The positive fixture now grants both sync roles. Two ambiguous selectors
were scoped to the rejection panel and labelled detail fields. The previous rehearsal gate accepted incomplete
three-suite evidence for a new candidate. Its regression test now requires four suites while preserving the older baseline.

The first full integration attempt stopped at the new acceptance stage after 274.5 s.
Cleanup removed its child log. The same invocation passed in isolation under the CI environment.
A failing diagnostic test drove allowlisted source locations without private values in subsequent failures.
No retry was added to CI. The original cause is unconfirmed and remains a repeatability risk.

### Private rehearsal

In a clean full clone at the test revision run the [local rehearsal](deployment.md#local-release-rehearsal).
The store is a private directory outside the source checkout. The deploy action here starts only disposable local processes.

```sh
store=$(mktemp -d)
python3 -B scripts/release_ci.py --store "$store"
python3 -B scripts/release_ci.py verify --store "$store"
python3 -B tests/rehearsal/interrupt.py "$store"
python3 -B scripts/release_ci.py deploy --store "$store"
```

The known-good baseline was `4689ff8bee750a37302e805a98062a146db018c3` (#43).
The candidate manifest digest was `3611abdb20cabd6153806d0b67a70abb765454a6d54f2de90ba0c7c27cdfec5d`.
A damaged copy was rejected. Injected HTTP 404 controls produced the expected candidate rollback
and rollback-failure outcomes (2 and 3). Both cleaned up. Verification exited 0.
Intentional interruption exited 143, released ports and preserved the unrelated sentinel.
The final local smoke passed for both revisions and exited 0.

## Recommendation at submission

The submission recommended independent review and owner acceptance of the native synthetic MVP.
The [push](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/actions/runs/52520372892) and [PR](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/actions/runs/52520406383) checks passed for the submitted revision. This evidence covers local delegated test identities, Chrome, Azurite, deterministic OEMs and Mock ERP.
It does not establish live identity integration, cloud security, capacity, multi-browser coverage or production recovery.
Marker scans cover known patterns only. Investigate any recurrence of the isolated failure before acceptance.
To reverse this ticket, revert the test, runner and documentation changes together and rerun baseline CI.
No runtime or persistent data migration is introduced. Release, tagging and cloud deployment remain separate decisions.
