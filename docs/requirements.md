# Requirements

[AEIH-001](backlog.md#aeih-001--establish-the-oem-integration-platform-foundation) establishes the design baseline. Follow-on tickets implement and verify the capabilities below.

| ID | Requirement | Delivery |
| --- | --- | --- |
| R1 | Integrate two independently reachable, externally hosted synthetic OEM REST APIs with different JSON schemas. Configure their HTTPS endpoints per environment. | AEIH-003 |
| R2 | Use typed C# adapters and shared validation for canonical inventory. Support partner-specific transformations and filters without changing the public contract. | AEIH-002, AEIH-003 |
| R3 | Expose `GET /api/health` and `POST /api/v1/inventory/{partnerCode}/sync` through .NET 10 isolated HTTP-triggered Azure Functions. | AEIH-005 |
| R4 | Archive complete, size-bounded upstream success-status response bodies as received, including malformed JSON, before parsing or materialising canonical data. | AEIH-004 |
| R5 | Schedule enabled partners through Logic Apps Consumption. Record per-partner outcomes and continue independent branches when one fails. | AEIH-006 |
| R6 | Handle duplicates, HTTP 429/500, timeouts, malformed JSON, missing required fields, negative stock, schema changes, storage failures and partial workflow failures. | AEIH-002–AEIH-006, AEIH-008 |
| R7 | Protect Azure calls with managed identity and least privilege. Correlate Functions, Storage and Logic Apps activity using Application Insights and Azure Monitor diagnostics. | AEIH-004–AEIH-008 |
| R8 | Define Azure infrastructure with Bicep and automate validation and approved deployments through GitHub Actions with federated identity. | AEIH-007 |

## Operating constraints

- Use synthetic data and configured partner destinations. Reject caller-supplied URLs. Keep raw payloads, tokens, keys and unrestricted blob locations out of responses and telemetry.
- Use cancellable async I/O, bounded retries, and a measured request budget. After a response is lost, callers use the same idempotency key.
- Preserve valid rows when individual rows fail validation. A batch with only invalid rows fails. A genuinely empty source or a valid batch whose rows are all filtered produces an empty result.
- Treat the canonical artifact as the output of this release. Downstream inventory publication, API Management and Service Bus remain outside the foundation.
- Confirm the mock provider, endpoint ownership, feed limits, schedule, retention and alert thresholds before enabling cloud runs. The architecture and workflows specify proposed starting values where needed.
