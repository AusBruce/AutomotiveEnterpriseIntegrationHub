import { z } from 'zod'

const integer = z.int().min(0).max(2_147_483_647)
const partner = z.enum(['oem-a', 'oem-b'])
const paging = { page: integer.min(1), pageSize: z.int().min(1).max(100) }
const request = z.strictObject({ ...paging, partnerCode: partner.optional() })
export type InventoryRequest = z.infer<typeof request>

const instant = z.iso.datetime().regex(/T\d\d:\d\d:\d\d(?:\.\d{1,7})?Z$/)
const text = (max: number) => z.string().refine(s => s.trim().length > 0 && [...s].length <= max)

// The JSON reviver's source is the original numeric token, before binary rounding.
// Keep it separate from quoted strings and expose only the validated display text.
class PriceToken {
  constructor(readonly source: string) {}

  matches(display: string) {
    const match = /^(\d+)(?:\.(\d+))?(?:[eE]([+-]?\d+))?$/.exec(this.source)
    if (!match || this.source.length > 64 || !/^(0|[1-9]\d{0,28})(\.\d{0,27}[1-9])?$/.test(display)) return false
    const fraction = match[2] ?? ''
    const scale = fraction.length - Number(match[3] ?? 0)
    const digits = BigInt(match[1]! + fraction)
    const places = display.split('.')[1]?.length ?? 0
    const exact = BigInt(display.replace('.', ''))
    if (exact > 79228162514264337593543950335n || Math.abs(scale) > 64) return false
    return digits * 10n ** BigInt(places + Math.max(-scale, 0)) === exact * 10n ** BigInt(Math.max(scale, 0))
  }
}

const item = z.object({
  inventoryId: z.int().positive(),
  partnerCode: partner,
  sku: text(128),
  warehouseCode: text(64),
  availableQuantity: integer,
  description: text(512).nullable(),
  unitPrice: z.instanceof(PriceToken).nullable(),
  unitPriceText: z.string().nullable(),
  currencyCode: z.string().regex(/^[A-Z]{3}$/).nullable(),
  sourceUpdatedAtUtc: instant.nullable(),
  observedAtUtc: instant,
  updatedAtUtc: instant,
}).refine(({ unitPrice, unitPriceText, currencyCode }) =>
  unitPrice === null ? unitPriceText === null && currencyCode === null :
    unitPriceText !== null && currencyCode !== null && unitPrice.matches(unitPriceText)
).transform(({ unitPrice: _, ...fields }) => fields)

const inventoryPage = z.strictObject({
  ...paging, items: z.array(item).max(100), totalCount: integer, totalPages: integer,
})
const failure = z.object({ code: z.string(), message: z.string(), correlationId: z.guid() })

type FailureKind = 'input' | 'auth' | 'denied' | 'unavailable' | 'invalid' | 'disabled'

export class OperationsError extends Error {
  constructor(readonly kind: FailureKind, readonly correlationId?: string) {
    super(kind)
  }
}

export function localAccess(development: boolean, origin: string) {
  return development && origin === 'http://127.0.0.1:5173'
}

function parse(body: string): unknown {
  return JSON.parse(body, (key: string, value: unknown, context?: { source?: string }) =>
    key === 'unitPrice' && typeof value === 'number' ? new PriceToken(context?.source ?? '') : value)
}

export async function inventory(input: InventoryRequest, signal: AbortSignal) {
  signal.throwIfAborted()
  if (!localAccess(import.meta.env.DEV, location.origin)) throw new OperationsError('disabled')
  const params = request.safeParse(input)
  if (!params.success) throw new OperationsError('input')
  const { page, pageSize, partnerCode } = params.data
  const query = new URLSearchParams({ page: String(page), pageSize: String(pageSize) })
  if (partnerCode) query.set('partnerCode', partnerCode)

  const correlationId = crypto.randomUUID()
  let response: Response
  let body: string
  try {
    response = await fetch('/api/v1/operations/supplier-inventory?' + query, {
      method: 'GET', signal, redirect: 'error', credentials: 'omit', cache: 'no-store',
      headers: { Accept: 'application/json', 'X-Correlation-ID': correlationId },
    })
    body = await response.text()
  } catch {
    signal.throwIfAborted()
    throw new OperationsError('unavailable', correlationId)
  }
  signal.throwIfAborted()
  const json = response.headers.get('Content-Type')?.split(';')[0]?.trim().toLowerCase() === 'application/json'
  let data: unknown
  if (json) {
    try { data = parse(body) } catch { /* Ignore untrusted content, including upstream error pages. */ }
  }
  if (!response.ok) {
    const problem = failure.safeParse(data)
    if (response.status === 400 && problem.success && problem.data.correlationId === correlationId &&
        problem.data.code === 'invalid_request') throw new OperationsError('input', correlationId)
    const kind = response.status === 401 ? 'auth' : response.status === 403 ? 'denied' : 'unavailable'
    throw new OperationsError(kind, correlationId)
  }
  const result = inventoryPage.safeParse(data)
  if (response.status !== 200 || response.headers.get('X-Correlation-ID') !== correlationId ||
      !result.success || result.data.page !== page || result.data.pageSize !== pageSize ||
      result.data.totalPages !== Math.ceil(result.data.totalCount / pageSize) ||
      result.data.items.length !== Math.min(pageSize, Math.max(0, result.data.totalCount - (page - 1) * pageSize)) ||
      (partnerCode && result.data.items.some(row => row.partnerCode !== partnerCode))) {
    throw new OperationsError('invalid', correlationId)
  }
  return { ...result.data, correlationId }
}
