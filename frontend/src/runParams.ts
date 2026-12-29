import { z } from 'zod'
import { integer, paging, partner } from './inventoryParams.ts'

export const instant = z.iso.datetime().regex(/T\d\d:\d\d:\d\d(?:\.\d{1,7})?Z$/)
const bound = instant.refine(value => !value.startsWith('0000'))
export const id = z.guid().refine(value => value !== '00000000-0000-0000-0000-000000000000')
export const counts = z.strictObject({ received: integer, accepted: integer, filtered: integer, rejected: integer })
export const balanced = (c: z.infer<typeof counts>) => c.received === c.accepted + c.filtered + c.rejected
export const identity = { partnerCode: partner, syncId: id, correlationId: z.guid() }
export const run = z.strictObject({
  ...identity, acceptedAtUtc: bound, observedAtUtc: bound.nullable(),
  ingestionStatus: z.enum(['succeeded', 'partially_succeeded', 'failed', 'in_progress']),
  ingestionCode: z.string().nullable(), counts: counts.refine(balanced).nullable(),
  deliveryId: id.nullable(), quarantined: z.boolean(),
  deliveryState: z.enum(['not_recorded', 'not_applicable', 'pending', 'in_progress', 'retry_pending',
    'confirmation_unknown', 'failed_permanent', 'no_items', 'delivered']),
}).refine(r => (r.deliveryId === null) === ['not_recorded', 'not_applicable'].includes(r.deliveryState))

export const outcome = run.refine(r => r.ingestionStatus !== 'in_progress')
export const runsPath = '/api/v1/operations/runs'

// Fixed-width ISO keys preserve all seven fractional digits, including equivalent trailing zeros.
export function utcKey(value: string) {
  return value.slice(0, 19) + value.slice(20, -1).padEnd(7, '0')
}

const filters = z.strictObject({
  partnerCode: partner.optional(), fromUtc: bound.optional(), toUtc: bound.optional(),
  ingestionStatus: run.shape.ingestionStatus.optional(), deliveryState: run.shape.deliveryState.optional(),
  sort: z.literal('acceptedAtUtc').default('acceptedAtUtc'),
  direction: z.enum(['asc', 'desc']).default('desc'),
  page: paging.page.default(1), pageSize: paging.pageSize.default(25),
}).refine(p => !p.fromUtc || !p.toUtc || utcKey(p.fromUtc) < utcKey(p.toUtc))
export type RunParams = z.infer<typeof filters>

export function readRuns(query: URLSearchParams) {
  const fields = new Map<string, string | number>()
  for (const [key, value] of query) {
    if (fields.has(key) || !Object.hasOwn(filters.shape, key)) return null
    if (key === 'page' || key === 'pageSize') {
      if (!/^[0-9]+$/.test(value)) return null
      fields.set(key, Number(value))
    } else fields.set(key, key === 'partnerCode' ? value.toLowerCase() : value)
  }
  return filters.safeParse(Object.fromEntries(fields)).data ?? null
}

export function serializeRuns(params: RunParams) {
  return new URLSearchParams(Object.entries(params).map(([key, value]) => [key, String(value)]))
}
