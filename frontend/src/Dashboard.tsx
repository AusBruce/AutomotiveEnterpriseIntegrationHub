import { useQuery } from '@tanstack/react-query'
import { Link, useSearchParams } from 'react-router-dom'
import { partner } from './inventoryParams'
import { errors } from './messages'
import { OperationsError } from './operations'
import { overviewQuery, type Overview } from './overview'
import './dashboard.css'

const ingestion = {
  succeeded:'Succeeded', partially_succeeded:'Partial success', failed:'Failed', in_progress:'In progress',
} satisfies Record<keyof Overview['ingestionCounts'],string>

const delivery = {
  delivered:'Confirmed', pending:'Pending', in_progress:'In progress', retry_pending:'Retry pending',
  confirmation_unknown:'Confirmation unknown', failed_permanent:'Permanent failure', no_items:'No items',
  not_recorded:'Not recorded', not_applicable:'Not applicable',
} satisfies Record<keyof Overview['deliveryCounts'],string>

function Stamp({value}:{value:string|null}) {
  return value ? <time dateTime={value} title={value}>{value.slice(0,10)} · {value.slice(11,19)} UTC</time>
    : <span>Unavailable</span>
}

function Breakdown<K extends string>({title,labels,counts,base,field}:{
  title:string, labels:Record<K,string>, counts:Record<K,number>, base:string, field:string
}) {
  const keys = Object.keys(labels) as K[]
  return <section className="dash-card" aria-label={title}>
    <h2>{title}</h2>
    <div className="distribution" aria-hidden="true">
      {keys.map(key=><span key={key} className={key} style={{flexGrow:counts[key]}}/>)}
    </div>
    <div className="metrics">{keys.map(key=>
      <Link key={key} className={key} to={base+field+'='+key}>
        <span>{labels[key]}</span> <strong>{counts[key]}</strong>
      </Link>)}</div>
  </section>
}

function Report({data,search}:{data:Overview,search:string}) {
  const history = '/runs'+search
  const base = history+(search?'&':'?')
  return <>
    <div className="dash-summary">
      <Link to={history}>Total runs <strong>{data.totalRuns}</strong></Link>
      <div className="dash-card"><h2>Last successful observation</h2>
        <Stamp value={data.lastSuccessfulObservationUtc}/>
        <p>Source freshness is unverified.</p></div>
      <div className="dash-card"><h2>Last confirmed receipt</h2>
        <Stamp value={data.lastReceiptCompletedAtUtc}/>
        <p>ERP completion time</p></div>
    </div>
    <div className="breakdowns">
      <Breakdown title="Ingestion" labels={ingestion} counts={data.ingestionCounts} base={base} field="ingestionStatus"/>
      <Breakdown title="ERP delivery" labels={delivery} counts={data.deliveryCounts} base={base} field="deliveryState"/>
    </div>
    <section className="dash-card recent">
      <div className="dash-line"><h2>Recent runs</h2><Link to={history}>View run history →</Link></div>
      {!data.recentRuns.length ? <p>{data.totalRuns?'Recent runs unavailable':'No runs in this scope'}</p> :
        <div className="table-scroll" tabIndex={0} role="region" aria-label="Recent activity">
          <table aria-label="Recent runs"><thead><tr>
            {['Partner','Sync ID','Accepted','Ingestion','ERP delivery'].map(name=><th scope="col" key={name}>{name}</th>)}
          </tr></thead><tbody>
            {data.recentRuns.map(r=><tr key={r.partnerCode+r.syncId}>
              <td>{r.partnerCode}</td>
              <td><Link to={'/runs/'+r.syncId+'?partnerCode='+r.partnerCode}
                state={{historySearch:search}}>{r.syncId}</Link></td>
              <td><Stamp value={r.acceptedAtUtc}/></td>
              <td><span className={'pill '+r.ingestionStatus}>{ingestion[r.ingestionStatus]}</span></td>
              <td><span className={'pill '+r.deliveryState}>{delivery[r.deliveryState]}</span>
                {r.quarantined && <strong> Quarantined</strong>}</td>
            </tr>)}
          </tbody></table>
        </div>}
    </section>
  </>
}

export function Dashboard({scope}:{scope:string}) {
  const [params,setParams] = useSearchParams()
  const code = partner.safeParse(params.get('partnerCode')).data
  const valid = !params.size || (params.size===1 && !!code)
  const query = useQuery({...overviewQuery(scope,code),enabled:valid})
  const loading = query.isPending || query.isFetching
  const failure = query.error instanceof OperationsError ? errors[query.error.kind][0] : 'API unavailable'
  return <article className="dashboard">
    <div className="dash-line">
      <div><div className="eyebrow">Dashboard</div><h1 tabIndex={-1}>Operations overview</h1></div>
      <div className="dash-tools">
        <label>Partner scope<select value={code ?? ''} onChange={e=>
          setParams(e.target.value ? {partnerCode:e.target.value} : {})}>
          <option value="">All permitted partners</option>
          {partner.options.map(p=><option key={p}>{p}</option>)}
        </select></label>
        {valid && <button className="button" disabled={loading} onClick={()=>void query.refetch()}>
          <svg viewBox="0 0 24 24" aria-hidden="true" fill="none" stroke="currentColor" strokeWidth="2">
            <path d="M20 10a8.5 8.5 0 1 0 0 5 M20 4v6h-6"/>
          </svg>{query.isError?'Retry':'Refresh'}</button>}
      </div>
    </div>
    {!valid ? <p role="alert">Invalid partner filter. <Link to="/dashboard">Reset scope</Link></p> :
      loading ? <p role="status">Loading overview…</p> :
      query.isError ? <p role="alert"><strong>{failure}</strong> · Overview unavailable for this scope.</p> :
      <><p role="status">API read <Stamp value={query.data.readAtUtc}/></p>
        <Report data={query.data} search={code?'?partnerCode='+code:''}/></>}
  </article>
}
