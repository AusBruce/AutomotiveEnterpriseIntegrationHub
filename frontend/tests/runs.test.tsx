import { afterEach, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import { App } from '../src/App'
import { reply } from './fixtures'
import { run } from './supplierFixtures'
import { allowRead } from '../devProxy'

afterEach(cleanup)
const shell = (search = '', scope = 'reader') =>
  <MemoryRouter initialEntries={['/runs' + search]}><App scope={scope} /></MemoryRouter>
const page = { items: [run], page: 1, pageSize: 25, totalPages: 1, totalCount: 1 }
function serve(data: unknown, status = 200) {
  const fetch = vi.fn(async (_url: string, init: RequestInit) => reply(init, data, status))
  vi.stubGlobal('fetch', fetch)
  return fetch
}

it('TC01 shows separate outcomes, tied server order and absent counts', async () => {
  const states = ['pending', 'failed_permanent', 'no_items', 'confirmation_unknown', 'not_recorded', 'not_applicable']
  const items = states.map((deliveryState, i) => ({ ...run, deliveryState,
    syncId: '10000000-0000-0000-0000-00000000000' + i,
    ingestionStatus: i === 1 ? 'partially_succeeded' : i === 5 ? 'failed' : 'succeeded',
    deliveryId: i >= 4 ? null : run.deliveryId, counts: i === 5 ? null : run.counts }))
  serve({ ...page, totalCount: items.length, items })
  render(shell())
  const table = within(await screen.findByRole('table'))
  expect(table.getAllByRole('link').map(a => a.textContent)).toEqual(items.map(r => r.syncId))
  for (const state of [...states, 'partially_succeeded', 'failed']) expect(table.getByText(state)).toBeTruthy()
  expect(table.getByText('Unavailable')).toBeTruthy()
})

it.each(['page=0', 'pageSize=101', 'page=1&page=2', 'url=x', 'ingestionStatus=ok',
  'fromUtc=2026-02-29T00:00:00Z', 'fromUtc=2026-01-01T00:00:00Z&toUtc=2026-01-01T00:00:00.0Z',
  'fromUtc=2026-01-01T00:00:00.0000002Z&toUtc=2026-01-01T00:00:00.0000001Z'])(
  'TC02 rejects %s without broadening access', query => {
    const fetch = serve(page)
    render(shell('?' + query))
    expect(screen.getByRole('alert')).toBeTruthy()
    expect(fetch).not.toHaveBeenCalled()
    expect(allowRead('GET', '/api/v1/operations/runs?' + query, '127.0.0.1:5173')).toBe(false)
  })

it('TC02 TC03 combines exact UTC bounds and resets a beyond-end page', async () => {
  const fetch = serve({ ...page, items: [], page: 2147483647, pageSize: 100 })
  render(shell('?page=2147483647&pageSize=100'))
  await screen.findByText(/outside/i)
  for (const [name, value] of Object.entries({partnerCode: 'oem-a', ingestionStatus: run.ingestionStatus,
    deliveryState: run.deliveryState, fromUtc: run.acceptedAtUtc, toUtc: '2026-12-19T01:00:00.0000001Z'}))
    fireEvent.change(document.querySelector('[name=' + name + ']')!, {target: {value}})
  fireEvent.click(screen.getByText('Apply filters'))
  const url = fetch.mock.calls[1]![0]
  expect(allowRead('GET', url, '127.0.0.1:5173')).toBe(true)
  expect(Object.fromEntries(new URL(url, location.origin).searchParams)).toEqual({
    page: '1', pageSize: '100', direction: 'desc', sort: 'acceptedAtUtc', partnerCode: 'oem-a',
    ingestionStatus: run.ingestionStatus, deliveryState: run.deliveryState,
    fromUtc: run.acceptedAtUtc, toUtc: '2026-12-19T01:00:00.0000001Z' })
})

it.each(['/bad?partnerCode=oem-a', '/' + run.syncId, '/' + run.syncId + '?partnerCode=oem-a&partnerCode=oem-b'])(
  'TC04 rejects unsafe detail identity %s', path => {
    const fetch = serve(page)
    render(shell(path))
    expect(screen.getByText('Invalid run link')).toBeTruthy()
    expect(fetch).not.toHaveBeenCalled()
  })

it.each([[403, 'Access denied'], [503, 'API unavailable'], [200, 'Invalid API response']] as const)(
  'TC05 hides unsafe responses %s', async (status, title) => {
    serve({ ...page, items: [{ ...run, syncId: '' }] }, status)
    render(shell())
    expect((await screen.findByRole('alert')).textContent).toContain(title)
    expect(screen.queryByRole('table')).toBeNull()
  })

it('TC05 cancels stale reads, rejects cross-partner data and clears scope', async () => {
  const request = serve(page).mockImplementationOnce(() => new Promise(() => {}))
  const view = render(shell('?partnerCode=oem-b'))
  expect(screen.getByText(/Loading runs/)).toBeTruthy()
  view.rerender(shell('', 'second'))
  expect(request.mock.calls[0]![1].signal?.aborted).toBe(true)
  await screen.findByText('Invalid API response')
  expect(screen.queryByText(run.syncId)).toBeNull()
})

it('TC06 refreshes once with unchanged filters and replaces uncertain state', async () => {
  const request = serve({ ...page, items: [{ ...run, deliveryState: 'delivered' }] })
    .mockImplementationOnce(async (_, init) => reply(init, page))
  render(shell('?partnerCode=oem-a'))
  within(await screen.findByRole('table')).getByText('confirmation_unknown')
  fireEvent.click(screen.getByText('Refresh'))
  within(await screen.findByRole('table')).getByText('delivered')
  expect(request.mock.calls.map(([url]) => url)).toEqual(Array(2).fill(request.mock.calls[0]![0]))
})

it('TC05 removes a successful page immediately on access change and never restores it after denial', async () => {
  const request = serve(null, 403).mockImplementationOnce(async (_, init) => reply(init, page))
  const view = render(shell())
  await screen.findByText(run.syncId)
  view.rerender(shell('', 'other-reader'))
  expect(screen.queryByText(run.syncId)).toBeNull()
  await screen.findByText('Access denied')
  expect(request).toHaveBeenCalledTimes(2)
})

it('TC02 TC05 rejects an out-of-window row exactly at the exclusive end', async () => {
  serve(page)
  render(shell('?toUtc=' + run.acceptedAtUtc))
  await screen.findByText('Invalid API response')
  expect(screen.queryByRole('table')).toBeNull()
})

it('TC02 TC05 limits the loopback proxy to list reads and known filters', () => {
  const url = '/api/v1/operations/runs?page=1&pageSize=25'
  const local = '127.0.0.1:5173'
  expect(allowRead('GET', url, local)).toBe(true)
  expect(allowRead('GET', url, 'example.org')).toBe(false)
  expect(allowRead('POST', url, local)).toBe(false)
  expect(allowRead('GET', url + '&__proto__=x', local)).toBe(false)
  expect(allowRead('GET', '/api/v1/operations/runs/' + run.syncId, local)).toBe(false)
})
