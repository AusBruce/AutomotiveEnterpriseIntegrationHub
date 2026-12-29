import { afterEach, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import { App } from '../src/App'
import { detail } from './detailFixture'
import { run } from './supplierFixtures'
import { reply } from './fixtures'
import { allowRead, allowWrite } from '../devProxy'

// jsdom lacks native dialog methods. Chrome exercises focus, Escape and keyboard submission.
HTMLDialogElement.prototype.showModal = function () { this.open = true }
HTMLDialogElement.prototype.close = function () { this.open = false }

const base = '/api/v1/operations/deliveries/' + detail.deliveryId
const due = { ...detail.delivery, deliveryState:'confirmation_unknown', receiptSummary:null,
  autoEnabled:false, attempt:7, automaticCycles:3, nextEligibleAtUtc:run.acceptedAtUtc, code:'lookup_unavailable' }

afterEach(() => { cleanup(); sessionStorage.clear(); vi.unstubAllGlobals() })

function setup(initial: unknown = due, rows = [run]) {
  let current = initial
  const post = vi.fn(async (init:RequestInit): Promise<Response> => reply(init, {}, 503))
  const request = vi.fn(async (url:string, init:RequestInit) => {
    if (init.method === 'POST') return post(init)
    if (url.includes('/runs?')) return reply(init,{items:rows,page:1,pageSize:10,totalPages:1,totalCount:rows.length})
    return reply(init,current)
  })
  vi.stubGlobal('fetch',request)
  render(<MemoryRouter initialEntries={['/deliveries']}><App scope="operator"/></MemoryRouter>)
  return { post, request, change(value:unknown) { current = value } }
}
async function press(name:string) {
  const button = await screen.findByRole('button',{name})
  fireEvent.click(button)
  return button
}
async function confirm() {
  await press('Reconcile')
  return press('Confirm reconciliation')
}
function grant(init:RequestInit) {
  return {partnerCode:'oem-a',syncId:run.syncId,deliveryId:run.deliveryId,...JSON.parse(String(init.body)),
    grantedAtUtc:run.acceptedAtUtc,outcome:'granted'}
}

it.each([
  ['pending',{},'Awaiting processing'],['in_progress',{},'Busy'],['failed_permanent',{},'Permanent failure'],
  ['no_items',{},'No items'],['confirmation_unknown',{quarantined:true},'Quarantined'],
  ['retry_pending',{autoEnabled:true,automaticCycles:2},'Automatic recovery'],
  ['retry_pending',{nextEligibleAtUtc:'2099-01-01T00:00:00Z'},'Waiting until due'],
  ['retry_pending',{nextEligibleAtUtc:null},'Timing unavailable'],
] as const)('TC01 blocks %s with %j',async (deliveryState,changes,label)=>{
  setup({...due,deliveryState,...changes})
  await screen.findByText(label)
  expect(screen.queryByRole('button',{name:/^(Retry|Reconcile)$/})).toBeNull()
})

it('TC02 TC06 retries only the original attempt, reads back the result and distinguishes stale stock',async()=>{
  const {post,request,change}=setup({...due,deliveryState:'retry_pending'})
  post.mockImplementationOnce(async init=>{
    change({...detail.delivery,attempt:8})
    return reply(init,grant(init))
  })
  await press('Retry')
  await press('Confirm retry')
  await screen.findByText('Delivery confirmed')
  expect(screen.getByText(/No stock changes/)).toBeTruthy()
  expect(screen.getByText('Stale').nextElementSibling?.textContent).toBe('2')
  const calls=request.mock.calls.filter(([,init])=>init.method==='POST')
  expect(calls).toHaveLength(1)
  expect(calls[0]![0]).toBe(base+'/recoveries?partnerCode=oem-a')
  expect(JSON.parse(String(calls[0]![1].body))).toEqual({expectedAttempt:7,actionId:expect.stringMatching(/^[a-f0-9-]{36}$/)})
  expect(new Headers(calls[0]![1].headers).has('Idempotency-Key')).toBe(false)
  expect(request.mock.calls.filter(([url])=>url===base+'?partnerCode=oem-a')).toHaveLength(2)
  expect(request.mock.calls.filter(([url])=>url.includes('/runs?')).length).toBeGreaterThan(1)
})

it('TC03 TC04 prevents duplicates across navigation and never treats a grant as confirmation',async()=>{
  const {post}=setup()
  let finish!:()=>void
  post.mockImplementationOnce(init=>new Promise(resolve=>{finish=()=>resolve(reply(init,grant(init)))}))
  await screen.findByText(/Reconciliation checks/)
  const submit=await confirm()
  fireEvent.click(submit)
  await screen.findByText(/Checking recovery/)
  fireEvent.click(screen.getByRole('link',{name:'Workspace'}))
  fireEvent.click(screen.getAllByRole('link',{name:'Failed deliveries'})[0]!)
  await screen.findByText(/Checking recovery/)
  expect(post).toHaveBeenCalledTimes(1)
  finish()
  await screen.findByText(/Recovery granted/)
  expect(screen.queryByText('Delivery confirmed')).toBeNull()
  expect(screen.queryByRole('button',{name:'Reconcile'})).toBeNull()
})

it.each([
  [401,'unauthorized','Authentication required'],[403,'forbidden','Access denied'],
  [400,'invalid_request','Request rejected'],[404,'not_found','Delivery unavailable'],
  [409,'stale_attempt','Attempt changed'],[409,'recovery_busy','Recovery busy'],
  [409,'action_conflict','Action conflict'],[409,'recovery_ineligible','Recovery unavailable'],
  [502,'invalid_evidence','Evidence integrity'],[503,'storage_unavailable','Outcome uncertain'],
  [504,'timeout','Outcome uncertain'],
] as const)('TC05 TC07 handles %s %s without retries',async(status,code,message)=>{
  const {post}=setup()
  post.mockImplementationOnce(async init=>reply(init,{code,message:'PRIVATE',
    correlationId:new Headers(init.headers).get('X-Correlation-ID')},status))
  await confirm()
  expect((await screen.findByRole('alert')).textContent).toContain(message)
  expect(document.body.textContent).not.toContain('PRIVATE')
  expect(post).toHaveBeenCalledTimes(1)
  if (status===403) expect(screen.queryByRole('button',{name:'Reconcile'})).toBeNull()
})

it('TC04 TC05 reuses the identical intent after loss and rejects a mismatched grant',async()=>{
  const {post}=setup()
  post.mockRejectedValueOnce(new Error('lost')).mockImplementationOnce(async init=>
    reply(init,{...grant(init),syncId:crypto.randomUUID()}))
  await confirm()
  await screen.findByRole('alert')
  await confirm()
  await waitFor(()=>expect(post).toHaveBeenCalledTimes(2))
  expect(post.mock.calls[0]![0].body).toBe(post.mock.calls[1]![0].body)
  expect((await screen.findByRole('alert')).textContent).toContain('Outcome uncertain')
})

it.each([{partnerCode:'oem-b'},{syncId:crypto.randomUUID()},{receiptSummary:null},
  {receiptSummary:{...detail.delivery.receiptSummary,received:4}}])('TC06 TC07 rejects inconsistent evidence %j',async changes=>{
  setup({...detail.delivery,...changes})
  await screen.findByRole('alert')
  expect(screen.queryByText('Delivery confirmed')).toBeNull()
})

it('TC07 allows only scoped delivery routes at the loopback proxy',()=>{
  const host='127.0.0.1:5173'
  const headers={host,origin:'http://'+host,'content-type':'application/json','x-correlation-id':crypto.randomUUID()}
  expect(allowRead('GET',base+'?partnerCode=oem-a',host)).toBe(true)
  expect(allowWrite('POST',base+'/recoveries?partnerCode=oem-b',headers)).toBe(true)
  for (const query of ['','?partnerCode=oem-c','?partnerCode=oem-a&partnerCode=oem-b','?partnerCode=oem-a&url=x']) {
    expect(allowRead('GET',base+query,host)).toBe(false)
    expect(allowWrite('POST',base+'/recoveries'+query,headers)).toBe(false)
  }
})

it('TC04 a delayed grant cannot update another selected delivery',async()=>{
  const second={...run,deliveryId:crypto.randomUUID(),syncId:crypto.randomUUID()}
  const {post,change}=setup(due,[run,second])
  let finish!:()=>void
  post.mockImplementationOnce(init=>new Promise(resolve=>{finish=()=>resolve(reply(init,grant(init)))}))
  await confirm()
  await screen.findByText(/Checking recovery/)
  change({...due,deliveryId:second.deliveryId,syncId:second.syncId,deliveryState:'failed_permanent'})
  fireEvent.click(screen.getByText(second.deliveryId))
  await screen.findByText('Permanent failure')
  change({...detail.delivery,attempt:8})
  finish()
  await waitFor(()=>expect(screen.getByRole('link',{name:second.syncId})).toBeTruthy())
  expect(screen.queryByText('Delivery confirmed')).toBeNull()
  expect(screen.queryByText(/Recovery granted/)).toBeNull()
})

it('TC05 rejects a grant with an unrelated correlation echo',async()=>{
  const {post}=setup()
  post.mockImplementationOnce(async init=>reply({headers:{'X-Correlation-ID':crypto.randomUUID()}},grant(init)))
  await confirm()
  expect((await screen.findByRole('alert')).textContent).toContain('Outcome uncertain')
})

it('TC06 invalidates matching detail, list, overview and stock without touching unrelated scopes',async()=>{
  const {createCache}=await import('../src/queries')
  const {refreshRelated}=await import('../src/recovery')
  const cache=createCache()
  const prefix=['operations','v1','operator']
  const affected=[['run-detail','operator','oem-a',run.syncId],[...prefix,'runs',{}],
    [...prefix,'overview'],[...prefix,'supplier-inventory',{partnerCode:'oem-a'}]]
  const unaffected=[['run-detail','operator','oem-a',crypto.randomUUID()],
    ['operations','v1','other','runs',{}],[...prefix,'supplier-inventory',{partnerCode:'oem-b'}]]
  for (const key of [...affected,...unaffected]) cache.setQueryData(key,1)
  await refreshRelated(cache,'operator',{...run,partnerCode:'oem-a',ingestionStatus:'partially_succeeded',deliveryState:'confirmation_unknown'},true)
  for (const key of affected) expect(cache.getQueryState(key)?.isInvalidated).toBe(true)
  for (const key of unaffected) expect(cache.getQueryState(key)?.isInvalidated).toBe(false)
  cache.clear()
})

it('TC03 TC06 refuses confirmation when the frozen hash changes on refresh',async()=>{
  const {post,change}=setup()
  post.mockImplementationOnce(async init=>{
    change({...detail.delivery,attempt:8,payloadHash:'b'.repeat(64)})
    return reply(init,grant(init))
  })
  await confirm()
  expect((await screen.findByRole('alert')).textContent).toContain('Invalid API response')
  expect(screen.queryByText('Delivery confirmed')).toBeNull()
})

it('TC05 TC07 hides the recovery action for corrupt evidence',async()=>{
  const {post}=setup()
  post.mockImplementationOnce(async init=>reply(init,{code:'invalid_evidence',
    correlationId:new Headers(init.headers).get('X-Correlation-ID')},502))
  await confirm()
  await screen.findByRole('alert')
  expect(screen.queryByRole('button',{name:'Reconcile'})).toBeNull()
})
