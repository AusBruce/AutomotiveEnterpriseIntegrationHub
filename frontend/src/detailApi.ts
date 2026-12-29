import { z } from 'zod'
import { integer, paging, partner } from './inventoryParams'
import { balanced, counts, id, identity, instant, run, runsPath } from './runParams'
import { RequestError, send } from './operationRequest'

export const kinds = ['raw', 'canonical', 'rejections', 'receipt'] as const
export type Kind = typeof kinds[number]
const hash = z.string().regex(/^[0-9a-f]{64}$/)
const code = z.string().regex(/^[a-zA-Z0-9_.-]{1,128}$/)
const receiptFields = { completedAtUtc: instant, received: integer, inserted: integer, updated: integer,
  unchanged: integer, stale: integer }
const summary = z.strictObject(receiptFields).refine(r => r.received === r.inserted + r.updated + r.unchanged + r.stale)
export const delivery = z.strictObject({ ...identity, deliveryId: id, deliveryState: run.shape.deliveryState,
  quarantined:z.boolean(), attempt:integer, postAttempts:integer, automaticCycles:integer, cycleAttempt:integer,
  isLookup:z.boolean(), startedAtUtc:instant.nullable(), nextEligibleAtUtc:instant.nullable(), autoEnabled:z.boolean(),
  code:code.nullable(), statusCode:integer.nullable(), retryAfterSeconds:integer.nullable(), mappingRevision:z.string(),
  payloadHash:hash.nullable(), receiptSummary:summary.nullable(), grantCount:integer })
const detailSchema = run.safeExtend({ ingestionCode:code.nullable(), ingestionHttpStatus:integer.nullable(),
  attemptIds:z.array(id), adapterRevision:z.string(), rulesRevision:z.string(), delivery:delivery.nullable() })
  .refine(r => {
    const d = r.delivery
    if (!d) return r.deliveryId === null
    return d.deliveryId === r.deliveryId && d.syncId === r.syncId && d.partnerCode === r.partnerCode &&
      d.correlationId === r.correlationId && d.deliveryState === r.deliveryState && d.quarantined === r.quarantined &&
      (d.deliveryState === 'delivered' ? !!d.payloadHash && !!d.receiptSummary && d.receiptSummary.received === r.counts?.accepted :
        d.receiptSummary === null)
  })
export type Detail = z.infer<typeof detailSchema>
export async function readDetail(sync:string, partnerCode:string, signal:AbortSignal) {
  const path = runsPath + '/' + id.parse(sync) + '?partnerCode=' + partner.parse(partnerCode)
  const {body} = await send(path,{method:'GET',signal})
  const data = detailSchema.safeParse(body).data
  if (!data || data.syncId !== sync || data.partnerCode !== partnerCode) throw new RequestError(200)
  return data
}

const item = z.strictObject({partnerCode:partner, sku:z.string(), locationCode:z.string(), availableQuantity:integer,
  description:z.string().nullable(), unitPrice:z.number().nonnegative().nullable(), currencyCode:z.string().regex(/^[A-Z]{3}$/).nullable(),
  sourceUpdatedAtUtc:instant.nullable()})
const rejection = z.strictObject({index:integer, wireErrors:z.array(z.strictObject({field:code,code})), validationErrors:z.array(code)})
function page<T extends z.ZodType>(row:T) {
  return z.strictObject({...paging,items:z.array(row).max(25),totalCount:integer,totalPages:integer})
    .refine(p => p.pageSize === 25 && p.totalPages === Math.ceil(p.totalCount/25) &&
      p.items.length === Math.max(0,Math.min(25,p.totalCount-(p.page-1)*25)))
}
const base = {partnerCode:partner,syncId:id,deliveryId:id.nullable()}
const evidence = z.discriminatedUnion('kind',[
  z.strictObject({...base,kind:z.literal('raw'),data:z.strictObject({sha256:hash,byteLength:integer,text:z.string().max(16384),
    truncated:z.boolean(),redacted:z.literal(true)})}),
  z.strictObject({...base,kind:z.literal('canonical'),data:z.strictObject({sha256:hash,observedAtUtc:instant,
    counts:counts.refine(balanced),items:page(item)})}),
  z.strictObject({...base,kind:z.literal('rejections'),data:page(rejection)}),
  z.strictObject({...base,kind:z.literal('receipt'),data:z.strictObject({...identity,deliveryId:id,payloadHash:hash,
    status:z.literal('completed'),...receiptFields})}),
])
export async function readEvidence(r:Detail,kind:Kind,number:number,signal:AbortSignal) {
  const paged = kind === 'canonical' || kind === 'rejections'
  const query = new URLSearchParams({partnerCode:r.partnerCode})
  if (paged) query.set('page',String(paging.page.parse(number)))
  const {body,source} = await send(runsPath+'/'+r.syncId+'/artifacts/'+kind+'?'+query,{method:'GET',signal},512*1024)
  const e = evidence.safeParse(body).data
  if (!e || e.kind !== kind || e.partnerCode !== r.partnerCode || e.syncId !== r.syncId || e.deliveryId !== r.deliveryId)
    throw new RequestError(200)
  if (e.kind === 'canonical' && (e.data.items.page !== number || e.data.items.items.some(i=>i.partnerCode !== r.partnerCode) ||
    e.data.observedAtUtc !== r.observedAtUtc || !r.counts || Object.keys(counts.shape).some(k =>
      e.data.counts[k as keyof typeof counts.shape] !== r.counts?.[k as keyof typeof counts.shape]))) throw new RequestError(200)
  if (e.kind === 'rejections' && e.data.page !== number) throw new RequestError(200)
  if (e.kind === 'receipt') {
    const s = r.delivery?.receiptSummary
    if (!s || e.data.deliveryId !== r.deliveryId || e.data.partnerCode !== r.partnerCode || e.data.syncId !== r.syncId ||
      e.data.correlationId !== r.correlationId || e.data.payloadHash !== r.delivery?.payloadHash ||
      Object.keys(receiptFields).some(k=>e.data[k as keyof typeof receiptFields] !== s[k as keyof typeof receiptFields]))
      throw new RequestError(200)
  }
  // Format original numeric tokens only after validating the complete envelope.
  const preview = e.kind === 'raw' ? formatJson(e.data.text) : formatJson(source!, true)
  return { ...e, preview }
}

function formatJson(source: string, envelope = false): string {
  try {
    const value = JSON.parse(source, (_key: string, value: unknown, context?: {source?: string}) => {
      if (typeof value !== 'number') return value
      const raw = (JSON as JSON & {rawJSON?: (token: string) => unknown}).rawJSON
      if (!context?.source || !raw) throw new Error()
      return raw(context.source)
    })
    return JSON.stringify(envelope ? value.data : value, null, 2)
  } catch {
    // Text fallback also preserves exact decimal values on older browsers.
    return source
  }
}
