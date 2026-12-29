import { z } from 'zod'
import { RequestError as SupplierError, send } from './operationRequest'
import { partner, integer } from './inventoryParams'
import { filters, supplierPath, version, type Filters } from './supplierParams'
import { balanced, counts, id, identity, instant, outcome } from './runParams'
export { SupplierError }
export { supplierFilters } from './supplierParams'

const summary = z.strictObject({
  ...identity, status: z.enum(['succeeded', 'partially_succeeded']), ...counts.shape,
}).refine(c => balanced(c) && (c.status === 'partially_succeeded'
  ? c.rejected > 0 && c.received > c.rejected : c.rejected === 0))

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
