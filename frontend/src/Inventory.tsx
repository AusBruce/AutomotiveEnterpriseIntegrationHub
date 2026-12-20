import { useRef, useState, type FormEvent } from 'react'
import { Link, useLocation, useSearchParams } from 'react-router-dom'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { flexRender, getCoreRowModel, useReactTable, type ColumnDef } from '@tanstack/react-table'
import { partner, readParams, serialize, sortField, type InventoryParams } from './inventoryParams'
import { localAccess, OperationsError, type InventoryItem, type inventory } from './operations'
import { inventoryKey, inventoryQuery } from './queries'
import { errors } from './messages'
import './inventory.css'

const columns: ColumnDef<InventoryItem>[] = [
  { accessorKey: 'inventoryId', header: 'ID' },
  { accessorKey: 'partnerCode', header: 'Supplier' },
  { accessorKey: 'sku', header: 'SKU', cell: ({ row }) => <strong>{row.original.sku}</strong> },
  { accessorKey: 'description', header: 'Description', enableSorting: false,
    cell: ({ row }) => row.original.description ?? '—' },
  { accessorKey: 'warehouseCode', header: 'Warehouse' },
  { accessorKey: 'availableQuantity', header: 'Available',
    cell: ({ row }) => <strong className="quantity">{row.original.availableQuantity}</strong> },
  { accessorKey: 'unitPriceText', header: 'Unit price', enableSorting: false,
    cell: ({ row: { original: item } }) => item.unitPriceText === null ? '—' :
      item.unitPriceText + ' ' + item.currencyCode },
  { accessorKey: 'observedAtUtc', header: 'Observed (UTC)', cell: ({ row }) => {
    const utc = row.original.observedAtUtc
    return <time dateTime={utc} title={utc}>{utc.slice(0, 10)} {utc.slice(11, 19)}</time>
  } },
]

type Controls = { params: InventoryParams, navigate: (next: InventoryParams) => void }

function Filters({ params, navigate }: Controls) {
  const [invalid, setInvalid] = useState(false)
  function apply(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const fields = new URLSearchParams()
    for (const [key, value] of new FormData(event.currentTarget)) {
      if (typeof value === 'string' && value.trim()) fields.set(key, value)
    }
    const next = readParams(fields)
    setInvalid(!next)
    if (next) navigate({ ...next, pageSize: params.pageSize, sort: params.sort, direction: params.direction })
  }

  return <form aria-label="Inventory filters" onSubmit={apply}>
    <label>SKU or description
      <input type="search" name="search" defaultValue={params.search} placeholder="Search inventory" />
    </label>
    <label>Supplier
      <select name="partnerCode" defaultValue={params.partnerCode ?? ''}>
        <option value="">All suppliers</option>
        {partner.options.map(code => <option key={code}>{code}</option>)}
      </select>
    </label>
    <label>Warehouse<input name="warehouseCode" placeholder="All" defaultValue={params.warehouseCode} /></label>
    <label>Minimum quantity<input inputMode="numeric" name="minQuantity" defaultValue={params.minQuantity} /></label>
    <label>Maximum quantity<input inputMode="numeric" name="maxQuantity" defaultValue={params.maxQuantity} /></label>
    <button className="button" type="submit">Apply filters</button>
    <Link to="/inventory">Reset</Link>
    {invalid && <p role="alert">Check search (128 characters), warehouse (64 characters) and quantity
      range (whole numbers from 0 to 2147483647, minimum no greater than maximum).</p>}
  </form>
}

type Results = Awaited<ReturnType<typeof inventory>>
const noRows: InventoryItem[] = []

