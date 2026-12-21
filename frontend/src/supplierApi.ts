import { z } from 'zod'
import { partner, integer } from './inventoryParams'
import { localAccess, OperationsError, instant } from './operations'
import { filters, supplierPath, version, type Filters } from './supplierParams'
export { supplierFilters } from './supplierParams'

const id = z.guid().refine(value => value !== '00000000-0000-0000-0000-000000000000')
const counts = z.strictObject({ received: integer, accepted: integer, filtered: integer, rejected: integer })
const balanced = (c: z.infer<typeof counts>) => c.received === c.accepted + c.filtered + c.rejected
const identity = { partnerCode: partner, syncId: id, correlationId: z.guid() }
const summary = z.strictObject({
  ...identity, status: z.enum(['succeeded', 'partially_succeeded']), ...counts.shape,
}).refine(c => balanced(c) && (c.status === 'partially_succeeded'
  ? c.rejected > 0 && c.received > c.rejected : c.rejected === 0))

const outcome = z.strictObject({
  ...identity, acceptedAtUtc: instant, observedAtUtc: instant.nullable(),
  ingestionStatus: z.enum(['succeeded', 'partially_succeeded', 'failed']),
  ingestionCode: z.string().nullable(), counts: counts.refine(balanced).nullable(),
  deliveryId: id.nullable(), quarantined: z.boolean(),
  deliveryState: z.enum(['not_recorded', 'not_applicable', 'pending', 'in_progress', 'retry_pending',
    'confirmation_unknown', 'failed_permanent', 'no_items', 'delivered']),
}).refine(r => (r.deliveryId === null) === ['not_recorded', 'not_applicable'].includes(r.deliveryState))

const setting = z.strictObject({
  partnerCode: partner, version, enabled: z.boolean(), updatedAtUtc: instant.nullable(),
})
const supplier = z.strictObject({
  partnerCode: partner, displayName: z.string().trim().min(1).max(128), setting, lastOutcome: outcome.nullable(),
}).refine(s => s.partnerCode === s.setting.partnerCode &&
  (!s.lastOutcome || s.lastOutcome.partnerCode === s.partnerCode))
export type Supplier = z.infer<typeof supplier>

// Both registered suppliers fit in the default page. Reject truncated or duplicated results.
const page = z.strictObject({
  items: z.array(supplier).max(partner.options.length), page: z.literal(1), pageSize: z.literal(25),
  totalCount: integer, totalPages: integer,
}).refine(p => p.totalCount === p.items.length && p.totalPages === (p.totalCount ? 1 : 0) &&
  new Set(p.items.map(s => s.partnerCode)).size === p.totalCount)

const problem = z.object({ code: z.string(), correlationId: z.guid(), syncId: id.optional() })

export class SupplierError extends OperationsError {
  readonly retryAt: number
  constructor(readonly status: number, readonly code = '', readonly delay = 0, readonly syncId?: string) {
    super(status === 401 ? 'auth' : status === 403 ? 'denied' : status === 400 ? 'input' :
      status === 200 ? 'invalid' : 'unavailable')
    this.retryAt = delay ? Date.now() + delay * 1000 : 0
  }
}

async function send(url: string, options: RequestInit) {
  if (!localAccess(import.meta.env.DEV, location.origin)) throw new OperationsError('disabled')
  const correlation = crypto.randomUUID()
  const headers = new Headers(options.headers)
  headers.set('Accept', 'application/json')
  headers.set('X-Correlation-ID', correlation)
  if (options.body) headers.set('Content-Type', 'application/json')
  let response: Response
  try {
    response = await fetch(url, { ...options, headers, redirect: 'error', credentials: 'omit', cache: 'no-store' })
  } catch {
    throw new SupplierError(0)
  }
  const echo = response.headers.get('X-Correlation-ID')
  const json = response.headers.get('Content-Type')?.split(';')[0]?.trim().toLowerCase() === 'application/json'
  const body: unknown = json ? await response.json().catch(() => null) : null
  if (response.status !== 200) {
    const error = problem.safeParse(body).data
    const hint = response.headers.get('Retry-After') ?? ''
    const delay = /^\d{1,9}$/.test(hint) && [409, 429, 503].includes(response.status) ? Number(hint) : 0
    const verified = error && error.correlationId === echo ? error : undefined
    throw new SupplierError(response.status, verified?.code, delay, verified?.syncId)
  }
  // A replay returns the original correlation, verified against the summary below.
  if (options.method !== 'POST' && echo !== correlation) throw new SupplierError(200)
  return { body, echo, etag: response.headers.get('ETag') }
}

export async function suppliers(input: Filters, signal: AbortSignal) {
  const args = filters.parse(input)
  const query = new URLSearchParams()
  if (args.partnerCode) query.set('partnerCode', args.partnerCode)
  if (args.search) query.set('search', args.search)
  const { body } = await send(supplierPath + (query.size ? '?' + query : ''), { method: 'GET', signal })
  const data = page.safeParse(body).data
  if (!data || (args.partnerCode && data.items.some(s => s.partnerCode !== args.partnerCode)))
    throw new SupplierError(200)
  return data
}

export async function syncSupplier(code: string, key: string) {
  const { body, echo } = await send('/api/v1/inventory/' + partner.parse(code) + '/sync', {
    method: 'POST', body: '{}', headers: { 'Idempotency-Key': z.uuidv4().parse(key) },
  })
  const result = summary.safeParse(body).data
  if (!result || result.partnerCode !== code || result.correlationId !== echo) throw new SupplierError(200)
  return result
}

export async function changeSetting(current: Supplier['setting'], input: unknown) {
  const { partnerCode, version } = setting.parse(current)
  const update = z.strictObject({ enabled: z.boolean() }).parse(input)
  const { body, etag } = await send(supplierPath + '/' + partnerCode + '/settings', {
    method: 'PUT', body: JSON.stringify(update), headers: { 'If-Match': version },
  })
  const result = setting.safeParse(body).data
  if (!result || result.partnerCode !== partnerCode || result.version !== etag || result.enabled !== update.enabled)
    throw new SupplierError(200)
  return result
}
