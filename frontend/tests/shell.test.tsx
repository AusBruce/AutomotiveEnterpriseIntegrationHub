import { afterEach, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import { onlineManager } from '@tanstack/react-query'
import { App } from '../src/App'
import { createCache, inventoryQuery } from '../src/queries'
import { empty, page, reply } from './fixtures'

afterEach(cleanup)

function shell(path = '/connection', scope = 'first') {
  return <MemoryRouter initialEntries={[path]}><App scope={scope} /></MemoryRouter>
}

it('TC02 opens the workspace without fetching or exposing unavailable features as links', () => {
  const request = vi.fn()
  vi.stubGlobal('fetch', request)
  render(shell('/'))
  expect(screen.getByRole('heading', { level: 1 }).textContent).toBe('Operations workspace')
  expect(screen.getByRole('navigation').querySelector('[aria-current=page]')?.textContent).toBe('Workspace')
  expect(screen.getByRole('link', { name: 'Supplier inventory' }).getAttribute('href')).toBe('/inventory')
  expect(screen.getAllByText('Unavailable')).toHaveLength(2)
  expect(screen.getByRole('link', { name: 'Manage suppliers' }).getAttribute('href')).toBe('/suppliers')
  expect(screen.queryByRole('link', { name: /run history|deliveries/i })).toBeNull()
  expect(request).not.toHaveBeenCalled()
})

it('TC02 unknown links provide a way home', () => {
  render(shell('/missing'))
  expect(screen.getByRole('heading', { level: 1 }).textContent).toBe('Page not found')
  fireEvent.click(screen.getByRole('link', { name: 'Back to workspace' }))
  expect(screen.getByRole('heading', { level: 1 }).textContent).toBe('Operations workspace')
})

it.each([
  [401, 'Authentication required'], [403, 'Access denied'], [503, 'API unavailable'],
  [200, 'Invalid API response'],
] as const)('TC04 shows safe feedback for %i', async (status, title) => {
  vi.stubGlobal('fetch', (_: string, init: RequestInit) => reply(init, '<b>synthetic-private</b>', status))
  render(shell())
  const alert = await screen.findByRole('alert')
  expect(alert.textContent).toContain(title)
  expect(alert.textContent).toContain('Request ID')
  expect(document.body.textContent).not.toContain('synthetic-private')
})

it('TC05 leaving the check aborts the request and ignores a late response', async () => {
  let resolveLate!: (response: Response) => void
  const late = new Promise<Response>(resolve => { resolveLate = resolve })
  const fetcher = vi.fn((_: string, init: RequestInit) => Promise.resolve(reply(init, empty)))
    .mockReturnValueOnce(late)
  vi.stubGlobal('fetch', fetcher)
  render(shell())
  expect(await screen.findByText('Checking connection…')).toBeTruthy()
  const init = fetcher.mock.calls[0]![1]
  fireEvent.click(screen.getByRole('link', { name: 'Workspace' }))
  await waitFor(() => expect(init.signal?.aborted).toBe(true))
  fireEvent.click(screen.getByRole('link', { name: 'API connection' }))
  await screen.findByText('No inventory returned')
  resolveLate(reply(init, page))
  await late
  expect(screen.queryByText('Inventory read verified')).toBeNull()
  expect(fetcher).toHaveBeenCalledTimes(2)
})

it('TC05 disables automatic mutation retries', async () => {
  const cache = createCache()
  const mutationFn = vi.fn().mockRejectedValue(new Error('no replay'))
  const mutation = cache.getMutationCache().build(cache, { mutationFn })
  await expect(mutation.execute(undefined)).rejects.toThrow('no replay')
  expect(mutationFn).toHaveBeenCalledOnce()
  expect(cache.getDefaultOptions().mutations?.retry).toBe(false)
})

it('TC06 reuses equivalent reads, scopes keys by session and partner, and invalidates precisely', async () => {
  const fetcher = vi.fn((_: string, init: RequestInit) => reply(init, empty))
  vi.stubGlobal('fetch', fetcher)
  const cache = createCache()
  const params = { page: 1, pageSize: 1, partnerCode: 'oem-a' } as const
  const read = inventoryQuery('first', params)
  await cache.fetchQuery(read)
  await cache.fetchQuery(inventoryQuery('first', { ...params }))
  expect(fetcher).toHaveBeenCalledOnce()
  await cache.fetchQuery(inventoryQuery('second', params))
  const other = inventoryQuery('first', { ...params, partnerCode: 'oem-b' })
  await cache.fetchQuery(other)
  await cache.invalidateQueries({ queryKey: read.queryKey })
  await cache.fetchQuery(read)
  await cache.fetchQuery(other)
  expect(fetcher).toHaveBeenCalledTimes(4)
  cache.clear()
})

it('TC06 refresh replaces the cached read and switching scope never shows previous results', async () => {
  let status = 200
  const fetcher = vi.fn((_: string, init: RequestInit) => reply(init, page, status))
  vi.stubGlobal('fetch', fetcher)
  const view = render(shell())
  await screen.findByText('Inventory read verified')
  expect(document.body.textContent).not.toContain('129.99')
  fireEvent.click(screen.getByRole('button', { name: 'Check again' }))
  await waitFor(() => expect(fetcher).toHaveBeenCalledTimes(2))
  status = 403
  view.rerender(shell('/connection', 'second'))
  expect(screen.queryByText('Inventory read verified')).toBeNull()
  expect((await screen.findByRole('alert')).textContent).toContain('Access denied')
  expect(fetcher).toHaveBeenCalledTimes(3)
})

it('TC07 network failure is explicit and never reveals transport details', async () => {
  const request = vi.fn().mockRejectedValue(new Error('private-token'))
  vi.stubGlobal('fetch', request)
  render(shell())
  expect((await screen.findByRole('alert')).textContent).toContain('API unavailable')
  expect(document.body.textContent).not.toContain('private-token')
  expect(request).toHaveBeenCalledOnce()
})

it('TC07 still probes loopback when the browser reports no internet', async () => {
  onlineManager.setOnline(false)
  try {
    vi.stubGlobal('fetch', (_: string, init: RequestInit) => reply(init, empty))
    render(shell())
    await screen.findByText('No inventory returned')
  } finally {
    onlineManager.setOnline(true)
  }
})
