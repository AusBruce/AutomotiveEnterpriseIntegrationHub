import { afterEach, expect, it, vi } from 'vitest'
import { actionFor } from '../src/syncAction'
import { SupplierError } from '../src/supplierApi'

afterEach(() => { sessionStorage.clear(); vi.useRealTimers() })

it('TC03 TC04 scopes outstanding keys and honours the full retry delay across reloads', () => {
  vi.useFakeTimers()
  const action = actionFor('reader', 'oem-a')
  const key = action.begin()
  expect(actionFor('reader', 'oem-b').current()).toBeNull()
  expect(actionFor('other', 'oem-a').current()).toBeNull()
  action.failed(new SupplierError(409, 'sync_in_progress', 5))
  const reload = actionFor('reader', 'oem-a')
  vi.advanceTimersByTime(4999)
  expect(() => reload.begin()).toThrow()
  vi.advanceTimersByTime(1)
  expect(reload.begin()).toBe(key)
  reload.failed(new SupplierError(503, 'storage_unavailable'))
  expect(reload.begin()).toBe(key)
  reload.complete()
  expect(action.begin()).not.toBe(key)
})

it('TC03 TC04 a key conflict survives reload and cannot be bypassed', () => {
  const action = actionFor('reader', 'oem-a')
  action.begin()
  action.failed(new SupplierError(409, 'idempotency_conflict'))
  expect(() => actionFor('reader', 'oem-a').begin()).toThrow()
})

it('TC03 refuses a new sync when saved state is corrupt', () => {
  const action = actionFor('reader', 'oem-a')
  action.begin()
  sessionStorage.setItem(sessionStorage.key(0)!, 'broken')
  expect(() => action.begin()).toThrow()
})
