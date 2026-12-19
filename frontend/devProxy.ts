import { inventoryPath, readParams } from './src/inventoryParams.ts'

// Fixed Functions origin. No application secrets or user-provided destinations.
export const localHost = '127.0.0.1'
export const localPort = 5173

export function allowRead(method: string | undefined, path: string | undefined, host: string | undefined) {
  if (host !== localHost + ':' + localPort || method !== 'GET' || !path?.startsWith(inventoryPath + '?')) return false
  const query = new URLSearchParams(path.slice(inventoryPath.length + 1))
  return query.has('page') && query.has('pageSize') && readParams(query) !== null
}
