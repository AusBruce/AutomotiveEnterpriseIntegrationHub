// Fixed Functions origin. No application secrets or user-provided destinations.
export const localHost = '127.0.0.1'
export const localPort = 5173

export function allowRead(method: string | undefined, path: string | undefined, host: string | undefined) {
  return host === localHost + ':' + localPort && method === 'GET' &&
    /^\/api\/v1\/operations\/supplier-inventory\?page=\d{1,10}&pageSize=\d{1,3}(&partnerCode=oem-[ab])?$/.test(path ?? '')
}
