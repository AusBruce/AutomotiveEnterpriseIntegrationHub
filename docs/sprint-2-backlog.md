# Sprint 2 — End-to-End ERP Integration and Inventory Dashboard

[Foundation backlog](backlog.md) retains AEIH-001–008. **AEIH-009A is in Technical Lead review.** All other entries below are planned, unstarted and outside this ticket. Dependency cells abbreviate the AEIH prefix. The local MVP uses synthetic data and Azurite. Keep cloud rollout paused and Service Bus out of scope.

## AEIH-009 — End-to-end ERP integration

| Ticket | Depends on | Acceptance evidence |
| --- | --- | --- |
| AEIH-009A Requirements and contracts | 002, 004 and 005 local capabilities | Review [business cases](erp-requirements.md), [HTTP definitions and sample exchange](erp-api-contracts.md), [schema](erp-database-design.md), [ADR](decisions/002-erp-delivery-architecture.md), [recovery](workflows/erp-delivery.md) and [two OpenAPI baselines and lifecycle](api-versioning.md). No implementation. |
| AEIH-009B Mock ERP foundation | 009A approval | .NET 10 project in AEIH.sln, EF Core 10 file-backed SQLite, named initial migration, all three tables and constraints, local synthetic suppliers, auth configuration and OpenAPI. Fresh startup and restart tests prove persistence. |
| AEIH-009C Transactional inventory | 009B | Implement all five contracted paths. Prove 30 → 50 by GET after restart, exact prices, absent fields, zero, SKU case, duplicate rejection, stale and equal conflicts, on-hand isolation, concurrent replay and atomic rollback. |
| AEIH-009D Verified snapshot reader | 004, 009A | Unit and Azurite tests return committed items with original times, reject corrupt schema, identity, counts, checksums, raw linkage and provisional artifacts. |
| AEIH-009E ERP adapter | 009A, 009C, 009D | Map typed DTOs. Configure HttpClientFactory, destination auth, cancellation, correlation, stable request bytes and safe logging. Reject invalid receipts in stub tests. |
| AEIH-009F Durable processor | 009D, 009E | Independent states, conditional ownership, eligible partial and no-items processing, interrupted claim recovery and discovery of missing delivery records. No OEM refetch or sync contract change. |
| AEIH-009G ERP recovery | 009F | Verify bounded attempts, Retry-After, uncertain commit reconciliation, exhausted budgets, permanent refusal and safe recovery after outage. |
| AEIH-009H Backend acceptance | 009G | Run both HTTP stubs through Azurite and ERP HTTP to real SQLite. Verify four identities, quantity update, replay, outage recovery and contract regression gates offline. |
| AEIH-009I Operations queries | 009F | Provide authorised v1 overview, supplier settings, ERP inventory, run and delivery lookup, paged search, inspection, reconciliation and eligible retry. Test partner isolation and denied reads. |

### Entry criteria for AEIH-009B

Obtain Technical Lead approval of this design and the field bounds, credential model and price encoding. Confirm a local .NET 10 SDK, compatible EF Core 10 SQLite provider, design tools and package restore access. The kickoff cache inventory found only older SQLite providers. Plan a writable ignored database location, test-specific temporary files, synthetic suppliers and a local HTTPS service configuration. Keep existing csproj names and public routes. Start with failing migration, constraint and restart tests. No Azure resource, workflow or React prerequisite.

## AEIH-010 — Engineering maintenance

Depends on Sprint 1. Isolate scaffold removal and documentation refresh from feature commits. Review package alignment, measure coverage and add running-host tests while preserving meaningful regressions.

## AEIH-011 — React operations dashboard

| Ticket | Depends on | Acceptance evidence |
| --- | --- | --- |
| AEIH-011A React and TypeScript foundation | 009A | Vite, routing, shared v1 client, query cache, validated responses, layout and frontend tests without service credentials. |
| AEIH-011B Supplier inventory | 011A, 009C, 009I | Real persisted 30 → 50, SKU/description search, supplier/warehouse filters, server-side sort and paging, loading, empty, success and error states. |
| AEIH-011C Supplier management | 011A, 009I | Show registered suppliers and last outcomes. Authorise manual sync with stable keys and prevent duplicate submission. Validate approved enablement and filters. |
| AEIH-011D Run history | 011A, 009I | Page real runs by supplier, date and status with separate ingestion and delivery results and detail navigation. |
| AEIH-011E Run details | 011D | Show IDs, timeline, counts, rejections, attempts and receipt. Protect payloads and render malformed text safely. |
| AEIH-011F Failed deliveries | 011A, 009G, 009I | Explain uncertain and failed states, enforce retry eligibility, prevent double clicks and refresh original delivery. |
| AEIH-011G Overview | 011B, 011D, 011F | Show actual metrics, pending and failed work, freshness and recent activity with accessible refresh and navigation. |

## AEIH-012 — Full-stack acceptance and local readiness

Depends on AEIH-009H and AEIH-011A–G. Document local startup. Demonstrate browser-triggered sync, archive evidence, SQLite and React 30 → 50, duplicates, protected access, failure and retry. Record passing backend, Azurite, migration, contract and browser test evidence before recommending release. Treat optional enhancements in [requirements](erp-requirements.md#beyond-the-mvp) separately.
