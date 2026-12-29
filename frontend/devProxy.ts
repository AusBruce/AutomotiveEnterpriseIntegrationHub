import type { IncomingHttpHeaders } from 'node:http'
import { z } from 'zod'
import { inventoryPath, partner, readParams } from './src/inventoryParams.ts'
import { id, runsPath, readRuns } from './src/runParams.ts'
import { supplierFilters, supplierPath, version } from './src/supplierParams.ts'

// Fixed Functions origin. No application secrets or user-provided destinations.
export const localHost = '127.0.0.1'
export const localPort = 5173

function deliveryRoute(path: string, recovery: boolean) {
  const match = /^\/api\/v1\/operations\/deliveries\/([^/?]+)(\/recoveries)?\?partnerCode=(oem-a|oem-b)$/.exec(path)
  return !!match && Boolean(match[2]) === recovery && id.safeParse(match[1]).success
}

export function allowRead(method: string | undefined, path: string | undefined, host: string | undefined) {
  if (host !== localHost + ':' + localPort || method !== 'GET' || !path) return false
  if (/^\/api\/v1\/operations\/overview(?:\?partnerCode=(?:oem-a|oem-b))?$/.test(path)) return true
  if (deliveryRoute(path, false)) return true
  if (path.startsWith(runsPath + '/')) {
    const [resource, search] = path.slice(runsPath.length + 1).split('?')
    const parts = resource!.split('/')
    const [sync, segment, kind] = parts
    if (!id.safeParse(sync).success || path.split('?').length !== 2) return false
    const query = new URLSearchParams(search)
    if (!partner.safeParse(query.get('partnerCode')).success || query.getAll('partnerCode').length !== 1) return false
    if (parts.length === 1) return query.size === 1
    if (parts.length !== 3 || segment !== 'artifacts' || !['raw','canonical','rejections','receipt'].includes(kind!)) return false
    if (query.size === 1) return true
    return (kind === 'canonical' || kind === 'rejections') && query.size === 2 &&
      /^[1-9][0-9]*$/.test(query.get('page') ?? '') && Number(query.get('page')) <= 2147483647
  }
  if (path === runsPath) return true
  if (path.startsWith(runsPath + '?'))
    return readRuns(new URLSearchParams(path.slice(runsPath.length + 1))) !== null
  if (path === supplierPath) return true
  if (path.startsWith(supplierPath + '?'))
    return supplierFilters(new URLSearchParams(path.slice(supplierPath.length + 1))) !== null
  if (!path.startsWith(inventoryPath + '?')) return false
  const query = new URLSearchParams(path.slice(inventoryPath.length + 1))
  return query.has('page') && query.has('pageSize') && readParams(query) !== null
}

export function allowWrite(method: string | undefined, path: string | undefined, headers: IncomingHttpHeaders) {
  if (headers.host !== localHost + ':' + localPort || headers.origin !== 'http://' + headers.host ||
    headers['content-type'] !== 'application/json' || !z.uuidv4().safeParse(headers['x-correlation-id']).success)
    return false
  if (method === 'POST' && path && deliveryRoute(path, true))
    return !headers['idempotency-key'] && !headers['if-match']
  return partner.options.some(code =>
    (method === 'POST' && path === '/api/v1/inventory/' + code + '/sync' &&
      z.uuidv4().safeParse(headers['idempotency-key']).success) ||
    (method === 'PUT' && path === supplierPath + '/' + code + '/settings' &&
      version.safeParse(headers['if-match']).success))
}
