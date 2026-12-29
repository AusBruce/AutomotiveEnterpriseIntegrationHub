import { run } from './supplierFixtures'
export const receipt = { received: 2, inserted: 0, updated: 0, unchanged: 0, stale: 2, completedAtUtc: run.acceptedAtUtc }
export const detail = { ...run, counts: {received:4,accepted:2,filtered:1,rejected:1}, deliveryState:'delivered',
  ingestionHttpStatus:200, attemptIds:[run.syncId], adapterRevision:'v1', rulesRevision:'v1',
  delivery:{ partnerCode:run.partnerCode, syncId:run.syncId, correlationId:run.correlationId, deliveryId:run.deliveryId,
    deliveryState:'delivered', quarantined:false, attempt:3, postAttempts:1, automaticCycles:1, cycleAttempt:3,
    isLookup:true, startedAtUtc:run.acceptedAtUtc, nextEligibleAtUtc:null, autoEnabled:true, code:null,
    statusCode:200, retryAfterSeconds:null, mappingRevision:'v1',payloadHash:'a'.repeat(64),receiptSummary:receipt,grantCount:0 } }
