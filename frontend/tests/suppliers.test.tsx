import { afterEach, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import { App } from '../src/App'
import { list, run, setting, supplier, summary } from './supplierFixtures'
import { reply } from './fixtures'

afterEach(() => { cleanup(); sessionStorage.clear() })
function mount(query = '', scope = 'operator') {
  return render(<MemoryRouter initialEntries={['/suppliers' + query]}><App scope={scope} /></MemoryRouter>)
}
const button = (name: string) => screen.getByRole('button', { name }) as HTMLButtonElement
const click = (name: string) => fireEvent.click(button(name))
function setup(write: (init: RequestInit) => Response | Promise<Response>, read = (init: RequestInit) => reply(init, list)) {
  const request = vi.fn((_: string, init: RequestInit) => init.method === 'GET' ? read(init) : write(init))
  vi.stubGlobal('fetch', request)
  return () => request.mock.calls.filter(([, init]) => init.method !== 'GET').map(([, init]) => init)
}
function success(init: RequestInit) {
  const result = reply(init, summary)
  result.headers.set('X-Correlation-ID', summary.correlationId)
  return result
}
function failure(init: RequestInit, status: number, code: string, delay = 0) {
  const correlationId = new Headers(init.headers).get('X-Correlation-ID')
  const response = reply(init, { code, message: 'private-marker', correlationId }, status)
  if (delay) response.headers.set('Retry-After', String(delay))
  return response
}

it('TC01 shows only registered suppliers and keeps outcomes separate', async () => {
  setup(success, init => reply(init, { ...list, items: [{ ...supplier, lastOutcome: run }] }))
  mount()
  await screen.findByText('Manufacturer A')
  expect(screen.getByText('Partially succeeded')).toBeTruthy()
  expect(screen.getByText('Confirmation unknown')).toBeTruthy()
  expect(screen.getByText(run.syncId)).toBeTruthy()
  expect(document.body.textContent).not.toMatch(/oem-b|Delivered/)
})

it('TC02 TC03 TC04 locks a pending sync and replays the same key after reload until explicit new action', async () => {
  let reject!: () => void
  const lost = new Promise<Response>((_, fail) => { reject = () => fail(new Error('private-marker')) })
  let first = true
  const writes = setup(init => {
    if (!first) return success(init)
    first = false
    return lost
  })
  const view = mount()
  await screen.findByText('Manufacturer A')
  const start = button('Sync now')
  fireEvent.click(start)
  fireEvent.click(start)
  await waitFor(() => expect(writes()).toHaveLength(1))
  expect(start.disabled).toBe(true)
  reject()
  await screen.findByText(/outcome unknown/i)
  expect(document.body.textContent).not.toContain('private-marker')
  view.unmount()
  mount()
  await screen.findByText('Manufacturer A')
  click('Retry same sync')
  await screen.findByText(summary.syncId)
  expect(screen.getByText(summary.correlationId)).toBeTruthy()
  expect(screen.getByText(/Ingestion partially succeeded/i)).toBeTruthy()
  expect(screen.getByRole('link', { name: 'View supplier inventory' }).getAttribute('href'))
    .toBe('/inventory?partnerCode=oem-a')
  expect(document.body.textContent).not.toMatch(/delivered/i)
  click('New sync')
  expect(writes()).toHaveLength(2)
  click('Confirm new sync')
  await waitFor(() => expect(writes()).toHaveLength(3))
  const keys = writes().map(init => new Headers(init.headers).get('Idempotency-Key'))
  expect(keys[0]).toMatch(/^[a-f0-9-]{36}$/)
  expect(keys[1]).toBe(keys[0])
  expect(keys[2]).not.toBe(keys[0])
})

it.each([
  [401, 'unauthorized', /Authentication required/], [403, 'forbidden', /Access denied/],
  [404, 'partner_not_found', /unavailable or disabled/i],
  [409, 'sync_in_progress', /in progress/i], [409, 'idempotency_conflict', /key conflict/i],
  [429, 'too_many_requests', /rate limited/i], [503, 'storage_unavailable', /outcome unknown/i],
  [200, 'invalid', /outcome unknown/i],
] as const)('TC04 TC06 sync %i %s never retries automatically', async (status, code, hint) => {
  const writes = setup(init => failure(init, status, code, 30))
  mount()
  await screen.findByText('Manufacturer A')
  click('Sync now')
  const alert = await screen.findByRole('alert')
  expect(alert.textContent).toMatch(hint)
  expect(alert.textContent).not.toContain('private-marker')
  expect(writes()).toHaveLength(1)
  expect(screen.queryByText('New sync')).toBeNull()
  if (status === 429 || code === 'sync_in_progress') {
    expect(alert.textContent).toContain('30')
    expect(button('Retry same sync').disabled).toBe(true)
  }
  if ([401, 403, 404].includes(status) || code === 'idempotency_conflict')
    expect(screen.queryAllByRole('button', { name: /sync/i }).some(el => el.matches(':enabled'))).toBe(false)
})

it('TC05 updates only from a fresh supplier read, with the displayed version', async () => {
  let saved = false
  const disabled = { ...setting, enabled: false, version: '"v2"' }
  const writes = setup(init => {
    saved = true
    const response = reply(init, disabled)
    response.headers.set('ETag', disabled.version)
    return response
  }, init => reply(init, saved ? { ...list, items: [{ ...supplier, setting: disabled }] } : list))
  mount()
  await screen.findByText('Manufacturer A')
  click('Disable supplier')
  await screen.findByText('Disabled')
  expect(writes()).toHaveLength(1)
  expect(button('Sync now').disabled).toBe(true)
  expect(button('Enable supplier')).toBeTruthy()
})

it('TC04 recognises a verified terminal upstream failure without retrying it', async () => {
  const writes = setup(init => reply(init, {
    code: 'upstream_timeout', message: 'private-marker', syncId: summary.syncId,
    correlationId: new Headers(init.headers).get('X-Correlation-ID'),
  }, 504))
  mount()
  await screen.findByText('Manufacturer A')
  click('Sync now')
  const alert = await screen.findByRole('alert')
  expect(alert.textContent).toContain('Ingestion failed')
  expect(alert.textContent).toContain(summary.syncId)
  expect(button('New sync')).toBeTruthy()
  expect(writes()).toHaveLength(1)
})

it('TC05 TC06 does not accept a mismatched setting acknowledgement', async () => {
  const writes = setup(init => reply(init, { ...setting, enabled: false }))
  mount()
  await screen.findByText('Manufacturer A')
  click('Disable supplier')
  expect((await screen.findByRole('alert')).textContent).toMatch(/unconfirmed/i)
  expect(screen.getByText('Enabled')).toBeTruthy()
  expect(writes()).toHaveLength(1)
})

it('TC06 a mismatched response cannot replace a scoped read or grant an action', async () => {
  setup(success)
  mount('?partnerCode=oem-b')
  expect((await screen.findByRole('alert')).textContent).toContain('Invalid API response')
  expect(screen.queryByRole('article')).toBeNull()
})

it.each([[403, /Access denied/], [409, /locked/i], [412, /changed/i], [422, /rejected/i], [503, /unavailable/i]] as const)(
  'TC05 denied, conflicting or unavailable settings %i stay unchanged', async (status, hint) => {
    const writes = setup(init => failure(init, status, 'supplier_locked'))
    mount()
    await screen.findByText('Manufacturer A')
    click('Disable supplier')
    expect((await screen.findByRole('alert')).textContent).toMatch(hint)
    expect(screen.getByText('Enabled')).toBeTruthy()
    expect(writes()).toHaveLength(1)
    if (status === 403) expect(button('Disable supplier').disabled).toBe(true)
  })

it('TC06 TC07 rejects unknown filters before any request and hides invalid records', async () => {
  const fetcher = vi.fn((_: string, init: RequestInit) => reply(init, { ...list, items: [{ ...supplier, setting: {} }] }))
  vi.stubGlobal('fetch', fetcher)
  const view = mount('?partnerCode=x')
  expect(screen.getByRole('alert').textContent).toMatch(/invalid/i)
  expect(fetcher).not.toHaveBeenCalled()
  view.unmount()
  mount()
  expect((await screen.findByRole('alert')).textContent).toContain('Invalid API response')
  expect(screen.queryByText('Manufacturer A')).toBeNull()
  expect(screen.queryByText('Sync now')).toBeNull()
})

it('TC07 exposes pending and empty states and submits literal filters', async () => {
  const fetcher = vi.fn((_: string, init: RequestInit) => reply(init, { ...list, items: [], totalCount: 0, totalPages: 0 }))
  vi.stubGlobal('fetch', fetcher)
  mount()
  expect(screen.getByText('Loading suppliers…')).toBeTruthy()
  await screen.findByText('No matching suppliers')
  fireEvent.change(screen.getByRole('searchbox'), { target: { value: 'A&%' } })
  click('Search')
  await waitFor(() => expect(fetcher.mock.calls[1]![0]).toContain('search=A%26%25'))
})
