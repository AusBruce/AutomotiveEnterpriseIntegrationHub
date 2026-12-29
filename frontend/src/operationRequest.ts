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

export async function send(url: string, options: RequestInit, maxBytes?: number) {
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
  const source = json && maxBytes && response.body
    ? await boundedText(response.body, maxBytes)
    : undefined
  let body: unknown = null
  if (source !== undefined) {
    try { body = JSON.parse(source) } catch { /* The caller reports invalid evidence. */ }
  } else if (json) body = await response.json().catch(() => null)
  if (response.status !== 200) {
    const error = problem.safeParse(body).data
    const hint = response.headers.get('Retry-After') ?? ''
    const delay = /^\d{1,9}$/.test(hint) && [409, 429, 503].includes(response.status) ? Number(hint) : 0
    const verified = error && error.correlationId === echo ? error : undefined
    throw new RequestError(response.status, verified?.code, delay, verified?.syncId)
  }
  // A replay returns the original correlation, verified against the summary below.
  if (!headers.has('Idempotency-Key') && echo !== correlation) throw new RequestError(200)
  return { body, source, echo, etag: response.headers.get('ETag') }
}

async function boundedText(stream: ReadableStream<Uint8Array>, limit: number) {
  const reader = stream.getReader()
  const decoder = new TextDecoder()
  let bytes = 0
  let text = ''
  try {
    while (true) {
      const { done, value } = await reader.read()
      if (done) break
      bytes += value.byteLength
      if (bytes > limit) {
        await reader.cancel()
        throw new RequestError(200)
      }
      text += decoder.decode(value, { stream: true })
    }
    return text + decoder.decode()
  } catch {
    throw new RequestError(200)
  } finally {
    reader.releaseLock()
  }
}
