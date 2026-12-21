import { useEffect, useRef, useState, type FormEvent } from 'react'
import { Link, useLocation, useSearchParams } from 'react-router-dom'
import { useIsMutating, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { errors } from './messages'
import { localAccess, OperationsError } from './operations'
import { changeSetting, suppliers, supplierFilters, SupplierError, syncSupplier, type Supplier } from './supplierApi'
import type { Filters } from './supplierParams'
import { actionFor, terminalFailure } from './syncAction'
import './suppliers.css'

function label(value: string) {
  return value.charAt(0).toUpperCase() + value.slice(1).replaceAll('_', ' ')
}

function feedback(error: SupplierError, sync: boolean) {
  switch (error.status) {
    case 401: return 'Authentication required.'
    case 403: return 'Access denied for this action.'
    case 404: return 'Supplier unavailable or disabled.'
    case 409: return !sync ? 'Supplier setting locked or busy.' :
      error.code === 'idempotency_conflict' ? 'Key conflict. Contact an operator before continuing.' :
      error.code === 'sync_in_progress' ? 'Sync in progress. Retry the same sync.' : 'Sync conflict. Check the current state.'
    case 412: return 'The setting changed. Review the refreshed value.'
    case 429: return 'Rate limited. Try again later.'
    case 400: case 422: case 428: return 'Request rejected. Review the supplier setting and refresh.'
  }
  if (!sync) return 'Setting update unconfirmed. The service may be unavailable. Check the refreshed value.'
  if (terminalFailure(error)) return 'Ingestion failed. ' + label(error.code) + '. Sync ID ' + error.syncId
  return 'Sync outcome unknown. Retry the same sync to check.'
}

function useDelay(until: number) {
  const [, setNow] = useState(Date.now)
  const remaining = Math.max(0, until - Date.now())
  useEffect(() => {
    if (!remaining) return
    const timer = setTimeout(() => setNow(Date.now()), Math.min(1000, remaining))
    return () => clearTimeout(timer)
  }, [remaining])
  return Math.ceil(remaining / 1000)
}

function SupplierCard({ item, scope, reading }: { item: Supplier, scope: string, reading: boolean }) {
  const { partnerCode, setting, lastOutcome } = item
  const cache = useQueryClient()
  const mutationKey = ['supplier', scope, partnerCode]
  const busy = useIsMutating({ mutationKey }) > 0
  const action = actionFor(scope, partnerCode)
  const [confirm, setConfirm] = useState(false)
  const [storageError, setStorageError] = useState(false)
  const invalidate = () => cache.invalidateQueries({ queryKey: ['operations', 'v1', scope] })
  const sync = useMutation({
    mutationKey, retry: false, networkMode: 'always',
    mutationFn: (key: string) => syncSupplier(partnerCode, key),
    onSettled: async (_, error) => {
      try {
        if (!error) action.complete()
        else if (error instanceof SupplierError) action.failed(error)
      } catch { setStorageError(true) }
      await invalidate()
    },
  })
  const update = useMutation({
    mutationKey, retry: false, networkMode: 'always',
    mutationFn: () => changeSetting(setting, { enabled: !setting.enabled }),
    onSettled: invalidate,
  })
  let saved
  try { saved = action.current() } catch { saved = undefined }
  const blocked = storageError || saved === undefined
  const locked = reading || busy
  const syncError = sync.error instanceof SupplierError ? sync.error : null
  const editError = update.error instanceof SupplierError ? update.error : null
  const wait = useDelay(saved?.retryAt ?? 0)
  const editWait = useDelay(editError?.retryAt ?? 0)
  const newAction = sync.isSuccess || (syncError && terminalFailure(syncError))
  const denied = [401, 403, 404].includes(syncError?.status ?? 0)
  const canSync = setting.enabled && !blocked && !locked && !saved?.conflict && !wait && !denied
  const canEdit = !locked && !editWait && ![401, 403, 404].includes(editError?.status ?? 0) &&
    editError?.code !== 'supplier_locked'
  function submit() {
    if (!canSync || cache.isMutating({ mutationKey })) return
    if (newAction && !confirm) return setConfirm(true)
    setConfirm(false)
    try { sync.mutate(action.begin()) } catch { setStorageError(true) }
  }
  return <article className="supplier" aria-labelledby={partnerCode}>
    <div className="supplier-heading">
      <div><span className="eyebrow">{partnerCode}</span><h2 id={partnerCode}>{item.displayName}</h2></div>
      <span className={setting.enabled ? 'enabled' : 'badge'}>{setting.enabled ? 'Enabled' : 'Disabled'}</span>
    </div>
    {lastOutcome ? <>
      <dl>
        <div><dt>Last ingestion</dt><dd>{label(lastOutcome.ingestionStatus)}</dd></div>
        <div><dt>ERP delivery</dt><dd>{label(lastOutcome.deliveryState)}{lastOutcome.quarantined && ' · Quarantined'}</dd></div>
      </dl>
      <p className="request">Last sync ID <code>{lastOutcome.syncId}</code></p>
    </> : <p>No completed ingestion recorded.</p>}
    <div className="actions">
      <button className="button" disabled={!canSync} onClick={submit}>
        {sync.isPending ? 'Syncing…' : denied || !setting.enabled ? 'Sync now' : saved ? 'Retry same sync' :
          confirm ? 'Confirm new sync' : newAction ? 'New sync' : 'Sync now'}
      </button>
      {confirm && <button onClick={() => setConfirm(false)}>Cancel</button>}
      <button disabled={!canEdit} onClick={() => {
        if (canEdit && !cache.isMutating({ mutationKey })) update.mutate()
      }}>{update.isPending ? 'Saving…' : setting.enabled ? 'Disable supplier' : 'Enable supplier'}</button>
    </div>
    {!setting.enabled && <p>New syncs are disabled.</p>}
    {blocked ? <p role="alert">Cannot verify saved sync state. Check tab storage before continuing.</p>
      : syncError || saved?.conflict ? <p role="alert">
        {saved?.conflict ? 'Key conflict. Contact an operator before continuing.' : feedback(syncError!, true)}
        {wait > 0 && ' Retry in ' + wait + ' seconds.'}
      </p> : saved && !busy && <p role="status">Previous sync unconfirmed.{wait > 0 && ' Retry in ' + wait + ' seconds.'}</p>}
    {editError && <p role="alert">{feedback(editError, false)}{editWait > 0 && ' Retry in ' + editWait + ' seconds.'}</p>}
    {update.isSuccess && <p role="status">Setting saved. Current state shown above.</p>}
    {sync.isPending && <p role="status">Submitting sync…</p>}
    {sync.data && <div className="sync-result" role="status">
      <strong>Ingestion {label(sync.data.status).toLowerCase()}</strong>
      <p>{sync.data.received} received · {sync.data.accepted} accepted · {sync.data.filtered} filtered · {sync.data.rejected} rejected</p>
      <p>Sync ID <code>{sync.data.syncId}</code></p>
      <p>Correlation ID <code>{sync.data.correlationId}</code></p>
      <p>Refresh to check ERP delivery for the matching sync ID.</p>
      <Link to={'/inventory?partnerCode=' + partnerCode}>View supplier inventory</Link>
    </div>}
  </article>
}

function Directory({ scope, filters, navigate }: { scope: string, filters: Filters, navigate: (p: URLSearchParams) => void }) {
  const location = useLocation()
  const [invalid, setInvalid] = useState(false)
  const results = useRef<HTMLElement>(null)
  const query = useQuery({
    queryKey: ['operations', 'v1', scope, 'suppliers', filters],
    queryFn: ({ signal }) => suppliers(filters, signal),
    staleTime: 0,
  })
  function search(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const term = String(new FormData(event.currentTarget).get('search') ?? '').trim()
    const params = new URLSearchParams()
    if (term) params.set('search', term)
    if (filters.partnerCode) params.set('partnerCode', filters.partnerCode)
    const valid = supplierFilters(params)
    setInvalid(!valid)
    if (!valid) return
    results.current?.focus()
    navigate(params)
  }
  const error = query.error instanceof OperationsError ? query.error.kind : 'unavailable'
  return <>
    <form key={location.key} aria-label="Supplier filters" onSubmit={search}>
      <label>Supplier code or name<input type="search" name="search" defaultValue={filters.search} /></label>
      <button className="button">Search</button>
      <Link to="/suppliers" onClick={() => setInvalid(false)}>Reset</Link>
      <button type="button" disabled={query.isFetching} onClick={() => void query.refetch()}>Refresh</button>
    </form>
    {filters.partnerCode && <p>Partner filter · {filters.partnerCode}</p>}
    {invalid && <p role="alert">Use up to 128 characters for search.</p>}
    <section aria-label="Supplier results" tabIndex={-1} ref={results} aria-busy={query.isFetching}>
      {query.isFetching && <p role="status">Loading suppliers…</p>}
      {query.isError ? <p role="alert">{errors[error][0]}. Refresh to retry.</p> :
        query.data?.items.length === 0 ? <p role="status">No matching suppliers</p> :
        query.data?.items.map(item => <SupplierCard key={item.partnerCode} item={item} scope={scope} reading={query.isFetching} />)}
    </section>
  </>
}

export function Suppliers({ scope }: { scope: string }) {
  const [params, navigate] = useSearchParams()
  const filters = supplierFilters(params)
  return <div className="suppliers">
    <div className="eyebrow">Operations</div>
    <h1 tabIndex={-1}>Suppliers</h1>
    <p>Manage manual sync and local enablement. Each action requires separate permission.</p>
    {!localAccess(import.meta.env.DEV, location.origin) ? <h2>{errors.disabled[0]}</h2> :
      filters ? <Directory scope={scope} filters={filters} navigate={navigate} /> :
        <p role="alert">Invalid supplier filters. <Link to="/suppliers">Reset filters</Link></p>}
  </div>
}
