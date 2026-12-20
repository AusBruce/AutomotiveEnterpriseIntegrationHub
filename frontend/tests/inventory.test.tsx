import { afterEach, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import { App } from '../src/App'
import { empty, page, reply, row } from './fixtures'

afterEach(cleanup)

function mount(query = '') {
  render(<MemoryRouter initialEntries={['/inventory' + query]}><App scope="reader" /></MemoryRouter>)
}

function read(data: unknown, status = 200) {
  const fetcher = vi.fn((_: string, init: RequestInit): Response | Promise<Response> => reply(init, data, status))
  vi.stubGlobal('fetch', fetcher)
  return fetcher
}

function rows(items: (typeof row | object)[]) {
  return { ...page, pageSize: 25, items, totalCount: items.length }
}

const click = (name: string) => fireEvent.click(screen.getByRole('button', { name }))
const change = (label: string, value: string) => fireEvent.change(screen.getByLabelText(label), { target: { value } })

it('TC02 distinguishes exact partner, SKU and warehouse identities without merging', async () => {
  const items = [row, { ...row, partnerCode: 'oem-b' }, { ...row, warehouseCode: 'SYD' },
    { ...row, sku: '00ab' }, { ...row, sku: '00AB' }]
  read(rows(items.map((item, i) => ({ ...item, inventoryId: i + 1, availableQuantity: i }))))
  mount()
  const table = await screen.findByRole('table', { name: 'Supplier availability' })
  await within(table).findByText('00AB')
  const lines = within(table).getAllByRole('row').slice(1)
  expect(lines).toHaveLength(items.length)
  items.forEach((item, i) => {
    for (const text of [item.partnerCode, item.sku, item.warehouseCode, String(i)])
      expect(within(lines[i]!).getAllByText(text).length).toBeGreaterThan(0)
  })
})

it.each(['0.0000000000000000000000000001', '79228162514264337593543950335', '0'])(
  'TC05 renders exact text %s with currency, including zero', async price => {
    read(JSON.stringify(rows([row])).replaceAll('129.99', price))
    mount()
    expect(await screen.findByText(price + ' AUD')).toBeTruthy()
    expect(screen.getByText('0')).toBeTruthy()
  })

it('TC05 absent price and description stay distinct from zero stock', async () => {
  read(rows([{ ...row, unitPrice: null, currencyCode: null, unitPriceText: null }]))
  mount()
  expect(await screen.findAllByText('—')).toHaveLength(2)
  expect(screen.getByText('0')).toBeTruthy()
})

it('TC03 submits all filters, resets the page and renders the server result unchanged', async () => {
  const fetcher = read({ ...empty, page: 3, pageSize: 25 })
  mount('?page=3')
  await screen.findByText('No matching inventory')
  change('SKU or description', ' 0_%& ')
  change('Supplier', 'oem-a')
  change('Warehouse', 'mel')
  change('Minimum quantity', '0')
  change('Maximum quantity', '3')
  fetcher.mockImplementation((_, init) => reply(init, rows([row])))
  click('Apply filters')
  await screen.findByText('001')
  const q = new URL(fetcher.mock.calls[1]![0], location.origin).searchParams
  expect(Object.fromEntries(q)).toMatchObject({ page: '1', search: '0_%&', partnerCode: 'oem-a',
    warehouseCode: 'MEL', minQuantity: '0', maxQuantity: '3' })
  change('Minimum quantity', '4')
  click('Apply filters')
  expect((await screen.findByRole('alert')).textContent).toMatch(/quantity/i)
  expect(fetcher).toHaveBeenCalledTimes(2)
})

it('TC03 reset clears unsubmitted edits even on the default URL', async () => {
  read(rows([row]))
  mount()
  await screen.findByText('001')
  change('SKU or description', 'dirty')
  fireEvent.click(screen.getByRole('link', { name: 'Reset' }))
  expect((screen.getByLabelText('SKU or description') as HTMLInputElement).value).toBe('')
})

it('TC04 retains server tie order and requests numeric sort and page size changes', async () => {
  const fetcher = read(empty)
  const quantities = [2, 10, 10]
  fetcher.mockImplementation((url, init) => {
    const query = new URL(url, location.origin).searchParams
    const size = Number(query.get('pageSize'))
    const items = quantities.map((availableQuantity, i) => ({ ...row, inventoryId: i + 1, availableQuantity, sku: ['X','Z','A'][i] }))
    return reply(init, { items, totalCount: 3, page: 1, pageSize: size, totalPages: 1 })
  })
  mount()
  await screen.findByText('X')
  click('Sort by Available')
  await screen.findByText('Z')
  expect(fetcher.mock.calls[1]![0]).toContain('sort=availableQuantity&direction=asc')
  expect(screen.getByRole('button', { name: 'Sort by Available' }).closest('th')?.getAttribute('aria-sort')).toBe('ascending')
  expect(screen.getAllByRole('row').slice(1).map(tr => within(tr).getByText(/^[XZA]$/).textContent)).toEqual(['X','Z','A'])
  change('Rows per page', '10')
  await waitFor(() => expect(fetcher.mock.calls[2]![0]).toContain('page=1&pageSize=10'))
})

it('TC04 asks for next, previous and last, preserving totals beyond the end', async () => {
  const fetcher = read(empty)
  fetcher.mockImplementation((url, init) => {
    const p = Number(new URL(url, location.origin).searchParams.get('page'))
    return reply(init, { ...page, page: p, totalCount: 4, totalPages: 4, items: p > 4 ? [] : [{ ...row, sku: 'SKU-' + p }] })
  })
  mount('?pageSize=1&page=6')
  await screen.findByText('Page out of range')
  click('Last page')
  await screen.findByText('SKU-4')
  click('Previous page')
  await screen.findByText('SKU-3')
  click('First page')
  await screen.findByText('SKU-1')
  click('Next page')
  await screen.findByText('SKU-2')
  expect(screen.getByText('Page 2 of 4')).toBeTruthy()
})

it('TC04 rejects unsupported URL sorts without any request', async () => {
  const fetcher = read(page)
  mount('?sort=unitPrice')
  expect(screen.getByRole('alert').textContent).toMatch(/invalid/i)
  expect(fetcher).not.toHaveBeenCalled()
})

it.each([[401,'Authentication required'],[403,'Access denied'],[500,'API unavailable'],[200,'Invalid API response']] as const)(
  'TC06 safe error %i and retry', async (status, title) => {
    const fetcher = read('<b>private-marker</b>', status)
    mount()
    expect((await screen.findByRole('alert')).textContent).toContain(title)
    expect(document.body.textContent).not.toContain('private-marker')
    fetcher.mockImplementation((_, init) => reply(init, rows([row])))
    click('Retry')
    await screen.findByText('001')
    expect(fetcher).toHaveBeenCalledTimes(2)
  })

it('TC06 never shows cached rows again while retrying after access is denied', async () => {
  const fetcher = read(rows([row]))
  mount()
  await screen.findByText('001')
  fetcher.mockImplementation((_, init) => reply(init, {}, 403))
  click('Refresh')
  await screen.findByText('Access denied')
  fetcher.mockImplementation(() => new Promise<Response>(() => {}))
  click('Retry')
  await screen.findByText('Loading inventory…')
  expect(screen.queryByText('001')).toBeNull()
})

it('TC06 aborts an obsolete query and ignores its late result', async () => {
  let complete!: (response: Response) => void
  const old = new Promise<Response>(resolve => { complete = resolve })
  const fetcher = vi.fn((_: string, init: RequestInit) => Promise.resolve(reply(init, rows([{ ...row, sku: 'NEW' }]))))
    .mockReturnValueOnce(old)
  vi.stubGlobal('fetch', fetcher)
  mount()
  await screen.findByText('Loading inventory…')
  const init = fetcher.mock.calls[0]![1]
  change('SKU or description', 'NEW')
  click('Apply filters')
  await screen.findByText('NEW')
  expect(init.signal?.aborted).toBe(true)
  complete(reply(init, rows([row])))
  await old
  expect(screen.queryByText('001')).toBeNull()
})

it('TC01 TC07 refresh re-reads persisted quantities without inferring delivery', async () => {
  const fetcher = read(rows([{ ...row, availableQuantity: 30 }]))
  mount()
  await screen.findByText('30')
  fetcher.mockImplementation((_, init) => reply(init, rows([{ ...row, availableQuantity: 50 }])))
  click('Refresh')
  await screen.findByText('50')
  expect(screen.queryByText('30')).toBeNull()
  expect(screen.queryByText(/delivered/i)).toBeNull()
  expect(fetcher).toHaveBeenCalledTimes(2)
})
