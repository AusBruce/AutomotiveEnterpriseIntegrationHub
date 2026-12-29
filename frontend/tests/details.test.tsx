import { afterEach, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import { App } from '../src/App'
import { reply } from './fixtures'
import { detail } from './detailFixture'
afterEach(cleanup)
const path = '/runs/'+detail.syncId+'?partnerCode=oem-a'
function open(body: unknown, status=200) {
  const fetch = vi.fn(async (_url:string, init:RequestInit) => reply(init, body,status))
  vi.stubGlobal('fetch',fetch)
  const shell=(scope:string)=><MemoryRouter initialEntries={[path]}><App scope={scope}/></MemoryRouter>
  const view=render(shell('reader'))
  return {fetch, change:()=>view.rerender(shell('other'))}
}
it('TC01–05 reads original identities, actual counts and stale receipt, lazily escapes malformed raw text',async()=>{
  const {fetch}=open(detail)
  await screen.findByText(detail.correlationId)
  for (const [label,value] of Object.entries({Partner:detail.partnerCode,'Delivery ID':detail.deliveryId,
    Ingestion:detail.ingestionStatus,'ERP delivery':detail.deliveryState}))
    expect(screen.getByText(label).nextElementSibling?.textContent).toBe(value)
  const processing = screen.getByRole('heading', {name:'Inventory processing'}).closest('section')!
  expect(Array.from(processing.querySelectorAll('dd'), cell => cell.textContent)).toEqual(['4','2','1','1'])
  expect(screen.getByText('Attempts').nextElementSibling?.textContent).toBe('3')
  expect(screen.getByText('Stale').nextElementSibling?.textContent).toBe('2')
  expect(fetch).toHaveBeenCalledTimes(1)
  const hostile='<script>alert(1)</script><img onerror="x">'
  fetch.mockImplementationOnce(async(_,init)=>reply(init,{partnerCode:'oem-a',syncId:detail.syncId,
    deliveryId:detail.deliveryId,kind:'raw',data:{sha256:'a'.repeat(64),byteLength:100,text:hostile,truncated:true,redacted:true}}))
  fireEvent.click(screen.getByRole('button',{name:'Inspect raw'}))
  await screen.findByText(hostile)
  expect(document.querySelector('pre img,pre script')).toBeNull()
  expect(screen.getByText(/Truncated/)).toBeTruthy()
})
it.each(['pending','confirmation_unknown','failed_permanent','no_items','not_recorded'])('TC03 %s has no confirmed receipt',async state=>{
  const absent=state==='not_recorded'
  open({...detail,deliveryState:state,deliveryId:absent?null:detail.deliveryId,
    delivery:absent?null:{...detail.delivery,deliveryState:state,receiptSummary:null}})
  await screen.findByText('No confirmed receipt')
})
it.each([401,403,404,503])('TC06 safe HTTP %i error',async status=>{
  open({message:'SYNTHETIC_PRIVATE'},status)
  expect(await screen.findByRole('alert')).toBeTruthy()
  expect(screen.queryByText('SYNTHETIC_PRIVATE')).toBeNull()
})
it('TC03 TC06 rejects mismatched delivery before displaying receipt',async()=>{
  open({...detail,delivery:{...detail.delivery,syncId:crypto.randomUUID()}})
  expect((await screen.findByRole('alert')).textContent).toContain('Invalid API response')
})

it('TC06 aborts an inspection and clears prior data when scope changes',async()=>{
  const {fetch,change}=open(detail)
  await screen.findByText(detail.correlationId)
  fetch.mockImplementationOnce(()=>new Promise(()=>{}))
  fireEvent.click(screen.getByRole('button',{name:'Inspect raw'}))
  const signal=fetch.mock.calls.at(-1)![1].signal!
  fetch.mockImplementationOnce(async(_,init)=>reply(init,{},403))
  change()
  expect(signal.aborted).toBe(true)
  expect(screen.queryByText(detail.correlationId)).toBeNull()
  await screen.findByText('Access denied')
})

it('TC03 rejects a receipt from another delivery even when its counters match',async()=>{
  const {fetch}=open(detail)
  await screen.findByText(detail.correlationId)
  fetch.mockImplementationOnce(async(_,init)=>reply(init,{kind:'receipt',syncId:detail.syncId,
    deliveryId:detail.deliveryId,partnerCode:detail.partnerCode,data:{...detail.delivery.receiptSummary,
      status:'completed',syncId:detail.syncId,partnerCode:detail.partnerCode,correlationId:detail.correlationId,
      payloadHash:detail.delivery.payloadHash,deliveryId:crypto.randomUUID()}}))
  fireEvent.click(screen.getByRole('button',{name:'Inspect receipt'}))
  expect((await screen.findByRole('alert')).textContent).toContain('Invalid API response')
  expect(document.querySelector('pre')).toBeNull()
})
