# ADR 002 — Deliver committed supplier inventory to the local ERP

**Status** Approved direction for Sprint 2. Technical Lead approved AEIH-009A with exact display prices, immediate receipt-first provenance and local-only bearer authentication. Observation ordering does not guarantee upstream freshness. Extends [ADR 001](001-integration-architecture.md).

## Context

The sync endpoint replays its terminal ingestion result. A slow destination or a response lost after a remote commit must never change that result or cause a fresh OEM fetch.

## Decision

1. Keep AEIH.Core, AEIH.Infrastructure and AEIH_Functions.csproj. Keep the original archive-before-parse sequence. Core owns the delivery use case, destination port, verified snapshot reader contract and durable ownership contract. Infrastructure owns Blob implementations, ERP DTOs, mapping, configured authentication and the HttpClientFactory client. API DTOs, EF entities and canonical records change independently.
2. Run a configurable local delivery processor in the existing host. Reconcile committed manifests to conditional Azurite delivery records. [Recovery](../workflows/erp-delivery.md) covers the gap between writes. There is no distributed transaction or exactly-once HTTP guarantee.
3. A separate ASP.NET Core .NET 10 mock ERP owns its EF Core 10 SQLite file and [transactional receipt](../erp-database-design.md). AEIH communicates through the [versioned REST contract](../erp-api-contracts.md). Only the ERP writes its tables.
4. React and TypeScript use authorised AEIH operations endpoints under `/api/v1`. AEIH reads ERP inventory via HTTP and reads run evidence from private storage. Return ingestion and delivery separately. Restrict partner data, raw inspection and retry actions at the backend. Keep credentials there. No caller-provided destination URLs.

## Consequences

The dashboard may show successful ingestion before confirmation. A local processor needs a running host and startup recovery. UUID lookup and paged history need a query path because manifests are named by partner and key hash. Start with bounded reads and measure before building a rebuildable index. Reject inline ERP calls inside the ingestion lease, direct cross-application database writes and new brokers for this sprint. Azure deployment stays paused.
