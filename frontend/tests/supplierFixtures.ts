export const code = 'oem-a'
export const setting = { partnerCode: code, enabled: true, version: '"v1"', updatedAtUtc: null } as const
export const supplier = { partnerCode: code, displayName: 'Manufacturer A', setting, lastOutcome: null }
export const list = { items: [supplier], page: 1, pageSize: 25, totalCount: 1, totalPages: 1 }
export const counts = { received: 3, accepted: 2, filtered: 0, rejected: 1 }
export const summary = { partnerCode: code, syncId: crypto.randomUUID(), correlationId: crypto.randomUUID(),
  status: 'partially_succeeded', ...counts }
export const run = {
  partnerCode: code, syncId: summary.syncId, correlationId: summary.correlationId,
  acceptedAtUtc: '2026-12-19T01:00:00Z', observedAtUtc: null, counts,
  ingestionStatus: summary.status, ingestionCode: summary.status,
  deliveryId: crypto.randomUUID(), deliveryState: 'confirmation_unknown', quarantined: false,
}
