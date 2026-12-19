import { expect, it, vi } from 'vitest'
import { inventory, localAccess } from '../src/operations'
import { page, price, reply, row } from './fixtures'

const args = { page: 1, pageSize: 1 }
const signal = new AbortController().signal

it('TC03 sends only a scoped operations read with correlation, cancellation and no credentials', async () => {
  const request = vi.fn((_url: string, init: RequestInit) =>
    reply(init, JSON.stringify(page).replaceAll('129.99', price)))
  vi.stubGlobal('fetch', request)
  const result = await inventory({ ...args, partnerCode: 'oem-a' }, signal)
  expect(request).toHaveBeenCalledOnce()
  const [url, init] = request.mock.calls[0]!
  expect(url).toBe('/api/v1/operations/supplier-inventory?page=1&pageSize=1&partnerCode=oem-a')
  expect(init.signal).toBe(signal)
  expect(init).toMatchObject({ method: 'GET', credentials: 'omit', redirect: 'error', cache: 'no-store' })
  const headers = new Headers(init.headers)
  expect([...headers.keys()]).toEqual(['accept', 'x-correlation-id'])
  expect(headers.get('X-Correlation-ID')).toBe(result.correlationId)
  expect(result.correlationId).toMatch(/^[a-f0-9-]{36}$/)
  expect(result.items[0]?.unitPriceText).toBe(price)
  expect(result.items[0]).not.toHaveProperty('unitPrice')
})

it('TC03 accepts a null price tuple', async () => {
  const item = { ...row, unitPrice: null, unitPriceText: null, currencyCode: null }
  vi.stubGlobal('fetch', (_: string, init: RequestInit) => reply(init, { ...page, items: [item] }))
  expect((await inventory(args, signal)).items[0]?.unitPriceText).toBeNull()
})

it.each([{ page: 0 }, { pageSize: 101 }, { partnerCode: '../erp' }, { url: 'https://example.org' }])(
  'TC03 rejects unsupported input before fetch %o', async (bad: Record<string, unknown>) => {
    const request = vi.fn()
    vi.stubGlobal('fetch', request)
    await expect(inventory({ ...args, ...bad }, signal)).rejects.toMatchObject({ kind: 'input' })
    expect(request).not.toHaveBeenCalled()
  })

it.each([
  ['missing field', { ...page, totalPages: undefined }],
  ['invalid date', { ...page, items: [{ ...row, observedAtUtc: '2026-02-31T01:02:03Z' }] }],
  ['negative stock', { ...page, items: [{ ...row, availableQuantity: -1 }] }],
  ['wrong supplier', { ...page, items: [{ ...row, partnerCode: 'oem-b' }] }],
  ['incorrect total', { ...page, totalCount: 0 }],
  ['wrong page', { ...page, page: 2 }],
  ['partial price', { ...page, items: [{ ...row, unitPrice: null }] }],
  ['invalid price text', { ...page, items: [{ ...row, unitPriceText: 'invalid' }] }],
  ['wrong precision', JSON.stringify(page).replace('129.99', price).replace('129.99', price.slice(0,-1) + '9')],
  ['quoted price', JSON.stringify(page).replace('129.99', '"129.99"')],
  ['invalid JSON', '{'], ['non-JSON', '<script>synthetic-private</script>'],
])('TC04 rejects %s', async (_, data) => {
  vi.stubGlobal('fetch', (_: string, init: RequestInit) => reply(init, data))
  await expect(inventory({ ...args, partnerCode: 'oem-a' }, signal)).rejects.toMatchObject({ kind: 'invalid' })
})

it.each([401, 403, 500, 503])('TC04 discards unsafe backend messages on %i', async status => {
  vi.stubGlobal('fetch', (_: string, init: RequestInit) => reply(init, {
    code: 'secret', message: 'synthetic-private', correlationId: new Headers(init.headers).get('X-Correlation-ID'),
  }, status))
  const error = await inventory(args, signal).catch((e: unknown) => e)
  expect(error).toMatchObject({ kind: status === 401 ? 'auth' : status === 403 ? 'denied' : 'unavailable',
    correlationId: expect.any(String) })
  expect(JSON.stringify(error)).not.toMatch(/secret|synthetic-private/)
})

it('TC04 rejects a wrong response type or mismatched correlation', async () => {
  for (const headers of [{ 'Content-Type': 'text/html' }, { 'X-Correlation-ID': crypto.randomUUID() }]) {
    vi.stubGlobal('fetch', (_: string, init: RequestInit) => {
      const res = reply(init, page)
      new Headers(headers).forEach((v, k) => res.headers.set(k, v))
      return res
    })
    await expect(inventory(args, signal)).rejects.toMatchObject({ kind: 'invalid' })
  }
})

it('TC04 recognises a validated v1 request rejection', async () => {
  vi.stubGlobal('fetch', (_: string, init: RequestInit) => reply(init, {
    code: 'invalid_request', message: 'do not show', correlationId: new Headers(init.headers).get('X-Correlation-ID'),
  }, 400))
  await expect(inventory(args, signal)).rejects.toMatchObject({ kind: 'input' })
})

it('TC05 abort survives a late transport response', async () => {
  const controller = new AbortController()
  vi.stubGlobal('fetch', (_: string, init: RequestInit) => {
    controller.abort()
    return reply(init, page)
  })
  await expect(inventory(args, controller.signal)).rejects.toMatchObject({ name: 'AbortError' })
})

it('TC07 fails closed outside local development', () => {
  expect(localAccess(true, location.origin)).toBe(true)
  expect(localAccess(false, location.origin)).toBe(false)
  for (const origin of ['https://outside.example', 'http://127.0.0.1.example:5173', 'http://127.0.0.1:7101'])
    expect(localAccess(true, origin)).toBe(false)
})
