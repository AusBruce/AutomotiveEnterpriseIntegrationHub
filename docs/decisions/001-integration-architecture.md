# ADR 001 — Integration architecture

**Status** Proposed in AEIH-001 and refined in AEIH-002 using the verified mock contracts.

## Context

Two external OEMs expose different JSON contracts. The platform needs one operator and scheduler API, repeatable onboarding, traceability to original input and recovery when a subset of work fails.

## Decision

Use Azure Functions v4 with .NET 10 isolated HTTP handlers, typed C# adapters and an Azure-independent canonical model. Use Logic Apps Consumption for schedules, fan-out, exception scopes and notification routing. Archive OEM responses in Blob Storage before parsing. Use conditional blob writes and a run lease for idempotency and recovery, and persist a terminal manifest for each completed request. Use managed identities for Azure runtime access and Application Insights and Azure Monitor for diagnostics. Deliver infrastructure with Bicep and GitHub Actions using federated authentication.

Start with bounded synchronous full snapshots and durable artifacts. API Management and Service Bus are later decisions. See the [architecture](../architecture.md) and [API contracts](../api-contracts.md).

Keep the canonical schema version independent of the OEM contracts. Both mock feeds lack a wire version and source update time. Record the adapter revision and the AEIH observation time as run metadata, keep the source timestamp nullable, and validate the envelope identity before mapping rows. Capture descriptive and price fields without deriving a new stock or pricing measure.

## Options considered

- **Map OEM payloads in Logic Apps.** This would place partner validation and schema rules inside workflow expressions, making versioned C# tests and reuse harder.
- **Schedule everything in Functions.** This would require building equivalent workflow visibility and per-partner recovery controls in code.
- **Queue sync work immediately.** This would decouple long-running jobs from HTTP, and would require a queue, completion lookup and additional operational controls. Revisit if real sizes or execution times exceed the synchronous budget.

## Consequences

Workflows can change schedules without recoding partner business rules. Durable recovery depends on correctness of conditional writes, leases and the run state machine. The v1 API must enforce size and time limits. If Blob Storage is unavailable after a fetch, retention of that exact response cannot be guaranteed until a durable write succeeds. Identity compatibility, schedule behavior and mock limits require development smoke testing.
