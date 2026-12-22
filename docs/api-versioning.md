# API compatibility and release policy

The [AEIH baseline](openapi/aeih-v1.json) records the two existing handlers at `dd4bc6c`. The [mock ERP contract](openapi/mock-erp-v1.json) is a separate design. Each document describes one host. Its info.version identifies a document revision. Neither file asserts deployment.

## Public boundary

Keep `GET /api/health` as the existing authenticated liveness exception. Preserve `POST /api/v1/inventory/{partnerCode}/sync`, its empty JSON request, headers, permissions, replay IDs, retry hints, counts, codes and error shapes per [Sprint 1](api-contracts.md). A 200 confirms ingestion. Do not append ERP options to the empty object or redefine success. The baseline includes platform 429 semantics without implying an application rate limiter.

Introduce ERP and operations resources under `/api/v1`. The Functions host supplies `/api` once. Use explicit routes and separate HTTP DTO mappings over shared business services. Keep EF entities, domain records and client DTOs private to their respective boundaries. No v2 routes, version header negotiation or new versioning framework in Sprint 2.

New routes and optional filters preserving existing defaults can stay in v1 after compatibility review. Treat removed fields, changed type or nullability, narrower validation, required new inputs, incompatible enums, permissions, ordering, status and idempotency changes as potential breaks. Seek a compatible design first. Require a reviewed major path and migration plan if a break is unavoidable.

## Contract gates and retirement

- AEIH-009H and AEIH-012 compare each candidate OpenAPI document against its last approved revision. Flag removed operations, required inputs, security changes, narrowed schemas and response regressions. Include a deliberately broken test copy to prove detection. Review any baseline replacement.
- Test running HTTP routes with local dependencies. Cover legacy health, sync validation, authorisation, success and partial responses, concurrent 409, Retry-After, original IDs and safe errors. Exercise ERP validation, query paging, exact receipt replay, failure recovery and dashboard compatibility. Schema comparison alone cannot check business behaviour.
- Before deprecating, record the owner, consumer inventory, reason, replacement, notice date, agreed support window and earliest removal date. Mark deprecated operations in OpenAPI. Publish a changelog and migration guide with request, response and error examples, rollout and rollback. Notify consumers, test coexistence, track adoption and verify migration before explicit removal approval. No Sprint 1 API is deprecated here.

## Release management

Use application MAJOR.MINOR.PATCH for incompatible public changes, compatible features and compatible fixes respectively. A release such as v1.1.0 can still serve /api/v1. Version canonical artifacts, adapter mappings and EF Core migrations independently. A schema migration alone does not require a route change.

Local rehearsal versions use `0.0.0-rehearsal.g<12-hex-prefix>` and a full commit ID in the [manifest](deployment.md#local-release-rehearsal). These identify internal test bundles only. Never promote an unverified revision or overwrite a verified rollback bundle. Rehearsal success grants no release or deployment authority.

No tags appeared in the reviewed local history. Target **v1.0.0** only after Sprint 2 acceptance, contract checks, migration tests and release approval. Recheck remote tags and published releases, record the accepted commit and never overwrite a tag. Publishing or tagging requires separate approval. Azure deployment remains paused.
