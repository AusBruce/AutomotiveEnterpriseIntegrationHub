# Partner customisation

The [API mapping contract](../api-contracts.md#oem-field-mapping) is based on live captures from both external Mocki feeds. Adapters receive the selected partner configuration, verify the envelope identity, map rows and report validation errors. Run shared canonical validation and duplicate detection before applying partner policy.

| Partner | Adapter responsibility | Proposed filter example |
| --- | --- | --- |
| `oem-a` | Read `manufacturer` and `inventory[]`. Map the flat stock, warehouse and price fields. | An allowlist of `MEL` retains `BRK-001` and filters `FLT-002` at `SYD`. |
| `oem-b` | Read `supplierCode` and `products[]`. Unpack `availability` and `pricing` and normalize location and currency. | An allowlist of `BNE` retains `BRK-001` and filters `FLT-002` at `MEL`. |

The fixtures contain neither reservation counts nor product activity flags. Use the reported quantity directly and keep both rows per feed when no filter is configured. Treat the sample allowlists as test scenarios. Confirm the partner policy before enabling filters in an environment. Keep a row's rejection distinct from a deliberate filter result. Preserve zero-stock rows unless a separately approved rule explicitly filters them.

## Configuration and change control

Register adapters by partner code through dependency injection. Validate configured HTTPS endpoint, expected source identity, adapter revision and optional filters at startup. Pin the adapter and rules revision in the run record so a resumed attempt can apply the same mapping. If a pinned revision is unavailable, stop recovery and escalate for an approved replay.

Logic Apps sets schedules, partner enablement and notification routing. Keep source interpretation and filtering in C# and route both OEMs through the standard API. Keep approved capture fixtures under `mocks/<partnerCode>/`. Add separate synthetic variants for errors and breaking changes. Unknown additive fields are tolerated. If the source changes a required field, type or unit, preserve the archive, review the mapping with the OEM and release a compatible adapter revision. See the [onboarding checklist](../onboarding-new-oem.md).
