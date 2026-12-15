# Partner customisation

The two examples below define proposed synthetic mock contracts. Host them as two distinct external HTTPS APIs through a provider selected under AEIH-003. The names and payload values are illustrative.

## OEM A

```json
{
  "version": 1,
  "stock": [
    {
      "partNumber": "00042",
      "warehouse": "MEL-01",
      "onHand": 12,
      "reserved": 4,
      "updatedUtc": "2026-12-01T04:00:00Z"
    }
  ]
}
```

Validate `onHand` and `reserved` as nonnegative integers and reject rows with reservations greater than stock. Derive `availableQuantity` as `onHand - reserved`, preserve the part number string, and map `warehouse` to the canonical location. Apply an enabled-warehouse allowlist after validation. The example produces eight available units when `MEL-01` is enabled.

## OEM B

```json
{
  "feedVersion": "v1",
  "data": {
    "items": [
      {
        "item": { "code": "B-42" },
        "facility": "VIC",
        "availability": { "sellableUnits": 7, "state": "ACTIVE" },
        "modifiedAt": "2026-12-01T15:00:00+11:00"
      }
    ]
  }
}
```

Map `item.code` to SKU, map `facility` to a canonical location using a configured lookup, take `sellableUnits` as available quantity, and normalize `modifiedAt` to UTC. Reject an unmapped facility or unrecognized state. Filter recognized inactive rows after validation. The example can map `VIC` to `MEL-02` and yields seven available units.

## Change control

Register adapters by partner code through dependency injection. Use typed, startup-validated settings for supported schema versions, endpoint, filter and location mapping. Pin the adapter and rules revision in the run record so a resumed attempt cannot silently apply a different policy. If a pinned revision is unavailable, stop recovery and escalate for an approved replay.

Logic Apps may vary the schedule, enabled partner list and notification route through deployment configuration. Keep mapping and filtering in C# and keep both partners on the [standard API](../api-contracts.md). Add fixtures for each approved source version. On drift, archive the response, classify the failure, and review with the OEM before widening compatibility. See the [onboarding checklist](../onboarding-new-oem.md).
