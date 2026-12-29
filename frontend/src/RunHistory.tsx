import { useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useParams, useSearchParams } from 'react-router-dom'
import { partner } from './inventoryParams'
import { errors } from './messages'
import { OperationsError } from './operations'
import { id, readRuns, run, serializeRuns, type RunParams } from './runParams'
import { runQuery } from './runQuery'
import './runs.css'

export function RunLink() {
  const [query] = useSearchParams()
  const valid = id.safeParse(useParams().syncId).success && query.size === 1 &&
    partner.safeParse(query.get('partnerCode')).success
  return <section className="panel">
    <h1 tabIndex={-1}>{valid ? 'Run details' : 'Invalid run link'}</h1>
    {valid && <p>Run inspection is unavailable. Use your browser’s Back button to return to filtered results.</p>}
    <Link to="/runs">All runs</Link>
  </section>
}

export function RunHistory({ scope }: { scope: string }) {
  const [query, setQuery] = useSearchParams()
  const params = readRuns(query)
  return <section className="inventory history">
    <div className="eyebrow">Integration hub</div>
    <h1 tabIndex={-1}>Run history</h1>
    <p>Track supplier ingestion and ERP delivery separately. All times are UTC.</p>
    {params ? <Results scope={scope} params={params} change={next => setQuery(serializeRuns(next))} />
      : <div role="alert" className="problem">Invalid filters or page. <Link to="/runs">Reset filters</Link></div>}
  </section>
}

type Controls = { params: RunParams, change: (next: RunParams) => void }

function Filters({ params, change }: Controls) {
  const [invalid, setInvalid] = useState(false)
  return <form aria-label="Filter runs" onSubmit={event => {
    event.preventDefault()
    const query = new URLSearchParams()
    new FormData(event.currentTarget).forEach((value, key) => {
      if (value) query.set(key, String(value))
    })
    const next = readRuns(query)
    setInvalid(!next)
    if (next) change({ ...next, pageSize: params.pageSize, direction: params.direction })
  }}>
    <label>Partner<select name="partnerCode" defaultValue={params.partnerCode}>
      <option value="">All permitted</option>
      {partner.options.map(code => <option key={code}>{code}</option>)}
    </select></label>
    <label>From UTC (inclusive)<input name="fromUtc" defaultValue={params.fromUtc}
      placeholder="2026-12-01T00:00:00Z" /></label>
    <label>To UTC (exclusive)<input name="toUtc" defaultValue={params.toUtc}
      placeholder="2027-01-01T00:00:00Z" /></label>
    {(['ingestionStatus', 'deliveryState'] as const).map(key =>
      <label key={key}>{key === 'ingestionStatus' ? 'Ingestion' : 'ERP delivery'}
        <select name={key} defaultValue={params[key]}>
          <option value="">All states</option>
          {run.shape[key].options.map(value => <option key={value}>{value}</option>)}
        </select>
      </label>)}
    <button className="button">Apply filters</button>
    <button type="button" onClick={event => {
      event.currentTarget.form?.reset()
      setInvalid(false)
      change(readRuns(new URLSearchParams())!)
    }}>Reset</button>
    {invalid && <div role="alert">Use UTC dates like 2026-12-01T00:00:00Z with the start before the end.</div>}
  </form>
}

function timestamp(value: string) {
  return <time dateTime={value}>{value.replace('T', ' ').slice(0, -1)} UTC</time>
}

function Results({ scope, params, change }: Controls & { scope: string }) {
  const cache = useQueryClient()
  const query = useQuery(runQuery(scope, params))
  const { data, isFetching } = query
  const kind = query.error instanceof OperationsError ? query.error.kind : 'unavailable'
  const [title, detail] = errors[kind]
  const { page, pageSize, direction } = params
  const asc = direction === 'asc'
  return <>
    <button className="refresh" disabled={isFetching}
      onClick={() => void cache.invalidateQueries(
        { queryKey: ['operations', 'v1', scope, 'runs'] }, { cancelRefetch: false })}>Refresh</button>
    <Filters key={serializeRuns(params).toString()} params={params} change={change} />
    {isFetching || query.isPending ? <div className="problem" role="status">Loading runs…</div>
      : query.isError || !data ? <div className="problem" role="alert"><h2>{title}</h2>
        <p>{kind === 'denied' ? 'Your session cannot read the requested runs.' :
          kind === 'input' ? 'Check your run filters.' : detail}</p></div>
      : <div className="results">
        <div className="results-bar">
          <strong role="status">{data.totalCount} matching {data.totalCount === 1 ? 'run' : 'runs'}</strong>
          <label>Rows per page<select value={pageSize} onChange={event =>
            change({ ...params, page: 1, pageSize: Number(event.target.value) })}>
            {Array.from({ length: 100 }, (_, i) => <option key={i}>{i + 1}</option>)}
          </select></label>
        </div>
        {!data.items.length ? <div className="hint">
          {data.totalCount ? 'Page outside the current results.' : 'No matching runs. Try changing the filters.'}
        </div> : <div className="table-scroll" role="region" aria-label="Run results" tabIndex={0}>
          <table aria-label="Integration runs">
            <thead><tr>
              <th scope="col">Partner / Sync ID</th>
              <th scope="col" aria-sort={asc ? 'ascending' : 'descending'}>
                <button onClick={() => change({ ...params, page: 1, direction: asc ? 'desc' : 'asc' })}>
                  Accepted {asc ? '↑' : '↓'} / observed</button>
              </th>
              <th scope="col">Ingestion</th><th scope="col">ERP delivery</th><th scope="col">Item counts</th>
            </tr></thead>
            <tbody>{data.items.map(r => <tr key={r.partnerCode + r.syncId}>
              <td><strong>{r.partnerCode}</strong><br />
                <Link to={'/runs/' + r.syncId + '?partnerCode=' + r.partnerCode}>{r.syncId}</Link></td>
              <td>{timestamp(r.acceptedAtUtc)}<br />
                {r.observedAtUtc ? timestamp(r.observedAtUtc) : 'No observation'}</td>
              <td><span className={'state ' + r.ingestionStatus}>{r.ingestionStatus}</span></td>
              <td><span className={'state ' + r.deliveryState}>{r.deliveryState}</span>
                {r.quarantined && <strong> Quarantined</strong>}</td>
              <td>{r.counts ? <>Received {r.counts.received} · Accepted {r.counts.accepted}<br />
                Filtered {r.counts.filtered} · Rejected {r.counts.rejected}</> : 'Unavailable'}</td>
            </tr>)}</tbody>
          </table>
        </div>}
        <div className="pager">
          <span>{page > data.totalPages ? 'Requested page ' + page + ' · ' + data.totalPages + ' pages'
            : 'Page ' + page + ' of ' + data.totalPages}</span>
          <button disabled={page === 1} onClick={() => change({ ...params, page: 1 })}>First</button>
          <button disabled={page === 1} onClick={() => change({ ...params, page: page - 1 })}>Previous</button>
          <button disabled={page >= data.totalPages} onClick={() => change({ ...params, page: page + 1 })}>Next</button>
        </div>
      </div>}
  </>
}
