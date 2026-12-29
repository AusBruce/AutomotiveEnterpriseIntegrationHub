import { run } from './supplierFixtures'

const outcomes = [
  ['succeeded','confirmation_unknown'], ['partially_succeeded','delivered'], ['succeeded','retry_pending'],
  ['failed','not_applicable'], ['succeeded','pending'], ['succeeded','no_items'],
  ['succeeded','failed_permanent'], ['succeeded','delivered'], ['succeeded','delivered'], ['succeeded','delivered'],
] as const

export const mixed = {
  readAtUtc:'2026-12-29T08:42:20Z', totalRuns:128,
  ingestionCounts:{ succeeded:112, partially_succeeded:10, failed:5, in_progress:1 },
  deliveryCounts:{ delivered:96, no_items:8, pending:6, in_progress:2, retry_pending:4,
    confirmation_unknown:3, failed_permanent:2, not_recorded:1, not_applicable:6 },
  lastSuccessfulObservationUtc:'2026-12-29T08:41:07.1234567Z', lastReceiptCompletedAtUtc:'2026-12-29T08:37:52Z',
  recentRuns:outcomes.map(([ingestionStatus,deliveryState],i)=>({
    ...run, partnerCode:i%2?'oem-b':'oem-a', syncId:crypto.randomUUID(), correlationId:crypto.randomUUID(),
    deliveryId:deliveryState==='not_applicable'?null:crypto.randomUUID(), ingestionStatus, ingestionCode:ingestionStatus,
    deliveryState, acceptedAtUtc:'2026-12-29T08:'+String(41-i*4).padStart(2,'0')+':00Z',
    counts:ingestionStatus==='failed'?null:ingestionStatus==='partially_succeeded'?run.counts:
      {received:2,accepted:deliveryState==='no_items'?0:2,filtered:deliveryState==='no_items'?2:0,rejected:0},
  })),
}

const zeros = (map:object) => Object.fromEntries(Object.keys(map).map(k=>[k,0]))
export const emptyOverview = { ...mixed,totalRuns:0,recentRuns:[],ingestionCounts:zeros(mixed.ingestionCounts),
  deliveryCounts:zeros(mixed.deliveryCounts),lastSuccessfulObservationUtc:null,lastReceiptCompletedAtUtc:null }
