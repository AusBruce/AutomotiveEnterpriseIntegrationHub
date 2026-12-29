import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link, useLocation, useParams, useSearchParams } from 'react-router-dom'
import { partner } from './inventoryParams'
import { id, readRuns } from './runParams'
import { kinds, readDetail, readEvidence, type Detail, type Kind } from './detailApi'
import { RequestError } from './operationRequest'
import { OperationsError } from './operations'
import { errors } from './messages'
import './details.css'

function Problem({error}:{error:unknown}) {
  let message: string = error instanceof OperationsError ? errors[error.kind][0] : 'API unavailable'
  if (error instanceof RequestError && error.status === 404) message = 'Record unavailable'
  if (error instanceof RequestError && error.code === 'invalid_evidence') message = 'Evidence integrity check failed'
  return <p role="alert">{message}</p>
}
function Facts({values}:{values:Record<string,string|number|null|undefined>}) {
  return <dl className="facts">{Object.entries(values).map(([name,value])=>
    <div key={name}><dt>{name}</dt><dd>{value ?? 'Unavailable'}</dd></div>)}</dl>
}
function Artifact({r,scope,kind}:{r:Detail,scope:string,kind:Kind}) {
  const [page,setPage]=useState(1)
  const query=useQuery({queryKey:['inspection',scope,r.partnerCode,r.syncId,kind,page],
    queryFn:({signal})=>readEvidence(r,kind,page,signal), gcTime:0,staleTime:0})
  if (query.isFetching || query.isPending) return <p role="status">Loading evidence…</p>
  if (query.isError) return <Problem error={query.error}/>
  const e=query.data
  const pagination=e.kind==='canonical'?e.data.items:e.kind==='rejections'?e.data:null
  const preview = e.preview
  return <>{e.kind==='raw' && <p>Redacted preview · {e.data.byteLength} source bytes {e.data.truncated && '· Truncated'}</p>}
    <pre tabIndex={0} aria-label={kind+' evidence'}>{preview.slice(0,65536)}</pre>
    {preview.length>65536 && <p>Display truncated at 65,536 characters.</p>}
    {pagination && <div className="pager"><span>{pagination.totalCount} records · Page {page}</span>
      <button disabled={page===1} onClick={()=>setPage(page-1)}>Previous</button>
      <button disabled={page>=pagination.totalPages} onClick={()=>setPage(page+1)}>Next</button></div>}</>
}
function Inspection({r,scope,kind}:{r:Detail,scope:string,kind:Kind}) {
  const [open,setOpen]=useState(false)
  return <section className="inspection"><button aria-expanded={open} onClick={()=>setOpen(!open)}>
    {open?'Close':'Inspect'} {kind}</button>{open && <Artifact r={r} scope={scope} kind={kind}/>}</section>
}
function Summary({r,scope}:{r:Detail,scope:string}) {
  const d=r.delivery
  const receipt=d?.receiptSummary
  return <>
    <section><h2>Run summary</h2><Facts values={{Partner:r.partnerCode,'Sync ID':r.syncId,'Correlation ID':r.correlationId,
      'Delivery ID':r.deliveryId,Ingestion:r.ingestionStatus,'ERP delivery':r.deliveryState,'Ingestion code':r.ingestionCode,
      'Ingestion HTTP status':r.ingestionHttpStatus}}/>{r.quarantined && <strong>Quarantined</strong>}</section>
    <section><h2>Inventory processing</h2><Facts values={{Received:r.counts?.received,Accepted:r.counts?.accepted,
      Filtered:r.counts?.filtered,Rejected:r.counts?.rejected}}/></section>
    <section><h2>Processing timeline · UTC</h2><Facts values={{Accepted:r.acceptedAtUtc,Observed:r.observedAtUtc,
      'Latest delivery attempt started':d?.startedAtUtc,'Receipt completed':receipt?.completedAtUtc,'Next eligible':d?.nextEligibleAtUtc}}/>
      <h3>Ingestion attempts</h3>{r.attemptIds.length?<ol>{r.attemptIds.map((a,i)=><li key={i}>{a}</li>)}</ol>:<p>No recorded attempts</p>}</section>
    <section><h2>Delivery attempts</h2>{d?<Facts values={{Attempts:d.attempt,'POST attempts':d.postAttempts,
      'Automatic cycles':d.automaticCycles,'Attempt in cycle':d.cycleAttempt,'Latest operation':d.attempt?(d.isLookup?'Lookup':'Submit'):null,
      'Result code':d.code,'HTTP status':d.statusCode,'Retry after (seconds)':d.retryAfterSeconds}}/>:<p>No delivery record</p>}</section>
    <section><h2>ERP receipt</h2>{receipt?<><p>Confirmed delivery. Inserted and updated counts identify changed records.</p>
      <Facts values={{Received:receipt.received,Inserted:receipt.inserted,Updated:receipt.updated,Unchanged:receipt.unchanged,Stale:receipt.stale}}/></>:
      <p>No confirmed receipt</p>}</section>
    <section><h2>Inspect evidence</h2><p>Open raw and canonical evidence together to compare the source preview with mapped rows.</p>
      <div className="evidence-grid">{kinds.map(kind=><Inspection key={kind} r={r} scope={scope} kind={kind}/>)}</div></section>
  </>
}
function RecordView({scope,sync,code}:{scope:string,sync:string,code:string}) {
  const query=useQuery({queryKey:['run-detail',scope,code,sync],queryFn:({signal})=>readDetail(sync,code,signal),staleTime:0})
  return <><button className="refresh" disabled={query.isFetching} onClick={()=>void query.refetch()}>Refresh details</button>
    {query.isFetching || query.isPending ? <p role="status">Loading run details…</p>:query.isError?
      <Problem error={query.error}/>:<Summary key={query.dataUpdatedAt} r={query.data} scope={scope}/>}</>
}
export function RunDetails({scope}:{scope:string}) {
  const [params]=useSearchParams()
  const sync=id.safeParse(useParams().syncId).data
  const code=partner.safeParse(params.get('partnerCode')).data
  const valid=sync && code && params.size===1
  const search=useLocation().state?.historySearch
  const back=typeof search==='string' && search.startsWith('?') && readRuns(new URLSearchParams(search))?search:''
  return <article className="inventory detail"><Link to={'/runs'+back}>Back to run history</Link>
    <h1 tabIndex={-1}>{valid?'Run details':'Invalid run link'}</h1>
    {valid && <RecordView key={code+sync} scope={scope} code={code} sync={sync.toLowerCase()}/>}</article>
}
