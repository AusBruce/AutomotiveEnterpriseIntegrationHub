# Requirements

[AEIH-001](backlog.md#aeih-001--establish-the-oem-integration-platform-foundation) establishes the design baseline. [AEIH-002](backlog.md#aeih-002--requirements-engineering-and-api-contracts) verifies the two Mocki response contracts and defines the canonical mapping and API behaviour. Follow-on tickets implement and verify the capabilities below.

| ID | Requirement | Delivery |
| --- | --- | --- |
| R1 | Capture verified JSON from both configured external Mocki HTTPS endpoints and integrate their distinct envelopes. Configure endpoints per environment. | AEIH-002 capture, AEIH-003 integration |
| R2 | Use typed C# adapters and shared validation for canonical inventory. Preserve descriptions and decimal price/currency when supplied. Support partner-specific transformations and filters through the common contract. | AEIH-002 contract, AEIH-003 implementation |
| R3 | Expose `GET /api/health` and `POST /api/v1/inventory/{partnerCode}/sync` through .NET 10 isolated HTTP-triggered Azure Functions. | AEIH-005 |
| R4 | Archive complete, size-bounded upstream success-status response bodies as received, including malformed JSON, before parsing or materialising canonical data. | AEIH-004 |
| R5 | Schedule enabled partners through Logic Apps Consumption. Record per-partner outcomes and continue independent branches when one fails. | AEIH-006 |
| R6 | Define and test handling for duplicates, HTTP 429/500, timeouts, malformed JSON, missing required fields, negative stock, schema changes, storage failures and partial workflow failures. | AEIH-002 contract, AEIH-003–AEIH-006 and AEIH-008 implementation and verification |
| R7 | Protect Azure calls with managed identity and least privilege. Correlate Functions, Storage and Logic Apps activity using Application Insights and Azure Monitor diagnostics. | AEIH-004–AEIH-008 |
| R8 | Define Azure infrastructure with Bicep and automate validation and approved deployments through GitHub Actions with federated identity. | AEIH-007 |

## Operating constraints

- Use synthetic data and configured partner destinations. Reject caller-supplied URLs. Keep raw payloads, tokens, keys and unrestricted blob locations out of responses and telemetry.
- Use cancellable async I/O, bounded retries, and a measured request budget. After a response is lost, callers use the same idempotency key.
- Preserve valid rows when individual rows fail validation. A batch with only invalid rows fails. A genuinely empty source or a valid batch whose rows are all filtered produces an empty result.
- Sprint 1 ends at the committed canonical artifact. [Sprint 2 ERP requirements](erp-requirements.md) extend that boundary through local delivery. API Management and Service Bus remain out of scope.
- Both captured mock feeds lack source timestamps and wire schema versions. Store AEIH's fetch timestamp separately and record the adapter contract revision.
- Confirm production feed ownership, pagination, quantity and price semantics, rate limits, schedule, retention and alert thresholds before enabling production runs. The architecture and workflows specify proposed starting values where needed.
