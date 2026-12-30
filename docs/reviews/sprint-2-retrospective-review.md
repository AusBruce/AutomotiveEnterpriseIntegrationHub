# Sprint 2 retrospective review

**Local MVP accepted — Development temporarily paused.**

These reviews took place **after the owner merged the implementations**. The review date was 30 December 2026 in Melbourne. The comparison baseline was [main at 0d1a04f](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/commit/0d1a04f86cb48440f1f1f3a233dffb33ff5e8866) following PR #50. The owner accepted the local MVP and authorised closure subject to the [Definition of Done](../definition-of-done.md). This record neither backdates review nor grants PR approval.

## Method and evidence

Six fresh Codex reviewer sessions worked under read-only instructions, independently of the implementation session. Each reviewed its listed issues serially, including the original criteria, the first-parent merge diff, submitted code, relevant tests and subsequent main changes. The coordinating session collected GitHub evidence and edited these summaries. Each submitted head was the second parent of the owner merge and had an identical Git tree. The linked files below resolve at that head. Line references use that revision unless marked otherwise.

The evidence paragraphs describe recorded ticket runs. The reviewers did not re-execute historical revisions. [Main CI](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/actions/runs/52647243718) passed fast CI and integration. Earlier work predating the hosted workflow uses local evidence. Only hosted execution and remote evidence for 007A–C moved to [#42](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/42). The historical startup failures for #36 and #37 remain visible below. Success on later runs does not replace those dedicated recovery exercises.

## Completion checks

The coordinator verified each issue-to-PR mapping, owner merge and main ancestry. Each eligible PR has a completed author checklist and supporting tests. The independent reviewers reported no blocking engineering defects. The decision register distinguishes the code verdict from administrative completion.

On 30 December the coordinator ran these checks on the unchanged implementation at the comparison baseline. These results supplement the historical evidence.

| Command | Result |
| --- | --- |
| `python3 -B scripts/fast_ci.py` | 12 Python, 430 .NET and 201 frontend tests passed. Build had zero warnings and errors. Solution collector line coverage was 73.8%. |
| `python3 -B -m unittest discover -s tests/rehearsal` | 14 tests passed. The packaged rollback exercise remains the [recorded acceptance run](../full-stack-acceptance.md#private-rehearsal). |
| `python3 -B tests/ci/test_integration_ci.py` | Six runner controls passed. |
| `python3 -B scripts/integration_ci.py` | 55 Azurite cases, two native backend passes, nine Playwright cases and three live Chrome suites passed with cleanup in 327.5 seconds. |

## Decision register

| Issue | PR | Reviewer session | Technical verdict | Closeout |
| --- | --- | --- | --- | --- |
| [#5 AEIH-009D](#issue-5) | [#22](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/22) | delivery | PASS WITH NON-BLOCKING OBSERVATIONS | Done |
| [#6 AEIH-009E](#issue-6) | [#23](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/23) | delivery | PASS | Done |
| [#7 AEIH-009F](#issue-7) | [#25](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/25) | delivery | PASS WITH NON-BLOCKING OBSERVATIONS | Done |
| [#9 AEIH-009H](#issue-9) | [#28](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/28) | services | PASS WITH NON-BLOCKING OBSERVATIONS | Done |
| [#10 AEIH-009I](#issue-10) | [#29](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/29) | services | PASS WITH NON-BLOCKING OBSERVATIONS | Done |
| [#11 AEIH-010](#issue-11) | [#30](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/30) | services | PASS | Done |
| [#12 AEIH-011A](#issue-12) | [#31](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/31) | workspace | PASS | Done |
| [#13 AEIH-011B](#issue-13) | [#32](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/32) | workspace | PASS | Done |
| [#14 AEIH-011C](#issue-14) | [#35](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/35) | workspace | PASS WITH NON-BLOCKING OBSERVATIONS | Done |
| [#15 AEIH-011D](#issue-15) | [#45](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/45) | workspace | PASS WITH NON-BLOCKING OBSERVATIONS | Held |
| [#16 AEIH-011E](#issue-16) | [#46](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/46) | operations | PASS WITH NON-BLOCKING OBSERVATIONS | Done |
| [#17 AEIH-011F](#issue-17) | [#47](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/47) | operations | PASS WITH NON-BLOCKING OBSERVATIONS | Done |
| [#18 AEIH-011G](#issue-18) | [#48](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/48) | operations | PASS WITH NON-BLOCKING OBSERVATIONS | Done |
| [#20 AEIH-012](#issue-20) | [#49](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/49) | acceptance | PASS WITH NON-BLOCKING OBSERVATIONS | Done |
| [#36 AEIH-007A](#issue-36) | [#41](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/41) | automation | PASS WITH NON-BLOCKING OBSERVATIONS | Done |
| [#37 AEIH-007B](#issue-37) | [#43](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/43) | automation | PASS WITH NON-BLOCKING OBSERVATIONS | Done |
| [#38 AEIH-007C](#issue-38) | [#44](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/44) | automation | PASS WITH NON-BLOCKING OBSERVATIONS | Done |

## Issue 5

**[AEIH-009D — Verified snapshot reader](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/5)** · [PR #22](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/22) · [merge 6ecca5d](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/commit/6ecca5de2b017e35436272a0a07f2a9dc766467c)

Reviewed [`8b3a031a37b98af1c7d5106f01c301e61f5819f3`](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/commit/8b3a031a37b98af1c7d5106f01c301e61f5819f3) · 30 December 2026 · Codex `delivery`

**PASS WITH NON-BLOCKING OBSERVATIONS**

**Reviewed files** — [IVerifiedSnapshotReader.cs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/8b3a031a37b98af1c7d5106f01c301e61f5819f3/src/AEIH.Core/Integration/IVerifiedSnapshotReader.cs) · [InventorySyncService.cs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/8b3a031a37b98af1c7d5106f01c301e61f5819f3/src/AEIH.Core/Integration/InventorySyncService.cs) · [InventoryBlobRegistration.cs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/8b3a031a37b98af1c7d5106f01c301e61f5819f3/src/AEIH.Infrastructure/Storage/InventoryBlobRegistration.cs) · [BlobVerifiedSnapshotReader.cs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/8b3a031a37b98af1c7d5106f01c301e61f5819f3/src/AEIH.Infrastructure/Storage/BlobVerifiedSnapshotReader.cs) · [InventoryBlobStorage.cs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/8b3a031a37b98af1c7d5106f01c301e61f5819f3/src/AEIH.Infrastructure/Storage/InventoryBlobStorage.cs) · [SnapshotVerifier.cs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/8b3a031a37b98af1c7d5106f01c301e61f5819f3/src/AEIH.Infrastructure/Storage/SnapshotVerifier.cs) · [SnapshotVerifierTests.cs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/8b3a031a37b98af1c7d5106f01c301e61f5819f3/tests/AEIH.Tests/Storage/SnapshotVerifierTests.cs) · [VerifiedSnapshotTests.cs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/8b3a031a37b98af1c7d5106f01c301e61f5819f3/tests/AEIH.Azurite.Tests/VerifiedSnapshotTests.cs) · [InventoryBlobIntegrationTests.cs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/8b3a031a37b98af1c7d5106f01c301e61f5819f3/tests/AEIH.Azurite.Tests/InventoryBlobIntegrationTests.cs)

**Criteria and engineering assessment** — AC01–07 and 13–14 use the committed manifest, including named attempts recovered across checkpoints. Metadata, byte hashes, linkage and ETags protect reads without refetch or a new write path. Cancellation and storage errors stay distinct. AC08–12 validate required fields, count arithmetic, exact decimals, UTC ticks and unique normalised identities. Later inspection reuse preserves the Core boundary.

**Test evidence** — Clean build, 198 application, 94 ERP and 27 Azurite passes. The review traced the negative cases and read-only assertions.

**Findings and residual risk** — Low · `VerifiedSnapshotTests.cs:1–127` relies on supplemental probes for the exact 4/2/1/1 split and transport outage. Retain both as repository tests. Coordinated replacement of data and trusted pins remains outside these integrity checks.

**Recommendation —** Close for the accepted local scope. Track the observation on resumption.

## Issue 6

**[AEIH-009E — ERP destination adapter](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/6)** · [PR #23](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/23) · [merge c2c5cd4](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/commit/c2c5cd4b06e9f4a0e4675982b0b50c26447c409b)

Reviewed [`f61f7abcb4f8ab1db874613b05f084914f2a43b8`](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/commit/f61f7abcb4f8ab1db874613b05f084914f2a43b8) · 30 December 2026 · Codex `delivery`

**PASS**

**Reviewed files** — [IErpDestination.cs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/f61f7abcb4f8ab1db874613b05f084914f2a43b8/src/AEIH.Core/Integration/IErpDestination.cs) · [FrozenErpBatch.cs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/f61f7abcb4f8ab1db874613b05f084914f2a43b8/src/AEIH.Infrastructure/Erp/FrozenErpBatch.cs) · [ErpDestination.cs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/f61f7abcb4f8ab1db874613b05f084914f2a43b8/src/AEIH.Infrastructure/Erp/ErpDestination.cs) · [ErpRegistration.cs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/f61f7abcb4f8ab1db874613b05f084914f2a43b8/src/AEIH.Infrastructure/Erp/ErpRegistration.cs) · [ErpResponseReader.cs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/f61f7abcb4f8ab1db874613b05f084914f2a43b8/src/AEIH.Infrastructure/Erp/ErpResponseReader.cs) · [ErpDestinationTests.cs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/f61f7abcb4f8ab1db874613b05f084914f2a43b8/tests/AEIH.Tests/Erp/ErpDestinationTests.cs)

**Criteria and engineering assessment** — AC01–03 preserve order, case, ticks and exact prices. Invalid batches fail as a unit. Each POST uses a copy of the hashed bytes. AC04 and 09 restrict HTTPS destinations and disable automatic logging, redirects, proxying and inherited retries. AC05–08 validate receipt IDs, hash, UTC and balanced counts including stale items. Failed lookups preserve uncertainty and caller cancellation propagates. Later shared receipt matching retains these checks and HTTP-date delays round up.

**Test evidence** — 66 initial failing cases, 72 final focused passes within 270 application tests, plus 94 ERP and 27 Azurite passes.

**Findings and residual risk** — No defect identified in freezing, submission or receipt validation. Keep certificate pinning in the smoke harness only. Manual HTTPS still requires trusted local TLS.

**Recommendation —** Close for the accepted local scope.

## Issue 7

**[AEIH-009F — Durable processor](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/7)** · [PR #25](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/25) · [merge 7f5e06e](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/commit/7f5e06ea84c556b9a6c57c5484f760edff79c7bf)

Reviewed [`57b2f87dd1975638741dce33e373245758963668`](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/commit/57b2f87dd1975638741dce33e373245758963668) · 30 December 2026 · Codex `delivery`

**PASS WITH NON-BLOCKING OBSERVATIONS**

**Reviewed files** — [DeliveryProcessor.cs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/57b2f87dd1975638741dce33e373245758963668/src/AEIH.Core/Integration/DeliveryProcessor.cs) · [DeliveryRecord.cs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/57b2f87dd1975638741dce33e373245758963668/src/AEIH.Core/Integration/DeliveryRecord.cs) · [DeliveryWorker.cs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/57b2f87dd1975638741dce33e373245758963668/src/AEIH.Functions/DeliveryWorker.cs) · [src/AEIH.Functions/Program.cs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/57b2f87dd1975638741dce33e373245758963668/src/AEIH.Functions/Program.cs) · [BlobDeliveryDiscovery.cs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/57b2f87dd1975638741dce33e373245758963668/src/AEIH.Infrastructure/Storage/BlobDeliveryDiscovery.cs) · [BlobDeliveryStore.cs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/57b2f87dd1975638741dce33e373245758963668/src/AEIH.Infrastructure/Storage/BlobDeliveryStore.cs) · [RenewableBlobLease.cs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/57b2f87dd1975638741dce33e373245758963668/src/AEIH.Infrastructure/Storage/RenewableBlobLease.cs) · [DeliveryProcessorTests.cs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/57b2f87dd1975638741dce33e373245758963668/tests/AEIH.Tests/Erp/DeliveryProcessorTests.cs) · [DeliveryWorkerTests.cs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/57b2f87dd1975638741dce33e373245758963668/tests/AEIH.Tests/Erp/DeliveryWorkerTests.cs) · [DeliveryTests.cs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/57b2f87dd1975638741dce33e373245758963668/tests/AEIH.Azurite.Tests/DeliveryTests.cs)

**Criteria and engineering assessment** — AC01–05 cover opt-in selection, restart, unchanged ingestion ETags, empty and 4/2/1/1 runs, one lease winner and stale ETag refusal. AC06–11 cover linked cancellation, pre-POST hash checks, lost checkpoints, tamper refusal, outcome persistence and stale completion. The submitted processor deferred uncertainty. Later changes added lookup-first recovery, refusal handling and checked grants.

**Test evidence** — 283 application, 94 ERP and 42 Azurite passes, including race regressions. Original processor tests used a controlled destination.

**Findings and residual risk** — Low · `BlobDeliveryDiscovery.cs:34–38` and `DeliveryWorker.cs:74–78` can defer an entire page and subsequent runs on persistent read failure for one manifest. Isolate individual read errors for retry on the next pass and test multiple pages.

**Recommendation —** Close for the accepted local scope. Track the observation on resumption.

## Issue 9

**[AEIH-009H — Backend acceptance](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/9)** · [PR #28](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/28) · [merge b2a1184](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/commit/b2a11843a1c1b219b2771a2b6e4d8b8c0381d4b4)

Reviewed [`4d36a83e6b1e1f7d9454bf657e40993296c6d23b`](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/commit/4d36a83e6b1e1f7d9454bf657e40993296c6d23b) · 30 December 2026 · Codex `services`

**PASS WITH NON-BLOCKING OBSERVATIONS**

**Reviewed files** — [tests/backend/acceptance.py](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/4d36a83e6b1e1f7d9454bf657e40993296c6d23b/tests/backend/acceptance.py) · [tests/backend/hosts.py](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/4d36a83e6b1e1f7d9454bf657e40993296c6d23b/tests/backend/hosts.py) · [tests/backend/proxy.py](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/4d36a83e6b1e1f7d9454bf657e40993296c6d23b/tests/backend/proxy.py) · [tests/backend/LocalFixture.cs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/4d36a83e6b1e1f7d9454bf657e40993296c6d23b/tests/backend/LocalFixture.cs) · [tests/backend/contracts.py](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/4d36a83e6b1e1f7d9454bf657e40993296c6d23b/tests/backend/contracts.py) · [tests/backend/test_contracts.py](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/4d36a83e6b1e1f7d9454bf657e40993296c6d23b/tests/backend/test_contracts.py) · [docs/backend-acceptance.md](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/4d36a83e6b1e1f7d9454bf657e40993296c6d23b/docs/backend-acceptance.md)

**Criteria and engineering assessment** — AC01–03 link both archives, hashes, restart at 50 and concurrent replay to SQL state. AC04–06 exercise mixed, empty and invalid inputs, provenance, atomic rollback, zero stock and recovery. The proxy checks the SQL commit before losing the response. AC07–10 exercise retries, storage outage, access denial, redaction, contract mutations, integrity and cleanup. Main retains this coverage alongside Operations.

**Test evidence** — Two native runs, clean build, 327 application, 95 ERP and 49 Azurite passes with no skips.

**Findings and residual risk** — Low · `tests/backend/hosts.py:60–63` releases an ephemeral port before startup. A competing listener could cause a false failure. Retry only confirmed bind conflicts on a fresh port. The later intermittent failure has no confirmed cause.

**Recommendation —** Close for the accepted local scope. Track the observation on resumption.

## Issue 10

**[AEIH-009I — Operations queries](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/10)** · [PR #29](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/29) · [merge d3a4451](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/commit/d3a44517e46216008f3c8981dbf0af0b09a6b3e5)

Reviewed [`ba4c8ba79ac4d95b3c4a839a1ade0ee511857cd3`](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/commit/ba4c8ba79ac4d95b3c4a839a1ade0ee511857cd3) · 30 December 2026 · Codex `services`

**PASS WITH NON-BLOCKING OBSERVATIONS**

**Reviewed files** — [OperationsFunction.cs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/ba4c8ba79ac4d95b3c4a839a1ade0ee511857cd3/src/AEIH.Functions/Http/OperationsFunction.cs) · [OperationsWrites.cs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/ba4c8ba79ac4d95b3c4a839a1ade0ee511857cd3/src/AEIH.Functions/Http/OperationsWrites.cs) · [OperationQuery.cs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/ba4c8ba79ac4d95b3c4a839a1ade0ee511857cd3/src/AEIH.Functions/Http/OperationQuery.cs) · [OperationViews.cs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/ba4c8ba79ac4d95b3c4a839a1ade0ee511857cd3/src/AEIH.Functions/Http/OperationViews.cs) · [EvidenceView.cs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/ba4c8ba79ac4d95b3c4a839a1ade0ee511857cd3/src/AEIH.Functions/Http/EvidenceView.cs) · [ErpQueries.cs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/ba4c8ba79ac4d95b3c4a839a1ade0ee511857cd3/src/AEIH.Infrastructure/Erp/ErpQueries.cs) · [BlobOperationHistory.cs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/ba4c8ba79ac4d95b3c4a839a1ade0ee511857cd3/src/AEIH.Infrastructure/Storage/BlobOperationHistory.cs) · [BlobSupplierSettings.cs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/ba4c8ba79ac4d95b3c4a839a1ade0ee511857cd3/src/AEIH.Infrastructure/Storage/BlobSupplierSettings.cs) · [DeliveryProcessor.cs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/ba4c8ba79ac4d95b3c4a839a1ade0ee511857cd3/src/AEIH.Core/Integration/DeliveryProcessor.cs) · [OperatorRecovery.cs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/ba4c8ba79ac4d95b3c4a839a1ade0ee511857cd3/src/AEIH.Core/Integration/OperatorRecovery.cs) · [OperationHistoryTests.cs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/ba4c8ba79ac4d95b3c4a839a1ade0ee511857cd3/tests/AEIH.Azurite.Tests/OperationHistoryTests.cs) · [OperationsTests.cs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/ba4c8ba79ac4d95b3c4a839a1ade0ee511857cd3/tests/AEIH.Tests/Http/OperationsTests.cs) · [tests/backend/operations.py](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/ba4c8ba79ac4d95b3c4a839a1ade0ee511857cd3/tests/backend/operations.py)

**Criteria and engineering assessment** — AC01–05 scope before aggregation, bound scans, separate outcomes, preserve price text over ERP HTTP and serialise admissions with ETags. AC06–09 enforce inspection rights, action identity, leased evidence checks and safe errors. AC10 adds nine routes while retaining legacy contract pins. These production paths remain unchanged through the review baseline.

**Test evidence** — 486 .NET passes including 55 Azurite, three contract checks and two backend runs. Cases cover the 250/251 boundary, races, corruption, partner scope, duplicate recovery and restart.

**Findings and residual risk** — Low · `EvidenceView.cs:35–48` decodes short property names with GetString. Invalid UTF-8 can escape the JSON exception handler and reach the safe 500 in `OperationsFunction.cs:136`. Guard decoding and test malformed bytes for the withheld marker. No raw leak identified.

**Recommendation —** Close for the accepted local scope. Track the observation on resumption.

## Issue 11

**[AEIH-010 — Engineering maintenance](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/11)** · [PR #30](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/30) · [merge a3b5fde](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/commit/a3b5fde35a21faa381b41bafb788699e0097faf4)

Reviewed [`076f8b94d0478d027f2fd0a3445463a9aeb6aa64`](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/commit/076f8b94d0478d027f2fd0a3445463a9aeb6aa64) · 30 December 2026 · Codex `services`

**PASS**

**Reviewed files** — [README.md](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/076f8b94d0478d027f2fd0a3445463a9aeb6aa64/README.md) · [docs/architecture.md](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/076f8b94d0478d027f2fd0a3445463a9aeb6aa64/docs/architecture.md) · [docs/engineering-maintenance.md](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/076f8b94d0478d027f2fd0a3445463a9aeb6aa64/docs/engineering-maintenance.md) · [src/AEIH.Functions/Program.cs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/076f8b94d0478d027f2fd0a3445463a9aeb6aa64/src/AEIH.Functions/Program.cs) · [src/AEIH.Functions/Properties/launchSettings.json](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/076f8b94d0478d027f2fd0a3445463a9aeb6aa64/src/AEIH.Functions/Properties/launchSettings.json) · [tests/backend/acceptance.py](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/076f8b94d0478d027f2fd0a3445463a9aeb6aa64/tests/backend/acceptance.py)

**Criteria and engineering assessment** — AC01–02 removed two empty Class1 declarations and UnitTest1. Baseline searches and current main show no consumers. AC03–04 match the isolated worker profile, project references and direct packages across seven projects. The PR records transitive dependencies. AC05 strengthens HTTP 400/401/403 and missing syncId checks. AC06 preserves meaningful coverage without changing dependencies, migrations or business logic.

**Test evidence** — The maintenance report reconciles 486 to 485 tests solely by removal of empty Test1, including 55 separate Azurite passes. Three contracts and two final HTTP runs passed. The historical filtered measure is 2,888 of 4,358 lines (66.27%).

**Findings and residual risk** — No defect found. Removing public placeholders carries the external-consumer caveat in `docs/engineering-maintenance.md:159`. Keep legacy xUnit upgrades separate.

**Recommendation —** Close for the accepted local scope.

## Issue 12

**[AEIH-011A — React foundation](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/12)** · [PR #31](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/31) · [merge cf50421](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/commit/cf504219ac00bde228cb093edfba2a687047620d)

Reviewed [`6bb0a472dccd25d372bba5d61aedb48e9b84be97`](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/commit/6bb0a472dccd25d372bba5d61aedb48e9b84be97) · 30 December 2026 · Codex `workspace`

**PASS**

**Reviewed files** — [tsconfig.json](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/6bb0a472dccd25d372bba5d61aedb48e9b84be97/frontend/tsconfig.json) · [App.tsx](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/6bb0a472dccd25d372bba5d61aedb48e9b84be97/frontend/src/App.tsx) · [operations.ts](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/6bb0a472dccd25d372bba5d61aedb48e9b84be97/frontend/src/operations.ts) · [queries.ts](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/6bb0a472dccd25d372bba5d61aedb48e9b84be97/frontend/src/queries.ts) · [client.test.ts](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/6bb0a472dccd25d372bba5d61aedb48e9b84be97/frontend/tests/client.test.ts) · [shell.test.tsx](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/6bb0a472dccd25d372bba5d61aedb48e9b84be97/frontend/tests/shell.test.tsx) · [devProxy.ts](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/6bb0a472dccd25d372bba5d61aedb48e9b84be97/frontend/devProxy.ts) · [vite.config.ts](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/6bb0a472dccd25d372bba5d61aedb48e9b84be97/frontend/vite.config.ts) · [shell.browser.ts](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/6bb0a472dccd25d372bba5d61aedb48e9b84be97/frontend/tests/shell.browser.ts)

**Criteria and engineering assessment** — AC01–02 cover locked tooling, strict typing, skip navigation, focus and route recovery. AC03–04 validate the path, correlation, paging, partner and original decimal source while withholding untrusted error messages. AC05–06 cover aborts, late completion, disabled mutation retries and scoped cache invalidation. AC07 restricts loopback traffic, strips credentials and disables preview API access. Later routes retain this boundary.

**Test evidence** — Clean install, typecheck, build and marker scan. 39 Vitest, three Chrome and 430 .NET passes plus an authenticated-boundary 401 check.

**Findings and residual risk** — No defect found in the client or proxy boundary. Retain browser support for original JSON number text and document production sign-in separately.

**Recommendation —** Close for the accepted local scope.

## Issue 13

**[AEIH-011B — Supplier inventory](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/13)** · [PR #32](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/32) · [merge f772f3c](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/commit/f772f3c1e34d2e4431c608788255581d06942d60)

Reviewed [`424fafa912906d71725ef0bfe140593d98ce9448`](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/commit/424fafa912906d71725ef0bfe140593d98ce9448) · 30 December 2026 · Codex `workspace`

**PASS**

**Reviewed files** — [Inventory.tsx](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/424fafa912906d71725ef0bfe140593d98ce9448/frontend/src/Inventory.tsx) · [inventoryParams.ts](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/424fafa912906d71725ef0bfe140593d98ce9448/frontend/src/inventoryParams.ts) · [inventory.live.mjs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/424fafa912906d71725ef0bfe140593d98ce9448/frontend/tests/inventory.live.mjs) · [inventory_live.py](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/424fafa912906d71725ef0bfe140593d98ce9448/frontend/tests/inventory_live.py)

**Criteria and engineering assessment** — AC01–02 and 07 compare Chrome, Operations, ERP and SQLite. Stock stayed at 30 during uncertainty and reached 50 after confirmation, restart and reload. Stable IDs distinguish warehouses, partners, case and leading zeros. AC03–04 use validated URL parameters with server filtering, sorting and paging. AC05–06 cover exact decimals, zero versus null, accessible sorting, cancellation, denial and safe retry. Credentials stay in the test proxy.

**Test evidence** — 77 Vitest, four Chrome cases, live stock journey, 430 .NET, 55 Azurite, three contract checks and two backend passes. Tests include literal characters, ties and out-of-range pages.

**Findings and residual risk** — No discrepancy found across the persisted and displayed quantities. Keep URL search terms synthetic because browser history can retain them.

**Recommendation —** Close for the accepted local scope.

## Issue 14

**[AEIH-011C — Supplier management](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/14)** · [PR #35](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/35) · [merge 3101ae2](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/commit/3101ae235f8ea1d5de2118a3f7a553e21ee7e088)

Reviewed [`8d9472dac765c327ace171abad2540c3b0e82dc5`](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/commit/8d9472dac765c327ace171abad2540c3b0e82dc5) · 30 December 2026 · Codex `workspace`

**PASS WITH NON-BLOCKING OBSERVATIONS**

**Reviewed files** — [supplierApi.ts](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/8d9472dac765c327ace171abad2540c3b0e82dc5/frontend/src/supplierApi.ts) · [Suppliers.tsx](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/8d9472dac765c327ace171abad2540c3b0e82dc5/frontend/src/Suppliers.tsx) · [devProxy.ts](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/8d9472dac765c327ace171abad2540c3b0e82dc5/frontend/devProxy.ts) · [syncAction.ts](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/8d9472dac765c327ace171abad2540c3b0e82dc5/frontend/src/syncAction.ts) · [suppliers.live.mjs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/8d9472dac765c327ace171abad2540c3b0e82dc5/frontend/tests/suppliers.live.mjs) · [suppliers_live.py](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/8d9472dac765c327ace171abad2540c3b0e82dc5/frontend/tests/suppliers_live.py)

**Criteria and engineering assessment** — AC01–02 and 05–07 separate scoped outcomes, restrict writes to fixed routes, use ETags and cover keyboard focus, search and empty states. AC03–04 save the UUID before POST, lock conflicts and respect retry deadlines. The live test loses a reply, reloads, replays the same intent and starts a new one. Two fetches and receipts demonstrate distinct effects. Reader denial and disabled state persist.

**Test evidence** — 117 Vitest, four Chrome, both live journeys, 430 .NET, 55 Azurite, three contracts and two backend passes after transient failures.

**Findings and residual risk** — Low · `frontend/src/Suppliers.tsx:78,100–114` can leave a retry hint visible but block same-key replay after disablement. The API preserves replay in `docs/operations-v1.md:107`. Offer saved-key replay or explicit guidance and test this sequence. No duplicate or privilege bypass was found.

**Recommendation —** Close for the accepted local scope. Track the observation on resumption.

## Issue 15

**[AEIH-011D — Run history](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/15)** · [PR #45](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/45) · [merge 748987d](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/commit/748987de6df39560150d7b9576dded8b16f471f7)

Reviewed [`216e647c96a88d5e1a7b91f40ffb79dfd4eb3085`](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/commit/216e647c96a88d5e1a7b91f40ffb79dfd4eb3085) · 30 December 2026 · Codex `workspace`

**PASS WITH NON-BLOCKING OBSERVATIONS**

**Reviewed files** — [RunHistory.tsx](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/216e647c96a88d5e1a7b91f40ffb79dfd4eb3085/frontend/src/RunHistory.tsx) · [runParams.ts](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/216e647c96a88d5e1a7b91f40ffb79dfd4eb3085/frontend/src/runParams.ts) · [runQuery.ts](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/216e647c96a88d5e1a7b91f40ffb79dfd4eb3085/frontend/src/runQuery.ts) · [runs.test.tsx](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/216e647c96a88d5e1a7b91f40ffb79dfd4eb3085/frontend/tests/runs.test.tsx) · [runs.browser.ts](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/216e647c96a88d5e1a7b91f40ffb79dfd4eb3085/frontend/tests/runs.browser.ts) · [suppliers.live.mjs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/216e647c96a88d5e1a7b91f40ffb79dfd4eb3085/frontend/tests/suppliers.live.mjs) · [frontend/README.md](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/216e647c96a88d5e1a7b91f40ffb79dfd4eb3085/frontend/README.md)

**Criteria and engineering assessment** — AC01–03 distinguish ingestion, delivery and missing counts, validate seven-digit UTC bounds and scoped paging, and preserve server ordering. AC04 supplies keyboard-accessible identity links. 011E subsequently supplied the inspection route. AC05–06 cover abort, denial, invalid records and URL restoration. Read-only refresh observed totals 0 → 1 → 2 and confirmation_unknown → delivered.

**Test evidence** — The submitted frontend README records 18 initial failures followed by 12 Python, 430 .NET, 138 Vitest, 55 Azurite, two backend, five Chrome and two live passes. PR #45 retained its template. The historical author self-review is unconfirmed. [pull request success](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/actions/runs/52428781185) · [push success](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/actions/runs/52426310806)

**Findings and residual risk** — Low · `frontend/src/RunHistory.tsx:79–80,121–122` on main unmounts the focused pager while fetching. Retain controls or restore focus and assert it after Next. The separate review cannot establish that the original author performed the self-review.

**Closeout — BLOCKED — INSUFFICIENT EVIDENCE.** The author checklist is blank. Obtain confirmation of the complete author diff and acceptance review at `216e647` before closing #15. The independent technical review passed.

## Issue 16

**[AEIH-011E — Run details](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/16)** · [PR #46](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/46) · [merge c72175e](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/commit/c72175e72708e363a1e8bee67ef3557cd41ada71)

Reviewed [`a24ee3f6034e82c496803a9659df66cd6b9c8e2a`](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/commit/a24ee3f6034e82c496803a9659df66cd6b9c8e2a) · 30 December 2026 · Codex `operations`

**PASS WITH NON-BLOCKING OBSERVATIONS**

**Reviewed files** — [RunDetails.tsx](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/a24ee3f6034e82c496803a9659df66cd6b9c8e2a/frontend/src/RunDetails.tsx) · [detailApi.ts](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/a24ee3f6034e82c496803a9659df66cd6b9c8e2a/frontend/src/detailApi.ts) · [operationRequest.ts](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/a24ee3f6034e82c496803a9659df66cd6b9c8e2a/frontend/src/operationRequest.ts) · [RunHistory.tsx](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/a24ee3f6034e82c496803a9659df66cd6b9c8e2a/frontend/src/RunHistory.tsx) · [devProxy.ts](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/a24ee3f6034e82c496803a9659df66cd6b9c8e2a/frontend/devProxy.ts) · [OperationViews.cs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/a24ee3f6034e82c496803a9659df66cd6b9c8e2a/src/AEIH.Functions/Http/OperationViews.cs) · [EvidenceView.cs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/a24ee3f6034e82c496803a9659df66cd6b9c8e2a/src/AEIH.Functions/Http/EvidenceView.cs) · [details.test.tsx](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/a24ee3f6034e82c496803a9659df66cd6b9c8e2a/frontend/tests/details.test.tsx) · [details.browser.ts](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/a24ee3f6034e82c496803a9659df66cd6b9c8e2a/frontend/tests/details.browser.ts) · [suppliers.live.mjs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/a24ee3f6034e82c496803a9659df66cd6b9c8e2a/frontend/tests/suppliers.live.mjs)

**Criteria and engineering assessment** — AC01–03 distinguish scoped identity, UTC timeline, 4/2/1/1 counts, rejection reasons, attempts and delivery. Confirmation requires balanced counters and a payload hash. Inspection matches receipt IDs, hash, timestamp and counters. AC04–07 preserve fixed routes, bounded inert text, safe errors, cancellation on scope change, keyboard controls, refresh and filtered return. Later edits retain these checks.

**Test evidence** — 11 initial failures, 151 Vitest and seven Playwright passes. Live checks deny reader inspection and allow the authorised inspector. [pull request success](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/actions/runs/52472285220) · [push success](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/actions/runs/52472189296)

**Findings and residual risk** — Low · `frontend/src/detailApi.ts:64–67` validates page shape and identity without reconciling totals to accepted and rejected counts. An incomplete page could mislead inspection. Backend integrity checks mitigate this. Compare known totals and test mismatches.

**Recommendation —** Close for the accepted local scope. Track the observation on resumption.

## Issue 17

**[AEIH-011F — Failed deliveries](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/17)** · [PR #47](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/47) · [merge 2d1bd92](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/commit/2d1bd92b2771f282a8488c0232823a840e859035)

Reviewed [`03e2c86bbc5009e2143f9123567121f8a02bebbb`](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/commit/03e2c86bbc5009e2143f9123567121f8a02bebbb) · 30 December 2026 · Codex `operations`

**PASS WITH NON-BLOCKING OBSERVATIONS**

**Reviewed files** — [FailedDeliveries.tsx](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/03e2c86bbc5009e2143f9123567121f8a02bebbb/frontend/src/FailedDeliveries.tsx) · [recovery.ts](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/03e2c86bbc5009e2143f9123567121f8a02bebbb/frontend/src/recovery.ts) · [operationRequest.ts](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/03e2c86bbc5009e2143f9123567121f8a02bebbb/frontend/src/operationRequest.ts) · [devProxy.ts](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/03e2c86bbc5009e2143f9123567121f8a02bebbb/frontend/devProxy.ts) · [DeliveryProcessor.cs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/03e2c86bbc5009e2143f9123567121f8a02bebbb/src/AEIH.Core/Integration/DeliveryProcessor.cs) · [recovery.test.tsx](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/03e2c86bbc5009e2143f9123567121f8a02bebbb/frontend/tests/recovery.test.tsx) · [recovery.browser.ts](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/03e2c86bbc5009e2143f9123567121f8a02bebbb/frontend/tests/recovery.browser.ts) · [recovery.live.mjs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/03e2c86bbc5009e2143f9123567121f8a02bebbb/frontend/tests/recovery.live.mjs) · [inventory_live.py](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/03e2c86bbc5009e2143f9123567121f8a02bebbb/frontend/tests/inventory_live.py) · [tests/backend/proxy.py](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/03e2c86bbc5009e2143f9123567121f8a02bebbb/tests/backend/proxy.py)

**Criteria and engineering assessment** — AC01–03 leave final eligibility and lease checks to the backend. Recovery targets the original delivery with the saved action ID and observed attempt. A grant cannot establish success. AC04–07 cover duplicate guards, retry suppression, scoped intent reuse, receipt checks, keyboard confirmation, 403/409 responses and cache invalidation. The original hash survives both paths.

**Test evidence** — 28 initial failures, 183 Vitest and eight Playwright passes. Live fixtures verify one lookup after lost acknowledgement or one POST after refusal, no OEM refetch, one receipt each and stock 51 then 52. [pull request success](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/actions/runs/52478736562) · [push success](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/actions/runs/52478709430)

**Findings and residual risk** — Low · `frontend/src/recovery.ts:54,59–61` and `FailedDeliveries.tsx:90–98` evaluate eligibility deadlines on render. An idle tab may require manual refresh after expiry. Schedule a scoped reread and test with a controlled clock. No authorisation bypass found.

**Recommendation —** Close for the accepted local scope. Track the observation on resumption.

## Issue 18

**[AEIH-011G — Overview](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/18)** · [PR #48](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/48) · [merge 7f0e81f](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/commit/7f0e81f452c30f7b01dd2d2844dacf5f18014757)

Reviewed [`51f47a1929a0e1d6832681572b53631c8885d998`](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/commit/51f47a1929a0e1d6832681572b53631c8885d998) · 30 December 2026 · Codex `operations`

**PASS WITH NON-BLOCKING OBSERVATIONS**

**Reviewed files** — [Dashboard.tsx](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/51f47a1929a0e1d6832681572b53631c8885d998/frontend/src/Dashboard.tsx) · [overview.ts](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/51f47a1929a0e1d6832681572b53631c8885d998/frontend/src/overview.ts) · [App.tsx](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/51f47a1929a0e1d6832681572b53631c8885d998/frontend/src/App.tsx) · [dashboard.css](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/51f47a1929a0e1d6832681572b53631c8885d998/frontend/src/dashboard.css) · [devProxy.ts](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/51f47a1929a0e1d6832681572b53631c8885d998/frontend/devProxy.ts) · [OperationViews.cs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/51f47a1929a0e1d6832681572b53631c8885d998/src/AEIH.Functions/Http/OperationViews.cs) · [Suppliers.tsx](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/51f47a1929a0e1d6832681572b53631c8885d998/frontend/src/Suppliers.tsx) · [recovery.ts](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/51f47a1929a0e1d6832681572b53631c8885d998/frontend/src/recovery.ts) · [overview.test.tsx](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/51f47a1929a0e1d6832681572b53631c8885d998/frontend/tests/overview.test.tsx) · [overview.browser.ts](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/51f47a1929a0e1d6832681572b53631c8885d998/frontend/tests/overview.browser.ts) · [recovery.live.mjs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/51f47a1929a0e1d6832681572b53631c8885d998/frontend/tests/recovery.live.mjs)

**Criteria and engineering assessment** — AC01–03 validate both distributions against the run total and bound recent rows. UTC instants, unavailable timestamps and zero counts stay distinct. AC04–06 cover scoped navigation, fixed GET route, cancellation, denial and retry. Supplier sync invalidates scoped data. Live recovery checks compare returned counts, an additional confirmation and unchanged ingestion totals.

**Test evidence** — 16 initial failures followed by 201 Vitest and nine Playwright passes including keyboard navigation and narrow screens. [pull request success](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/actions/runs/52487753331) · [push success](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/actions/runs/52487711523)

**Findings and residual risk** — Low · `frontend/src/Dashboard.tsx:9–16,34–36` gives both In progress links identical accessible names when counts match. Named regions help in context. Include distribution names in link labels and test equal counts for screen reader link lists.

**Recommendation —** Close for the accepted local scope. Track the observation on resumption.

## Issue 20

**[AEIH-012 — Full-stack acceptance](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/20)** · [PR #49](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/49) · [merge f999339](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/commit/f999339b720cdf83f6a5501f4c6d96dcee503472)

Reviewed [`3b6caa54061e1ac565d495ffb8afe27a6d6b3e76`](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/commit/3b6caa54061e1ac565d495ffb8afe27a6d6b3e76) · 30 December 2026 · Codex `acceptance`

**PASS WITH NON-BLOCKING OBSERVATIONS**

**Reviewed files** — [docs/full-stack-acceptance.md](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/3b6caa54061e1ac565d495ffb8afe27a6d6b3e76/docs/full-stack-acceptance.md) · [acceptance.live.mjs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/3b6caa54061e1ac565d495ffb8afe27a6d6b3e76/frontend/tests/acceptance.live.mjs) · [acceptance_live.py](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/3b6caa54061e1ac565d495ffb8afe27a6d6b3e76/frontend/tests/acceptance_live.py) · [delegatedProxy.mjs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/3b6caa54061e1ac565d495ffb8afe27a6d6b3e76/frontend/tests/delegatedProxy.mjs) · [suppliers.live.mjs](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/3b6caa54061e1ac565d495ffb8afe27a6d6b3e76/frontend/tests/suppliers.live.mjs) · [inventory_live.py](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/3b6caa54061e1ac565d495ffb8afe27a6d6b3e76/frontend/tests/inventory_live.py) · [suppliers.test.tsx](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/3b6caa54061e1ac565d495ffb8afe27a6d6b3e76/frontend/tests/suppliers.test.tsx) · [scripts/integration_ci.py](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/3b6caa54061e1ac565d495ffb8afe27a6d6b3e76/scripts/integration_ci.py) · [scripts/release_bundle.py](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/3b6caa54061e1ac565d495ffb8afe27a6d6b3e76/scripts/release_bundle.py) · [tests/backend/acceptance.py](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/3b6caa54061e1ac565d495ffb8afe27a6d6b3e76/tests/backend/acceptance.py) · [tests/backend/operations.py](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/3b6caa54061e1ac565d495ffb8afe27a6d6b3e76/tests/backend/operations.py) · [tests/backend/test_contracts.py](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/3b6caa54061e1ac565d495ffb8afe27a6d6b3e76/tests/backend/test_contracts.py) · [tests/ci/test_integration_ci.py](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/3b6caa54061e1ac565d495ffb8afe27a6d6b3e76/tests/ci/test_integration_ci.py) · [tests/rehearsal/test_bundle.py](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/3b6caa54061e1ac565d495ffb8afe27a6d6b3e76/tests/rehearsal/test_bundle.py)

**Criteria and engineering assessment** — AC01–04 assert native startup, double clicks, source-to-receipt identity, 30 to 50 after restart, replay and mixed, empty and invalid runs. Real 409s complement collision messaging tests. AC05–08 reuse recovery, ordering, denial, redaction, keyboard and overview checks. AC09–10 include eight contract mutations, migration checks, SQLite restore and unchanged replay. Only documentation changed after merge.

**Test evidence** — 430 .NET, 201 frontend, 55 Azurite, two backend passes, nine Playwright cases and three live suites. Clean reruns and the private rehearsal passed. [pull request success](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/actions/runs/52520406383) · [push success](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/actions/runs/52520372892)

**Findings and residual risk** — Low · `scripts/release_bundle.py:149–151` infers legacy status from file absence. Removing both the suite and runner entry could let a future candidate pass with three suites. Pin legacy revisions. The initial integration failure in `docs/full-stack-acceptance.md:101–105` remains unexplained. Investigate recurrence with sanitised diagnostics.

**Recommendation —** Close for the accepted local scope. Track the observation on resumption.

## Issue 36

**[AEIH-007A — Local CI and automated pre-push validation](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/36)** · [PR #41](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/41) · [merge 28dc53b](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/commit/28dc53b1de4e3926252ce3e9519c28f97711b6ed)

Reviewed [`cfec937c9d310ec713c73dc0bfb9d179eadd1c92`](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/commit/cfec937c9d310ec713c73dc0bfb9d179eadd1c92) · 30 December 2026 · Codex `automation`

**PASS WITH NON-BLOCKING OBSERVATIONS**

**Reviewed files** — [scripts/fast_ci.py](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/cfec937c9d310ec713c73dc0bfb9d179eadd1c92/scripts/fast_ci.py) · [scripts/install_hooks.py](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/cfec937c9d310ec713c73dc0bfb9d179eadd1c92/scripts/install_hooks.py) · [.githooks/pre-push](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/cfec937c9d310ec713c73dc0bfb9d179eadd1c92/.githooks/pre-push) · [tests/ci/test_fast_ci.py](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/cfec937c9d310ec713c73dc0bfb9d179eadd1c92/tests/ci/test_fast_ci.py) · [tests/ci/test_pre_push.py](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/cfec937c9d310ec713c73dc0bfb9d179eadd1c92/tests/ci/test_pre_push.py) · [.github/workflows/fast-ci.yml](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/cfec937c9d310ec713c73dc0bfb9d179eadd1c92/.github/workflows/fast-ci.yml)

**Criteria and engineering assessment** — AC01–04 and L01–12 exercise detached outgoing revisions, staged repairs, multiple tips, tag deduplication, deletions, recursion, conflict refusal and recovery. The pinned workflow preserves both triggers, full history, read-only access and credential isolation. The runner and hook remain unchanged on main. Hosted AC05 belongs to #42.

**Test evidence** — 559 local passes in 148.44 s cold and 33.51 s warm. Negative controls caught build, xUnit, TypeScript, Vitest, missing history and contract drift failures. [pull request failure](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/actions/runs/50789816315) · [push failure](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/actions/runs/50789804992)

**Findings and residual risk** — Low · `scripts/fast_ci.py:46–58` trusts command exit codes. Missing coverage or zero discovered .NET tests could escape detection. Add suite count and collector checks. Both suites and coverage were present in the evidence.

**Recommendation —** Close for the accepted local scope. Track the observation on resumption.

## Issue 37

**[AEIH-007B — Automated integration and end-to-end tests](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/37)** · [PR #43](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/43) · [merge 4689ff8](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/commit/4689ff8bee750a37302e805a98062a146db018c3)

Reviewed [`0b7ed29dc7df3c42b531a51133aa2df3eefea679`](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/commit/0b7ed29dc7df3c42b531a51133aa2df3eefea679) · 30 December 2026 · Codex `automation`

**PASS WITH NON-BLOCKING OBSERVATIONS**

**Reviewed files** — [scripts/integration_ci.py](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/0b7ed29dc7df3c42b531a51133aa2df3eefea679/scripts/integration_ci.py) · [tests/ci/test_integration_ci.py](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/0b7ed29dc7df3c42b531a51133aa2df3eefea679/tests/ci/test_integration_ci.py) · [tests/backend/acceptance.py](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/0b7ed29dc7df3c42b531a51133aa2df3eefea679/tests/backend/acceptance.py) · [tests/backend/hosts.py](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/0b7ed29dc7df3c42b531a51133aa2df3eefea679/tests/backend/hosts.py) · [inventory_live.py](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/0b7ed29dc7df3c42b531a51133aa2df3eefea679/frontend/tests/inventory_live.py) · [suppliers_live.py](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/0b7ed29dc7df3c42b531a51133aa2df3eefea679/frontend/tests/suppliers_live.py) · [.github/workflows/fast-ci.yml](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/0b7ed29dc7df3c42b531a51133aa2df3eefea679/.github/workflows/fast-ci.yml)

**Criteria and engineering assessment** — AC01–03 cover occupied ports, dedicated TRX results, two backend passes, restart, Playwright and two live journeys. AC04 checks original identity, stable SQL and no extra OEM fetch under replay after outage and lost acknowledgement. AC05 uses private logs, bounded process-group cleanup and positive completion markers. Main adds a fourth suite and allowlisted diagnostic locations.

**Test evidence** — 55 storage cases, four Playwright cases and five runner tests. Exit controls 17, 130 and 143 preceded a clean 218.6 s rerun. [pull request failure](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/actions/runs/51020432891) · [push failure](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/actions/runs/51020343155)

**Findings and residual risk** — Low · `tests/ci/test_integration_ci.py:80–88` exercises empty and skipped browser reports but only absent storage output. Protect `scripts/integration_ci.py:89–95` with skipped, failed and 54-result TRX fixtures. No false pass was observed.

**Recommendation —** Close for the accepted local scope. Track the observation on resumption.

## Issue 38

**[AEIH-007C — Release artifacts and temporary local sandbox deployment](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/38)** · [PR #44](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/44) · [merge 8c6f04f](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/commit/8c6f04fff96004e3d64015aaca50d29ef982e811)

Reviewed [`d1e0d547c3b1383a207d6809781397c5a2ca0b9d`](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/commit/d1e0d547c3b1383a207d6809781397c5a2ca0b9d) · 30 December 2026 · Codex `automation`

**PASS WITH NON-BLOCKING OBSERVATIONS**

**Reviewed files** — [scripts/release_bundle.py](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/d1e0d547c3b1383a207d6809781397c5a2ca0b9d/scripts/release_bundle.py) · [scripts/release_ci.py](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/d1e0d547c3b1383a207d6809781397c5a2ca0b9d/scripts/release_ci.py) · [scripts/release-files.txt](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/d1e0d547c3b1383a207d6809781397c5a2ca0b9d/scripts/release-files.txt) · [tests/rehearsal/test_rollout.py](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/d1e0d547c3b1383a207d6809781397c5a2ca0b9d/tests/rehearsal/test_rollout.py) · [tests/backend/hosts.py](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/d1e0d547c3b1383a207d6809781397c5a2ca0b9d/tests/backend/hosts.py) · [docs/deployment.md](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/blob/d1e0d547c3b1383a207d6809781397c5a2ca0b9d/docs/deployment.md)

**Criteria and engineering assessment** — AC01–02 bind tested revisions to manifests, allowed ZIP members and binary identities. AC03 checks assets, disabled proxy, scoped access, SQL integrity and a single receipt after replay and restart. AC04 distinguishes restored baseline (exit 2) from failed rollback (3). AC05 checks cancellation, freed ports and the unrelated sentinel. Later tests protect both three- and four-suite baselines.

**Test evidence** — 82 Functions, 37 ERP and three frontend files verified. Corruption was refused. Thirteen rehearsal tests and a 311.23 s candidate run passed after an earlier baseline failure. SIGTERM returned 143 and clean retry succeeded. [pull request success](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/actions/runs/51190839637) · [push success](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/actions/runs/51190723412)

**Findings and residual risk** — Low · `tests/rehearsal/test_rollout.py:12–17,30–36` skips ordering assertions on raised exceptions. Assert calls after catching the error. Runtime order was correct. Private hashes require trusted storage and fresh data does not exercise downgrade.

**Recommendation —** Close for the accepted local scope. Track the observation on resumption.
