import { useRef, useState } from 'react'
import { useMutation, useMutationState, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { OperationsError } from './operations'
import { errors } from './messages'
import { runQuery } from './runQuery'
import { partner } from './inventoryParams'
import { blocker, blocksSubmission, deliveryQuery, feedback, recover, refreshRelated, unresolved, type Delivery, type Row } from './recovery'
import './deliveries.css'

const states = ['confirmation_unknown','retry_pending','failed_permanent','in_progress','pending','delivered','no_items'] as const
const label = (state:string) => state.replaceAll('_',' ')

function ReadError({error}:{error:unknown}) {
  const message = feedback(error)
  return <p role="alert">{message ?? (error instanceof OperationsError
    ? errors[error.kind][0] : 'Refresh to check the latest state.')}</p>
}

export function FailedDeliveries({scope}:{scope:string}) {
  const [state,setState] = useState<typeof states[number]>('confirmation_unknown')
  const [code,setCode] = useState('')
  const [page,setPage] = useState(1)
  const [selected,select] = useState<Row>()
  const supplier = partner.safeParse(code).data
  const cache = useQueryClient()
  const list = useQuery({...runQuery(scope,{page,pageSize:10,sort:'acceptedAtUtc',direction:'desc',
    deliveryState:state,...(supplier && {partnerCode:supplier})}), staleTime:0})
  const rows = list.data?.items ?? []
  const row = selected ?? rows[0]
  function move(n:number) {
    select(undefined)
    setPage(n)
  }
  return <article className="inventory history deliveries">
    <div className="eyebrow">ERP operations</div>
    <h1 tabIndex={-1}>Failed deliveries</h1>
    <p>Check the original delivery before requesting recovery. No supplier sync is started.</p>
    <div className="results results-bar">
      <label>Delivery state<select value={state} onChange={e=>{
        setState(e.target.value as typeof state); move(1)
      }}>{states.map(s=><option value={s} key={s}>{label(s)}</option>)}</select></label>
      <label>Partner<select value={code} onChange={e=>{setCode(e.target.value); move(1)}}>
        <option value="">All permitted</option>{partner.options.map(p=><option key={p}>{p}</option>)}
      </select></label>
      <button disabled={list.isFetching} onClick={()=>{
        select(undefined)
        void list.refetch()
        if (row) void cache.invalidateQueries({queryKey:deliveryQuery(scope,row).queryKey})
      }}>Refresh list</button>
    </div>
    {list.isError ? <ReadError error={list.error}/> :
      <div className="delivery-grid">
        <section className="results queue" aria-label="Matching deliveries">
          <div className="results-bar"><strong>{list.data?.totalCount ?? '…'} matching</strong>
            {list.isFetching && <span role="status">Loading deliveries…</span>}</div>
          {!list.isFetching && !rows.length && <p>No matching deliveries</p>}
          {rows.map(r=><button key={r.deliveryId} aria-pressed={row?.deliveryId===r.deliveryId}
            onClick={()=>select(r)}><strong>{r.partnerCode}</strong>
            <span className={'state '+r.deliveryState}>{label(r.deliveryState)}</span>
            <code>{r.deliveryId}</code><time>{r.acceptedAtUtc}</time></button>)}
          <div className="pager"><span>Page {page}</span>
            <button disabled={page===1} onClick={()=>move(page-1)}>Previous</button>
            <button disabled={page>=(list.data?.totalPages ?? 0)} onClick={()=>move(page+1)}>Next</button></div>
        </section>
        {row && <RecordPanel key={row.partnerCode+row.deliveryId} row={row} scope={scope} pin={()=>select(row)}/>}
      </div>}
  </article>
}

function RecordPanel({scope,row,pin}:{scope:string,row:Row,pin:()=>void}) {
  const cache = useQueryClient()
  const options = deliveryQuery(scope,row)
  const query = useQuery(options)
  const mutationKey = [...options.queryKey,'recover']
  const mutation = useMutation({mutationKey, retry:false,networkMode:'always',
    mutationFn:(d:Delivery)=>recover(cache,scope,row,d)})
  const last = useMutationState({filters:{mutationKey,exact:true}}).at(-1)
  const pending = last?.status==='pending' || mutation.isPending
  const modal = useRef<HTMLDialogElement>(null)
  const d = query.data
  const previous = last?.variables as Delivery | undefined
  const sameAttempt = d && previous?.attempt===d.attempt
  async function refresh() {
    const latest = await query.refetch()
    if (latest.isSuccess && latest.data.deliveryState !== d?.deliveryState)
      await refreshRelated(cache,scope,row,!!latest.data.receiptSummary)
  }
  const unknown = d?.deliveryState==='confirmation_unknown'
  const reason = d && blocker(d)
  const failed = last?.status === 'error'
  let resume = false
  let storageError = false
  if (d && !reason) {
    try { resume = !!unresolved(scope,d) } catch { storageError = true }
  }
  const available = d && !reason && !pending && !storageError && !blocksSubmission(last?.error) &&
    !(sameAttempt && last?.status==='success') && !query.isFetching && !query.isError
  function submit() {
    if (!available || !modal.current?.open || cache.isMutating({mutationKey})) return
    modal.current.close()
    pin()
    mutation.mutate(d)
  }
  return <section className="results record" aria-label="Original delivery">
    <div className="results-bar"><h2>Delivery details</h2>
      <button disabled={pending || query.isFetching} onClick={()=>void refresh()}>Refresh delivery</button></div>
    {pending && <p role="status">Checking recovery and refreshing the original delivery…</p>}
    {failed && <p role="alert">{feedback(last.error) ?? 'Outcome uncertain. Check the original delivery before repeating the same request.'}</p>}
    {last?.status==='success' && <p role="status">Recovery granted for attempt {previous?.attempt}. Only a verified receipt confirms delivery.</p>}
    {query.isError ? <ReadError error={query.error}/> : query.isFetching || !d ? <p role="status">Loading delivery…</p> :
      <>
        <div className="record-heading"><strong>{d.partnerCode}</strong>
          <span className={'state '+d.deliveryState}>{label(d.deliveryState)}</span>
          {reason && <strong>{reason}</strong>}</div>
        <dl className="delivery-facts">
          <div><dt>Original delivery ID</dt><dd>{d.deliveryId}</dd></div>
          <div><dt>Sync ID</dt><dd><Link to={'/runs/'+d.syncId+'?partnerCode='+d.partnerCode}>{d.syncId}</Link></dd></div>
          <div><dt>Attempts</dt><dd>{d.attempt}</dd></div>
          <div><dt>Automatic cycles</dt><dd>{d.automaticCycles} / 3</dd></div>
          <div><dt>Failure code</dt><dd>{d.code ?? 'Unavailable'}</dd></div>
          <div><dt>Quarantine</dt><dd>{d.quarantined?'Yes':'No'}</dd></div>
          <div><dt>Next eligible · UTC</dt><dd>{d.nextEligibleAtUtc ?? 'Unavailable'}</dd></div>
        </dl>
        {d.receiptSummary ? <Receipt receipt={d.receiptSummary}/> :
          <p>{unknown ? 'ERP may already have processed this delivery. Reconciliation checks for a receipt first.' :
            'No confirmed receipt.'}</p>}
        {storageError && <p role="alert">Cannot verify the saved action. Check session storage before recovery.</p>}
        {available && <div className="action">
          <p>{resume ? 'Repeat the same saved request only. ' : ''}The server checks Recover permission and current eligibility.</p>
          <button className="button" onClick={()=>modal.current?.showModal()}>{unknown?'Reconcile':'Retry'}</button>
          <dialog ref={modal} aria-labelledby="confirm-title">
            <h2 id="confirm-title">{unknown?'Reconcile':'Retry'} delivery?</h2>
            <strong>{d.partnerCode} · Attempt {d.attempt}</strong><p>{d.deliveryId}</p>
            <p>{unknown?'ERP may already have processed this delivery. Check for its receipt before any server-managed replay.':
              'Request one checked retry cycle with the original payload and delivery key.'}</p>
            <div className="action"><button autoFocus onClick={()=>modal.current?.close()}>Cancel</button>
              <button className="button" onClick={submit}>{unknown?'Confirm reconciliation':'Confirm retry'}</button></div>
          </dialog>
        </div>}
      </>}
  </section>
}

function Receipt({receipt:r}:{receipt:NonNullable<Delivery['receiptSummary']>}) {
  return <section className="confirmed"><strong>Verified receipt · {r.completedAtUtc}</strong>
    <dl className="delivery-facts">{Object.entries({Received:r.received,Inserted:r.inserted,Updated:r.updated,
      Unchanged:r.unchanged,Stale:r.stale}).map(([name,value])=>
      <div key={name}><dt>{name}</dt><dd>{value}</dd></div>)}</dl>
    <p>{r.inserted+r.updated ? (r.inserted+r.updated)+' stock records changed.' : 'No stock changes.'}</p>
  </section>
}
