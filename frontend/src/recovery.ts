import { queryOptions, type QueryClient } from '@tanstack/react-query'
import { z } from 'zod'
import { delivery } from './detailApi'
import { integer, partner } from './inventoryParams'
import { RequestError, send } from './operationRequest'
import { id, instant, run } from './runParams'

export type Delivery = z.infer<typeof delivery>
export type Row = z.infer<typeof run>
const intent = z.strictObject({ actionId: z.uuidv4(), expectedAttempt: integer.min(1) })
const grant = intent.extend({ partnerCode: partner, syncId: id, deliveryId: id,
  grantedAtUtc: instant, outcome: z.literal('granted') })

function path(row: Row | Delivery, suffix = '') {
  return '/api/v1/operations/deliveries/' + id.parse(row.deliveryId) + suffix +
    '?partnerCode=' + partner.parse(row.partnerCode)
}

export function deliveryQuery(scope: string, row: Row) {
  return queryOptions({
    queryKey: ['operations', 'v1', scope, 'delivery', row.partnerCode, row.deliveryId, row.syncId] as const,
    staleTime: 0,
    queryFn: async ({ signal, client, queryKey }) => {
      const previous = client.getQueryData<Delivery>(queryKey)
      const { body } = await send(path(row), { method:'GET', signal:AbortSignal.any([signal, AbortSignal.timeout(11000)]) })
      const d = delivery.safeParse(body).data
      if (!d || d.partnerCode !== row.partnerCode || d.syncId !== row.syncId ||
        d.correlationId !== row.correlationId || d.deliveryId !== row.deliveryId ||
        (previous?.payloadHash && previous.payloadHash !== d.payloadHash) ||
        (previous && d.attempt < previous.attempt) ||
        ['not_recorded','not_applicable'].includes(d.deliveryState) ||
        (d.deliveryState === 'delivered'
          ? !d.payloadHash || !d.receiptSummary || d.receiptSummary.received !== row.counts?.accepted
          : d.receiptSummary !== null)) throw new RequestError(200)
      return d
    },
  })
}

// Only screen out known blockers. The server checks the lease, role, enrollment and circuit.
export function blocker(d: Delivery) {
  if (d.quarantined) return 'Quarantined'
  switch (d.deliveryState) {
    case 'pending': return 'Awaiting processing'
    case 'in_progress': return 'Busy'
    case 'failed_permanent': return 'Permanent failure'
    case 'no_items': return 'No items'
    case 'delivered': return 'Delivery confirmed'
    case 'retry_pending':
    case 'confirmation_unknown':
      if (d.autoEnabled) return 'Automatic recovery'
      if (d.automaticCycles !== 3 || !d.attempt || !d.payloadHash) return 'Recovery unavailable'
      if (!d.nextEligibleAtUtc) return 'Timing unavailable'
      return Date.parse(d.nextEligibleAtUtc) > Date.now() ? 'Waiting until due' : null
    default: return 'Recovery unavailable'
  }
}

export function blocksSubmission(error: unknown) {
  return error instanceof RequestError && ([401,403,404].includes(error.status) ||
    ['invalid_evidence','action_conflict'].includes(error.code) || error.retryAt > Date.now())
}

export function feedback(error: unknown) {
  if (error instanceof RequestError) {
    if (error.status === 401) return 'Authentication required. Sign in again.'
    if (error.status === 403) return 'Access denied. Check your partner permissions.'
    if (error.status === 404) return 'Delivery unavailable. Refresh the list.'
    if (error.code === 'invalid_evidence') return 'Evidence integrity check failed. Contact support.'
    if (error.code === 'recovery_busy') return 'Recovery busy. Refresh after the current operation finishes.'
    if (error.code === 'stale_attempt') return 'Attempt changed. Review the latest delivery.'
    if (error.code === 'action_conflict') return 'Action conflict. Check the audit record with support.'
    if (error.code === 'recovery_ineligible') return 'Recovery unavailable. Refresh and check eligibility.'
    if (error.status === 429) return 'Rate limited. Wait before refreshing.'
    if (error.status >= 400 && error.status < 500) return 'Request rejected. Check the delivery and refresh.'
  }
  return null
}

export async function refreshRelated(cache: QueryClient, scope: string, row: Row, stock: boolean) {
  const prefix = ['operations','v1',scope]
  await Promise.all([
    cache.invalidateQueries({ queryKey:['run-detail',scope,row.partnerCode,row.syncId] }),
    cache.invalidateQueries({ queryKey:['inspection',scope,row.partnerCode,row.syncId] }),
    cache.invalidateQueries({ queryKey:prefix, predicate:({queryKey}) => {
      const filter = queryKey[4] as {partnerCode?:string} | undefined
      return ['runs','overview','suppliers',...(stock ? ['supplier-inventory'] : [])].includes(String(queryKey[3])) &&
        (!filter?.partnerCode || filter.partnerCode === row.partnerCode)
    }}),
  ])
}

// Persist only the intent, never credentials or delivery content. A reload after a lost
// acknowledgement must reuse this UUID until the cumulative attempt advances.
function intentKey(scope: string, d: Delivery) {
  return JSON.stringify(['aeih','v1',scope,d.partnerCode,d.deliveryId,'recovery'])
}

export function unresolved(scope: string, d: Delivery) {
  const value = sessionStorage.getItem(intentKey(scope,d))
  if (value === null) return null
  const saved = intent.parse(JSON.parse(value))
  if (saved.expectedAttempt > d.attempt) throw new Error('Stale delivery')
  return saved.expectedAttempt === d.attempt ? saved : null
}

export async function recover(cache: QueryClient, scope: string, row: Row, d: Delivery) {
  const options = deliveryQuery(scope,row)
  if (blocker(d) || cache.getQueryData(options.queryKey) !== d) throw new RequestError(409,'stale_attempt')
  const saved = unresolved(scope,d)
  const request = saved ?? intent.parse({actionId:crypto.randomUUID(),expectedAttempt:d.attempt})
  const key = intentKey(scope,d)
  sessionStorage.setItem(key,JSON.stringify(request))
  let uncertain = true
  let rejected = false
  try {
    const {body,echo} = await send(path(d,'/recoveries'), {
      method:'POST',body:JSON.stringify(request),signal:AbortSignal.timeout(31000),
    })
    const result = grant.safeParse(body).data
    if (!echo || !result || result.actionId !== request.actionId || result.expectedAttempt !== request.expectedAttempt ||
      result.partnerCode !== d.partnerCode || result.deliveryId !== d.deliveryId || result.syncId !== d.syncId)
      throw new RequestError(200)
    uncertain = false
  } catch (error) {
    if (error instanceof RequestError && error.status >= 400 && error.status < 500 &&
        !['recovery_busy','action_conflict'].includes(error.code)) {
      rejected = true
      uncertain = false
    }
    throw error
  } finally {
    await cache.cancelQueries({queryKey:options.queryKey})
    const latest = await cache.fetchQuery(options).catch(() => undefined)
    const resolved = (rejected && !saved) || (latest && latest.attempt > request.expectedAttempt)
    if (resolved && sessionStorage.getItem(key) === JSON.stringify(request))
      sessionStorage.removeItem(key)
    await refreshRelated(cache,scope,row,!latest || !!latest.receiptSummary || uncertain || latest.deliveryState === 'in_progress')
  }
}
