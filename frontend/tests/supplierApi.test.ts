import { expect, it, vi } from 'vitest'
import { allowRead, allowWrite } from '../devProxy'
import { suppliers, supplierFilters, changeSetting, syncSupplier } from '../src/supplierApi'
import { reply } from './fixtures'
import { code, list, run, setting, supplier, summary } from './supplierFixtures'

const path = '/api/v1/operations/suppliers'
const host = '127.0.0.1:5173'
const signal = new AbortController().signal

it('TC01 TC07 validates literal search and scoped supplier read', async () => {
  const get = vi.fn((_: string, init: RequestInit) => reply(init, list))
  vi.stubGlobal('fetch', get)
  const filters = supplierFilters(new URLSearchParams('search=+%25%26&partnerCode=oem-a'))
  expect(filters).toEqual({ search: '%&', partnerCode: code })
  expect((await suppliers(filters!, signal)).items).toEqual(list.items)
  const [url, init] = get.mock.calls[0]!
  expect(init).toMatchObject({ method: 'GET', credentials: 'omit', signal })
  expect(allowRead('GET', url, host)).toBe(true)
  expect(new URL(url, location.origin).searchParams.get('search')).toBe('%&')
})

it.each(['search=+', 'search=' + 'x'.repeat(129), 'search=a&search=b', 'partnerCode=c', 'url=x', 'sort=sku'])(
  'TC07 rejects %s at the URL and proxy', query => {
    expect(supplierFilters(new URLSearchParams(query))).toBeNull()
    expect(allowRead('GET', path + '?' + query, host)).toBe(false)
  })

it.each([{ ...supplier, partnerCode: 'other' }, { ...supplier, setting: { ...setting, enabled: 1 } },
  { ...supplier, setting: { ...setting, version: '*' } }, { ...supplier, lastOutcome: { ...run, partnerCode: 'oem-b' } },
  { ...supplier, lastOutcome: { ...run, deliveryState: 'ok' } }, { ...supplier, setting: { ...setting, partnerCode: 'oem-b' } }])(
  'TC06 fails closed on untrusted supplier DTO %#', async invalid => {
    vi.stubGlobal('fetch', (_: string, init: RequestInit) => reply(init, { ...list, items: [invalid] }))
    await expect(suppliers({}, signal)).rejects.toMatchObject({ kind: 'invalid' })
  })

it('TC02 sync sends an empty object, no credentials and one stable key, accepting original replay IDs', async () => {
  const key = crypto.randomUUID()
  const request = vi.fn((_: string, init: RequestInit) => {
    const response = reply(init, summary)
    response.headers.set('X-Correlation-ID', summary.correlationId)
    return response
  })
  vi.stubGlobal('fetch', request)
  expect(await syncSupplier(code, key)).toEqual(summary)
  expect(request).toHaveBeenCalledOnce()
  const [url, init] = request.mock.calls[0]!
  expect(url).toBe('/api/v1/inventory/oem-a/sync')
  expect(init).toMatchObject({ method: 'POST', body: '{}', credentials: 'omit', redirect: 'error' })
  const headers = new Headers(init.headers)
  expect(headers.get('Idempotency-Key')).toBe(key)
  expect(headers.get('Content-Type')).toBe('application/json')
  expect(headers.get('Authorization')).toBeNull()
})

it('TC05 validates only the approved boolean and strong version before any write', async () => {
  const request = vi.fn((_: string, init: RequestInit) => {
    const response = reply(init, { ...setting, enabled: false, version: '"v2"' })
    response.headers.set('ETag', '"v2"')
    return response
  })
  vi.stubGlobal('fetch', request)
  for (const bad of [{ enabled: 0 }, { enabled: true, endpoint: 'x' }, {}])
    await expect(changeSetting(setting, bad)).rejects.toThrow()
  await expect(changeSetting({ ...setting, version: '*' }, { enabled: false })).rejects.toThrow()
  await expect(syncSupplier('../erp', crypto.randomUUID())).rejects.toThrow()
  await expect(syncSupplier(code, 'bad key')).rejects.toThrow()
  expect(request).not.toHaveBeenCalled()
  await changeSetting(setting, { enabled: false })
  const [url, init] = request.mock.calls[0]!
  expect(url).toBe(path + '/oem-a/settings')
  expect(init).toMatchObject({ method: 'PUT', body: '{"enabled":false}' })
  expect(new Headers(init.headers).get('If-Match')).toBe('"v1"')
})

it('TC06 local write proxy only accepts the two exact same-origin JSON operations', () => {
  const headers = { host, origin: 'http://' + host, 'content-type': 'application/json',
    'x-correlation-id': crypto.randomUUID(), 'idempotency-key': crypto.randomUUID() }
  const url = '/api/v1/inventory/oem-a/sync'
  expect(allowWrite('POST', url, headers)).toBe(true)
  expect(allowWrite('PUT', path + '/oem-b/settings', { ...headers, 'if-match': '"v1"' })).toBe(true)
  for (const other of [url + '?url=x', url + '/', url.replace('oem-a', 'other'), path, '/api/health'])
    expect(allowWrite('POST', other, headers)).toBe(false)
  for (const override of [{ origin: 'http://other' }, { host: 'other' }, { 'content-type': 'text/plain' }, { 'idempotency-key': '' }])
    expect(allowWrite('POST', url, { ...headers, ...override })).toBe(false)
})
