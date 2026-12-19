import { z } from 'zod'

export const integer = z.int().min(0).max(2_147_483_647)
export const partner = z.enum(['oem-a', 'oem-b'])
export const paging = { page: integer.min(1), pageSize: z.int().min(1).max(100) }
export const inventoryPath = '/api/v1/operations/supplier-inventory'
export const sortField = z.enum(['sku', 'inventoryId', 'partnerCode', 'warehouseCode', 'availableQuantity', 'observedAtUtc'])
const literal = (max: number) => z.string().trim().min(1).refine(s => !s.includes('\0') && [...s].length <= max)

export const request = z.strictObject({
  ...paging,
  partnerCode: partner.optional(),
  search: literal(128).optional(),
  warehouseCode: literal(64).transform(s => s.toUpperCase()).pipe(literal(64)).optional(),
  minQuantity: integer.optional(),
  maxQuantity: integer.optional(),
  sort: sortField.optional(),
  direction: z.enum(['asc', 'desc']).optional(),
}).refine(p => p.minQuantity === undefined || p.maxQuantity === undefined || p.minQuantity <= p.maxQuantity)

export type InventoryRequest = z.infer<typeof request>
export type InventoryParams = InventoryRequest & { sort: z.infer<typeof sortField>, direction: 'asc' | 'desc' }

export function readParams(query: URLSearchParams): InventoryParams | null {
  const fields = new Map<string, string | number>()
  for (const [name, raw] of query) {
    if (fields.has(name)) return null
    const numeric = ['page', 'pageSize', 'minQuantity', 'maxQuantity'].includes(name)
    if (numeric && !/^\d+$/.test(raw)) return null
    fields.set(name, numeric ? Number(raw) : raw)
  }
  const parsed = request.safeParse({ page: 1, pageSize: 25, ...Object.fromEntries(fields) })
  if (!parsed.success) return null
  return { ...parsed.data, sort: parsed.data.sort ?? 'sku', direction: parsed.data.direction ?? 'asc' }
}

export function serialize(params: InventoryRequest) {
  const query = new URLSearchParams()
  for (const [key, value] of Object.entries(params)) {
    if (value !== undefined) query.set(key, String(value))
  }
  return query
}
