import { z } from 'zod'
import { partner, request } from './inventoryParams.ts'

export const supplierPath = '/api/v1/operations/suppliers'
export const version = z.string().regex(/^"[!#-~]+"$/)
export const filters = z.strictObject({ partnerCode: partner.optional(), search: request.shape.search })
export type Filters = z.infer<typeof filters>

export function supplierFilters(query: URLSearchParams) {
  const fields = Object.fromEntries(query)
  if (Object.keys(fields).length !== query.size) return null
  return filters.safeParse(fields).data ?? null
}
