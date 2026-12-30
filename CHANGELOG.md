# Changelog

## Unreleased

The owner accepted the Sprint 2 local MVP in [PR #49](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/49). **Local MVP accepted — Development temporarily paused.** No release tag or production deployment accompanies this checkpoint.

- Mapped synthetic OEM-A and OEM-B feeds into canonical inventory with raw archives, rejection evidence and replayable run manifests.
- Added durable delivery to a SQLite-backed Mock ERP with observation ordering, atomic receipts, bounded retries and receipt reconciliation after lost acknowledgements.
- Added partner-scoped Operations v1 reads, evidence inspection, settings and recovery. The React dashboard separates ingestion from ERP confirmation.
- Automated isolated pre-push validation, provider and browser acceptance, and private packaging and rollback rehearsal. [Full-stack acceptance](docs/full-stack-acceptance.md) covers ten criteria including disposable database restore.

The [retrospective report](docs/reviews/sprint-2-retrospective-review.md) covers 17 previously merged tickets and records the remaining risks.

AEIH-012 introduced no API or schema changes. Mock ERP retains its initial EF migration. See the [handover](docs/project-handover.md) for limitations, remaining issues and resumption steps.
