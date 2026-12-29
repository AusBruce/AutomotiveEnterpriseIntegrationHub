import { queryOptions } from '@tanstack/react-query'
import { z } from 'zod'
import { integer, partner } from './inventoryParams'
import { instant, run } from './runParams'
import { send, RequestError } from './operationRequest'

const overview = z.strictObject({
  readAtUtc: instant,
  totalRuns: integer,
  ingestionCounts: z.record(run.shape.ingestionStatus, integer),
  deliveryCounts: z.record(run.shape.deliveryState, integer),
  lastSuccessfulObservationUtc: instant.nullable(),
  lastReceiptCompletedAtUtc: instant.nullable(),
  recentRuns: z.array(run).max(10),
}).refine(data => {
  const { totalRuns, ingestionCounts, deliveryCounts, recentRuns } = data
  const total = (counts: Record<string,number>) => Object.values(counts).reduce((sum,n)=>sum+n,0)
  if (total(ingestionCounts) !== totalRuns || total(deliveryCounts) !== totalRuns ||
      recentRuns.length > totalRuns || (!totalRuns && (data.lastSuccessfulObservationUtc || data.lastReceiptCompletedAtUtc)) ||
      new Set(recentRuns.map(r=>r.partnerCode+r.syncId)).size !== recentRuns.length) return false
  // Recent work is only a sample. No status can appear more often than in the full aggregate.
  const ingestion = {...ingestionCounts}
  const delivery = {...deliveryCounts}
  return recentRuns.every(r=>--ingestion[r.ingestionStatus] >= 0 && --delivery[r.deliveryState] >= 0)
})

export type Overview = z.infer<typeof overview>

export function overviewQuery(scope:string, partnerCode?:string) {
  const filter = partnerCode ? { partnerCode:partner.parse(partnerCode) } : {}
  return queryOptions({
    queryKey: ['operations','v1',scope,'overview',filter] as const,
    staleTime: 15_000,
    retry: false,
    queryFn: async ({signal})=>{
      const path = '/api/v1/operations/overview' + (partnerCode ? '?partnerCode='+partnerCode : '')
      const {body} = await send(path,{method:'GET',signal:AbortSignal.any([signal,AbortSignal.timeout(11000)])})
      const data = overview.safeParse(body).data
      if (!data || (partnerCode && data.recentRuns.some(r=>r.partnerCode !== partnerCode)))
        throw new RequestError(200)
      return data
    },
  })
}
