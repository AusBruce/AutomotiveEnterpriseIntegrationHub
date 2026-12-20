import { expect, it, vi } from 'vitest'
import { allowRead } from '../devProxy'
import { inventory } from '../src/operations'
import { readParams } from '../src/inventoryParams'
import { inventoryQuery } from '../src/queries'
import { empty, reply } from './fixtures'

const path = '/api/v1/operations/supplier-inventory?'
const params = (query: string) => readParams(new URLSearchParams(query))

it('TC03 combines literal search, partner, warehouse, quantity and order in the one allowed GET', async () => {
  const input = params('partnerCode=oem-a&search=+0Ab%25_%2B%26+&warehouseCode=mel&minQuantity=0&maxQuantity=90&sort=availableQuantity&direction=desc')
  expect(input).toEqual({ page: 1, pageSize: 25, partnerCode: 'oem-a', search: '0Ab%_+&', warehouseCode: 'MEL',
    minQuantity: 0, maxQuantity: 90, sort: 'availableQuantity', direction: 'desc' })
  const request = vi.fn((_: string, init: RequestInit) => reply(init, { ...empty, pageSize: 25 }))
  vi.stubGlobal('fetch', request)
  await inventory(input!, new AbortController().signal)
  const url = request.mock.calls[0]![0]
  expect(url.startsWith(path)).toBe(true)
  expect(allowRead('GET', url, '127.0.0.1:5173')).toBe(true)
  expect(params(url.slice(path.length))).toEqual(input)
  expect(inventoryQuery('scope', input!).queryKey).not.toEqual(inventoryQuery('scope', params('')!).queryKey)
})

it.each(['page=0', 'pageSize=101', 'page=1.2', 'sort=unitPrice', 'direction=ASC', 'sort=sku&sort=sku',
  'url=other', 'search=+', 'warehouseCode=%00', 'minQuantity=-1', 'minQuantity=2&maxQuantity=1',
  'maxQuantity=2147483648', 'partnerCode=unknown', 'search=' + 'a'.repeat(129)])(
  'TC03 TC04 invalid input never reaches the proxy %s', query => {
    expect(params(query)).toBeNull()
    expect(allowRead('GET', path + 'page=1&pageSize=25&' + query, '127.0.0.1:5173')).toBe(false)
  })

it.each(['sku','partnerCode','inventoryId','warehouseCode','observedAtUtc','availableQuantity'])(
  'TC04 accepts v1 sort %s', sort => {
    expect(params('sort=' + sort)).toEqual({ page: 1, pageSize: 25, sort, direction: 'asc' })
  })