function ResultsTable({ params, navigate, data, loading }: Controls & { data: Results | undefined, loading: boolean }) {
  const sorting = [{ id: params.sort, desc: params.direction === 'desc' }]
  const table = useReactTable({
    columns, data: data?.items ?? noRows,
    getRowId: item => String(item.inventoryId),
    getCoreRowModel: getCoreRowModel(),
    manualFiltering: true, manualPagination: true, manualSorting: true,
    pageCount: data?.totalPages ?? 0,
    state: { sorting, pagination: { pageIndex: params.page - 1, pageSize: params.pageSize } },
    sortDescFirst: false, enableSortingRemoval: false, enableMultiSort: false,
    onSortingChange: update => {
      const next = (typeof update === 'function' ? update(sorting) : update)[0]
      if (next) navigate({ ...params, page: 1, sort: sortField.parse(next.id), direction: next.desc ? 'desc' : 'asc' })
    },
  })
  const pages = data?.totalPages ?? 0
  const beyond = pages > 0 && params.page > pages
  const go = (page: number) => navigate({ ...params, page })
  const sizes = Array.from(new Set([10, 25, 50, 100, params.pageSize])).sort((a, b) => a - b)

  return <div className="results">
    <div className="results-bar">
      <div role="status">
        {loading ? 'Loading inventory…' : !pages ? 'No matching inventory' : beyond ? 'Page out of range' :
          <><strong>{data?.totalCount}</strong> {data?.totalCount === 1 ? 'result' : 'results'}</>}
      </div>
      <label>Rows per page
        <select value={params.pageSize}
          onChange={e => navigate({ ...params, page: 1, pageSize: Number(e.target.value) })}>
          {sizes.map(size => <option key={size}>{size}</option>)}
        </select>
      </label>
    </div>
    <div className="table-scroll" role="region" aria-label="Inventory columns" tabIndex={0}>
      <table aria-label="Supplier availability">
        <thead>{table.getHeaderGroups().map(group => <tr key={group.id}>
          {group.headers.map(({ id, column }) => {
            const order = column.getIsSorted()
            const title = String(column.columnDef.header)
            return <th scope="col" key={id} aria-sort={order ? (order === 'asc' ? 'ascending' : 'descending') : undefined}>
              {column.getCanSort() ? <button type="button" aria-label={'Sort by ' + title}
                onClick={column.getToggleSortingHandler()}>
                {title} <span aria-hidden="true">{order === 'asc' ? '↑' : order === 'desc' ? '↓' : '↕'}</span>
              </button> : title}
            </th>
          })}
        </tr>)}</thead>
        <tbody>{table.getRowModel().rows.map(row => <tr key={row.id}>
          {row.getVisibleCells().map(cell => <td key={cell.id}>
            {flexRender(cell.column.columnDef.cell, cell.getContext())}
          </td>)}
        </tr>)}</tbody>
      </table>
    </div>
    {!loading && !pages && <p className="hint">Try a different search or reset the filters.</p>}
    <div className="pager">
      {data && pages > 0 && <span>{beyond ? data.totalCount + ' results' : 'Page ' + params.page + ' of ' + pages}</span>}
      <button disabled={!data || !pages || params.page <= 1} onClick={() => go(1)}>First page</button>
      <button disabled={!data || !pages || params.page <= 1} onClick={() => go(params.page - 1)}>Previous page</button>
      <button disabled={!table.getCanNextPage()} onClick={() => go(params.page + 1)}>Next page</button>
      <button disabled={!pages || params.page === pages} onClick={() => go(pages)}>Last page</button>
    </div>
  </div>
}

function Availability({ params, scope, navigate }: Controls & { scope: string }) {
  const location = useLocation()
  const results = useRef<HTMLElement>(null)
  const cache = useQueryClient()
  const query = useQuery(inventoryQuery(scope, params))
  const failure = query.error instanceof OperationsError ? query.error : new OperationsError('unavailable')
  const [title, detail] = errors[failure.kind]
  function refresh() {
    results.current?.focus()
    void cache.invalidateQueries({ queryKey: inventoryKey(scope) })
  }
  function apply(next: InventoryParams) {
    results.current?.focus()
    navigate(next)
  }
  return <>
    <button className="refresh" disabled={query.isFetching} onClick={refresh}>Refresh</button>
    <Filters key={location.key} params={params} navigate={apply} />
    <section ref={results} tabIndex={-1} aria-label="Inventory results" aria-busy={query.isFetching}>
      {query.isError && !query.isFetching ? <div className="problem" role="alert">
        <h2>{title}</h2><p>{detail}</p>
        {failure.correlationId && <p className="request">Request ID <code>{failure.correlationId}</code></p>}
        <button className="button" onClick={refresh}>Retry</button>
      </div> : <ResultsTable params={params} navigate={navigate}
        data={query.isFetching ? undefined : query.data} loading={query.isFetching} />}
    </section>
  </>
}

export function Inventory({ scope }: { scope: string }) {
  const [search, setSearch] = useSearchParams()
  const params = readParams(search)
  return <div className="inventory">
    <div className="eyebrow">Operations</div>
    <h1 tabIndex={-1}>Supplier inventory</h1>
    <p>Last recorded supplier availability by warehouse. Quantities exclude internal stock.</p>
    {!localAccess(import.meta.env.DEV, location.origin) ? <h2>{errors.disabled[0]}</h2>
      : params ? <Availability params={params} scope={scope} navigate={next => setSearch(serialize(next))} />
      : <div className="problem" role="alert"><h2>Invalid inventory filters</h2><Link to="/inventory">Reset filters</Link></div>}
  </div>
}
