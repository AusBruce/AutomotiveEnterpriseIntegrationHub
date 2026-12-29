import { afterEach, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import { App } from '../src/App'
import { reply } from './fixtures'
import { mixed, emptyOverview } from './overviewFixture'
import { allowRead } from '../devProxy'

afterEach(()=>{ cleanup(); vi.unstubAllGlobals() })
const path = '/api/v1/operations/overview'
const shell = (scope='reader',search='') =>
  <MemoryRouter initialEntries={['/dashboard'+search]}><App scope={scope}/></MemoryRouter>

function setup(data:unknown,status=200,search='') {
  const fetch = vi.fn(async (_url:string,init:RequestInit)=>reply(init,data,status))
  vi.stubGlobal('fetch',fetch)
  const view = render(shell('reader',search))
  return {fetch,view}
}

it('TC01/03 uses the whole authorized aggregate and original UTC timestamps',async()=>{
  const {fetch}=setup(mixed)
  await screen.findByText('128')
  expect(fetch).toHaveBeenCalledTimes(1)
  expect(fetch.mock.calls[0]![0]).toBe(path)
  for (const [key,map] of [['ingestionStatus',mixed.ingestionCounts],['deliveryState',mixed.deliveryCounts]] as const)
    for (const [state,count] of Object.entries(map))
      expect(document.querySelector('a[href="/runs?'+key+'='+state+'"] strong')?.textContent).toBe(String(count))
  for (const time of [mixed.readAtUtc,mixed.lastSuccessfulObservationUtc,mixed.lastReceiptCompletedAtUtc])
    expect(document.querySelector('time[datetime="'+time+'"]')?.textContent).toContain('UTC')
  expect(screen.getByRole('link',{name:mixed.recentRuns[1]!.syncId}).getAttribute('href'))
    .toBe('/runs/'+mixed.recentRuns[1]!.syncId+'?partnerCode=oem-b')
})

it('TC02 shows real zero and unavailable times independently',async()=>{
  setup(emptyOverview)
  await screen.findByText('No runs in this scope')
  expect(screen.getAllByText('Unavailable')).toHaveLength(2)
  expect(screen.getAllByText('0')).toHaveLength(14)
})

it.each([
  {...mixed,totalRuns:127}, {...mixed,deliveryCounts:{...mixed.deliveryCounts,pending:-1}},
  {...mixed,lastReceiptCompletedAtUtc:undefined}, {...mixed,ingestionCounts:{failed:128}},
  {...mixed,recentRuns:[...mixed.recentRuns,mixed.recentRuns[0]]},
  {...mixed,recentRuns:[mixed.recentRuns[0],mixed.recentRuns[0]]},
  {...mixed,readAtUtc:'yesterday'}, {...mixed,deliveryCounts:{...mixed.deliveryCounts,delivered:99}},
])('TC02/06 fails closed on an invalid overview %#',async data=>{
  setup(data)
  expect((await screen.findByRole('alert')).textContent).toContain('Invalid API response')
  expect(screen.queryByText(mixed.recentRuns[0]!.syncId)).toBeNull()
})

it.each([[401,'Authentication required'],[403,'Access denied'],[503,'API unavailable']] as const)(
  'TC05/06 safe failure %s and explicit retry',async(status,title)=>{
    const {fetch}=setup({message:'PRIVATE'},status)
    expect((await screen.findByRole('alert')).textContent).toContain(title)
    expect(document.body.textContent).not.toContain('PRIVATE')
    fetch.mockImplementationOnce(async(_,init)=>reply(init,emptyOverview))
    fireEvent.click(screen.getByRole('button',{name:'Retry'}))
    await screen.findByText('No runs in this scope')
    expect(fetch).toHaveBeenCalledTimes(2)
  })

it('TC05/06 aborts old scope and never shows stale data after denial',async()=>{
  const {fetch,view}=setup(mixed)
  await screen.findByText('128')
  let finish!:()=>void
  fetch.mockImplementationOnce((_,init)=>new Promise(resolve=>{finish=()=>resolve(reply(init,mixed))}))
  fireEvent.click(screen.getByRole('button',{name:'Refresh'}))
  await screen.findByText('Loading overview…')
  expect(screen.queryByText('128')).toBeNull()
  const signal=fetch.mock.calls.at(-1)![1].signal!
  fetch.mockImplementationOnce(async(_,init)=>reply(init,{},403))
  view.rerender(shell('different'))
  await screen.findByRole('alert')
  expect(signal.aborted).toBe(true)
  finish()
  await waitFor(()=>expect(screen.queryByText('128')).toBeNull())
})

it('TC04/06 rejects a different partner in the recent work',async()=>{
  const {fetch}=setup(mixed,200,'?partnerCode=oem-a')
  await screen.findByRole('alert')
  expect(fetch.mock.calls[0]![0]).toBe(path+'?partnerCode=oem-a')
  expect(screen.queryByText('128')).toBeNull()
})

it('TC06 rejects invalid filters before fetching or proxying',()=>{
  const {fetch}=setup(mixed,200,'?partnerCode=oem-a&partnerCode=oem-b')
  expect(screen.getByRole('alert')).toBeTruthy()
  expect(fetch).not.toHaveBeenCalled()
  const host='127.0.0.1:5173'
  for (const suffix of ['', '?partnerCode=oem-a','?partnerCode=oem-b'])
    expect(allowRead('GET',path+suffix,host)).toBe(true)
  for (const suffix of ['?partnerCode=oem-c','?partnerCode=oem-a&partnerCode=oem-b','?url=x','/extra'])
    expect(allowRead('GET',path+suffix,host)).toBe(false)
  expect(allowRead('POST',path,host)).toBe(false)
})

it('TC05 sync invalidates the cached overview without assuming ERP confirmation',async()=>{
  const {list,run,summary}=await import('./supplierFixtures')
  let reads=0
  vi.stubGlobal('fetch',async(url:string,init:RequestInit)=>{
    if (url===path) {
      reads++
      return reply(init, reads===1 ? emptyOverview : {...emptyOverview,totalRuns:1,
        ingestionCounts:{...emptyOverview.ingestionCounts,partially_succeeded:1},
        deliveryCounts:{...emptyOverview.deliveryCounts,confirmation_unknown:1},recentRuns:[run]})
    }
    if (init.method==='GET') return reply(init,list)
    const result=reply(init,summary)
    result.headers.set('X-Correlation-ID',summary.correlationId)
    return result
  })
  render(shell())
  await screen.findByText('No runs in this scope')
  fireEvent.click(screen.getByRole('link',{name:'Suppliers'}))
  fireEvent.click(await screen.findByRole('button',{name:'Sync now'}))
  await screen.findByText(summary.syncId)
  fireEvent.click(screen.getByRole('link',{name:'Dashboard'}))
  await screen.findByRole('link',{name:'Confirmation unknown 1'})
  expect(screen.getByRole('link',{name:'Confirmed 0'})).toBeTruthy()
  expect(reads).toBe(2)
})

it('TC06 hides the cached aggregate when a refresh is denied',async()=>{
  const {fetch}=setup(mixed)
  await screen.findByText('128')
  fetch.mockImplementationOnce(async(_,init)=>reply(init,{},403))
  fireEvent.click(screen.getByRole('button',{name:'Refresh'}))
  await screen.findByRole('alert')
  expect(screen.queryByText('128')).toBeNull()
  expect(screen.queryByRole('table')).toBeNull()
})
