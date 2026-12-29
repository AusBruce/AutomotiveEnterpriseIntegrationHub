# Changelog

## Unreleased

- Added local inventory ingestion for OEM-A and OEM-B, raw and canonical evidence in Blob storage, and delivery to a SQLite-backed Mock ERP with durable receipts.
- Added scoped Operations v1 reads, supplier settings and checked recovery. The React dashboard separates ingestion outcomes from ERP confirmation.
- Added native acceptance coverage for browser sync, replay, evidence inspection and disposable database restore. See the [acceptance report](docs/full-stack-acceptance.md).
- AEIH-012 introduces no API, production configuration or schema changes. The Mock ERP uses the existing initial EF migration. The local MVP uses synthetic partners and delegated test identities.
