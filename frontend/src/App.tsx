import { errors } from './messages'
import { useEffect, useRef, useState } from 'react'
import { QueryClientProvider, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, NavLink, Route, Routes, useLocation } from 'react-router-dom'
import { localAccess, OperationsError } from './operations'
import { createCache, inventoryQuery } from './queries'
import { Inventory } from './Inventory'
import { Dashboard } from './Dashboard'
import { FailedDeliveries } from './FailedDeliveries'
import { RunDetails } from './RunDetails'
import { RunHistory } from './RunHistory'
import { Suppliers } from './Suppliers'

const icons = {
  workspace: 'M3 3h7v7H3z M14 3h7v7h-7z M3 14h7v7H3z M14 14h7v7h-7z',
  connection: 'M10 13a5 5 0 0 0 7 .5l3-3a5 5 0 0 0-7-7L11 5 M14 11a5 5 0 0 0-7-.5l-3 3a5 5 0 0 0 7 7l2-1.5',
  box: 'm12 2 9 5v10l-9 5-9-5V7z M3 7l9 5 9-5 M12 12v10 M7.5 4.5l9 5',
  building: 'M2 21h20 M4 21V4l10-2v19 M14 9h6v12 M8 7h2 M8 11h2 M8 15h2 M8 21v-2h2v2',
  history: 'M3 11a9 9 0 1 1 2 7 M3 5v6h6 M12 7v5l3 2',
  truck: 'M3 17H2V5h13v12H9 M15 9h4l3 4v4h-1 M15 17h1 M6 14.5a2.5 2.5 0 1 0 .01 0 M18.5 14.5a2.5 2.5 0 1 0 .01 0',
  dashboard: 'M3 3v18h18 M8 17V9 M13 17V4 M18 17v-6',
  monitor: 'M3 4h18v13H3z M12 17v4 M8 21h8',
  arrow: 'M4 12h16 M13 5l7 7-7 7',
  refresh: 'M20 10a8.5 8.5 0 1 0 0 5 M20 4v6h-6',
}

function Icon({ name }: { name: keyof typeof icons }) {
  return <svg aria-hidden="true" viewBox="0 0 24 24" fill="none" stroke="currentColor"
    strokeWidth="1.75" strokeLinecap="round" strokeLinejoin="round"><path d={icons[name]} /></svg>
}

function Workspace() {
  return <>
    <section className="hero">
      <div className="eyebrow">Integration hub</div>
      <h1 tabIndex={-1}>Operations workspace</h1>
      <p>Check access to the AEIH operations API before working with supplier data.</p>
      <Link className="button" to="/connection">Check connection <Icon name="arrow" /></Link>
    </section>
    <h2>Workspace modules</h2>
    <ul className="modules">
      <li>
        <span className="tile"><Icon name="dashboard" /></span>
        <div><h3><Link to="/dashboard">Operations overview</Link></h3><p>Ingestion, delivery and recent runs.</p></div>
        <Icon name="arrow" />
      </li>
      <li>
        <span className="tile"><Icon name="box" /></span>
        <div><h3><Link to="/inventory">Supplier inventory</Link></h3>
          <p>Availability and prices by warehouse.</p></div>
        <Icon name="arrow" />
      </li>
      <li>
        <span className="tile"><Icon name="building" /></span>
        <div><h3><Link to="/suppliers">Manage suppliers</Link></h3>
          <p>Supplier settings and inventory sync.</p></div>
        <Icon name="arrow" />
      </li>
      <li>
        <span className="tile"><Icon name="history" /></span>
        <div><h3><Link to="/runs">Run history</Link></h3><p>Ingestion and ERP delivery outcomes.</p></div>
        <Icon name="arrow" />
      </li>
      <li>
        <span className="tile"><Icon name="truck" /></span>
        <div><h3><Link to="/deliveries">Failed deliveries</Link></h3><p>ERP confirmations and recovery.</p></div>
        <Icon name="arrow" />
      </li>
    </ul>
  </>
}

