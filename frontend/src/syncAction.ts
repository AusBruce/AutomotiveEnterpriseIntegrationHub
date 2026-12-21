import { z } from 'zod'
import { SupplierError } from './supplierApi'

const pending = z.strictObject({ key: z.uuidv4(), retryAt: z.int().nonnegative(), conflict: z.boolean() })

// Persist before sending. A missing response or a remount must never allocate a replacement key.
export function actionFor(scope: string, partner: string) {
  const name = JSON.stringify(['aeih', 'v1', scope, partner, 'sync'])
  function current() {
    const raw = sessionStorage.getItem(name)
    return raw === null ? null : pending.parse(JSON.parse(raw))
  }
  function complete() {
    sessionStorage.removeItem(name)
  }
  return {
    current, complete,
    begin() {
      const action = current() ?? { key: crypto.randomUUID(), retryAt: 0, conflict: false }
      if (action.conflict || action.retryAt > Date.now()) throw new Error('Sync not eligible')
      sessionStorage.setItem(name, JSON.stringify(action))
      return action.key
    },
    failed(error: SupplierError) {
      const action = current()
      if (!action) return
      if (terminalFailure(error)) return complete()
      sessionStorage.setItem(name, JSON.stringify({
        key: action.key, retryAt: error.retryAt,
        conflict: error.status === 409 && error.code === 'idempotency_conflict',
      }))
    },
  }
}

export function terminalFailure(error: SupplierError) {
  return !!error.syncId && (
    (error.status === 502 && ['upstream_error', 'upstream_throttled', 'invalid_upstream_payload'].includes(error.code)) ||
    (error.status === 504 && error.code === 'upstream_timeout'))
}
