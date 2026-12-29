import { z } from 'zod'
import { localAccess, OperationsError } from './operations'
import { id } from './runParams'

const problem = z.object({ code: z.string(), correlationId: z.guid(), syncId: id.optional() })

export class RequestError extends OperationsError {
  readonly retryAt: number
  constructor(readonly status: number, readonly code = '', readonly delay = 0, readonly syncId?: string) {
    super(status === 401 ? 'auth' : status === 403 ? 'denied' : status === 400 ? 'input' :
      status === 200 ? 'invalid' : 'unavailable')
    this.retryAt = delay ? Date.now() + delay * 1000 : 0
  }
}

export async function send(url: string, options: RequestInit) {
  if (!localAccess(import.meta.env.DEV, location.origin)) throw new OperationsError('disabled')
  const correlation = crypto.randomUUID()
  const headers = new Headers(options.headers)
  headers.set('Accept', 'application/json')
  headers.set('X-Correlation-ID', correlation)
  if (options.body) headers.set('Content-Type', 'application/json')
  let response: Response
  try {
    response = await fetch(url, { ...options, headers, redirect: 'error', credentials: 'omit', cache: 'no-store' })
  } catch {
    throw new RequestError(0)
  }
  const echo = response.headers.get('X-Correlation-ID')
  const json = response.headers.get('Content-Type')?.split(';')[0]?.trim().toLowerCase() === 'application/json'
  const body: unknown = json ? await response.json().catch(() => null) : null
  if (response.status !== 200) {
    const error = problem.safeParse(body).data
    const hint = response.headers.get('Retry-After') ?? ''
    const delay = /^\d{1,9}$/.test(hint) && [409, 429, 503].includes(response.status) ? Number(hint) : 0
    const verified = error && error.correlationId === echo ? error : undefined
    throw new RequestError(response.status, verified?.code, delay, verified?.syncId)
  }
  // A replay returns the original correlation, verified against the summary below.
  if (options.method !== 'POST' && echo !== correlation) throw new RequestError(200)
  return { body, echo, etag: response.headers.get('ETag') }
}