function Check({ scope }: { scope: string }) {
  const cache = useQueryClient()
  const options = inventoryQuery(scope, { page: 1, pageSize: 1 })
  const query = useQuery(options)
  const problem = query.error instanceof OperationsError ? query.error : new OperationsError('unavailable')
  const [title, detail] = errors[problem.kind]
  const checking = query.isFetching || query.isPending
  const id = query.isError ? problem.correlationId : query.data?.correlationId
  return <>
    <div role={query.isError && !checking ? 'alert' : 'status'}>
      {checking ? <h2>Checking connection…</h2>
        : query.isError ? <><h2>{title}</h2><p>{detail}</p></>
        : <><h2>{query.data.items.length ? 'Inventory read verified' : 'No inventory returned'}</h2>
          <p>The API accepted the request and returned a valid response.</p></>}
      {id && !checking && <p className="request">Request ID <code>{id}</code></p>}
    </div>
    <button className="button" disabled={checking}
      onClick={() => void cache.invalidateQueries({ queryKey: options.queryKey, exact: true })}>
      <Icon name="refresh" />Check again
    </button>
  </>
}

function Connection({ scope }: { scope: string }) {
  return <section className="panel">
    <div className="eyebrow">Operations API · v1</div>
    <h1 tabIndex={-1}>API connection</h1>
    <p>This read-only check requests one inventory item. It never displays the item or changes stock.</p>
    <hr />
    {localAccess(import.meta.env.DEV, location.origin) ? <Check scope={scope} />
      : <><h2>{errors.disabled[0]}</h2><p>{errors.disabled[1]}</p></>}
  </section>
}

function Shell({ scope }: { scope: string }) {
  const [cache] = useState(createCache)
  const location = useLocation()
  const main = useRef<HTMLElement>(null)
  const previous = useRef(location.pathname)
  useEffect(() => () => cache.clear(), [cache])
  useEffect(() => {
    const heading = main.current?.querySelector('h1')
    document.title = heading?.textContent + ' · AEIH'
    if (previous.current !== location.pathname) heading?.focus()
    previous.current = location.pathname
  }, [location.pathname])

  return <QueryClientProvider client={cache}>
    <a className="skip" href="#content">Skip to content</a>
    <header><div className="wrap">
      <div className="brand"><svg viewBox="0 0 40 34" aria-hidden="true">
        <path d="M0 32 16 2h9L9 32z" fill="#108575"/>
        <path d="m25 9 13 23H27l-2-5h-9z" fill="#102e36"/>
      </svg>AEIH</div>
      <nav aria-label="Primary">
        <NavLink to="/" end><Icon name="workspace" />Workspace</NavLink>
        <NavLink to="/connection"><Icon name="connection" />API connection</NavLink>
        <NavLink to="/dashboard"><Icon name="dashboard" />Dashboard</NavLink>
        <NavLink to="/inventory"><Icon name="box" />Inventory</NavLink>
        <NavLink to="/suppliers"><Icon name="building" />Suppliers</NavLink>
        <NavLink to="/runs"><Icon name="history" />Run history</NavLink>
        <NavLink to="/deliveries"><Icon name="truck" />Failed deliveries</NavLink>
      </nav>
      <span className="environment"><Icon name="monitor" />{import.meta.env.DEV ? 'Local development' : 'Preview'}</span>
    </div></header>
    <main id="content" className="wrap" ref={main} tabIndex={-1}>
      <Routes>
        <Route path="/" element={<Workspace />} />
        <Route path="/connection" element={<Connection scope={scope} />} />
        <Route path="/dashboard" element={<Dashboard scope={scope} />} />
        <Route path="/inventory" element={<Inventory scope={scope} />} />
        <Route path="/suppliers" element={<Suppliers scope={scope} />} />
        <Route path="/deliveries" element={<FailedDeliveries scope={scope} />} />
        <Route path="/runs" element={<RunHistory scope={scope} />} />
        <Route path="/runs/:syncId" element={<RunDetails scope={scope} />} />
        <Route path="*" element={<section className="panel">
          <h1 tabIndex={-1}>Page not found</h1>
          <Link to="/">Back to workspace</Link>
        </section>} />
      </Routes>
    </main>
  </QueryClientProvider>
}

// A new access context replaces the entire cache, including in-flight observers.
export function App({ scope }: { scope: string }) {
  return <Shell key={scope} scope={scope} />
}
