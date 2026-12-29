// Test-only delegation. Only exact observed requests can receive a fixture token.
import assert from 'node:assert/strict'
import { text } from 'node:stream/consumers'
import { chromium, expect } from '@playwright/test'
import { createServer } from 'vite'

const { port, reader, operator, id, sync, attempt, state, quantity } = JSON.parse(await text(process.stdin))
const origin = 'http://127.0.0.1:5173'
const root = '/api/v1/operations/'
const delivery = root + 'deliveries/' + id
const post = delivery + '/recoveries?partnerCode=oem-a'
const pending = new Map()
const vite = await createServer({logLevel:'error',server:{proxy:{'/api/':{
  target:'http://127.0.0.1:'+port,
  configure(proxy) {
    proxy.on('proxyReq',(outgoing, req)=>{
      const key = req.headers['x-correlation-id']
      const entry = pending.get(key)
      if (entry && entry.method === req.method && entry.path === req.url) {
        pending.delete(key)
        outgoing.setHeader('Authorization','Bearer '+entry.token)
      }
    })
  },
}}}})
await vite.listen()
try {
  const browser = await chromium.launch({channel:'chrome'})
  try {
    const page = await browser.newPage()
    page.setDefaultTimeout(20000)
    let phase = 'revoked'
    const posts = []
    await page.route('**/api/**', async route=>{
      const req = route.request()
      const url = new URL(req.url())
      const path = url.pathname+url.search
      assert.equal(url.origin,origin)
      assert.ok(!req.headers().authorization && !req.headers().cookie)
      const method = req.method()
      const key = req.headers()['x-correlation-id']
      assert.match(key,/^[a-f0-9-]{36}$/)
      pending.set(key,{method,path,token:phase==='revoked'?reader:operator})
      if (method==='GET') {
        assert.ok([root+'runs',delivery,root+'supplier-inventory'].includes(url.pathname))
        return route.continue()
      }
      assert.equal(method,'POST')
      assert.equal(path,post)
      const body = req.postDataJSON()
      assert.deepEqual(body,{expectedAttempt:attempt,actionId:body.actionId})
      assert.match(body.actionId,/^[a-f0-9-]{36}$/)
      posts.push(body)
      // Simulate a stale client at the boundary, after checking the real UI body.
      if (phase==='stale') return route.continue({postData:JSON.stringify({...body,expectedAttempt:1})})
      return route.continue()
    })
    await page.goto(origin+'/deliveries')
    if (state!=='confirmation_unknown') await page.getByLabel('Delivery state').selectOption(state)
    const action = state==='confirmation_unknown'?'Reconcile':'Retry'
    const button = name=>page.getByRole('button',{name,exact:true})
    const panel = page.getByRole('region',{name:'Original delivery'})
    async function submit(status) {
      await expect(panel.getByRole('link',{name:sync})).toBeVisible()
      await expect(panel.locator('dd').first()).toHaveText(id)
      await button(action).press('Enter')
      const response = page.waitForResponse(origin+post)
      await page.getByRole('dialog').getByRole('button',{name:/Confirm/}).press('Enter')
      assert.equal((await response).status(),status)
    }
    await submit(403)
    await expect(page.getByRole('alert')).toContainText('Access denied')
    await expect(button(action)).toHaveCount(0)
    phase='stale'
    await page.reload()
    if (state!=='confirmation_unknown') await page.getByLabel('Delivery state').selectOption(state)
    await submit(409)
    await expect(page.getByRole('alert')).toContainText('Attempt changed')
    phase='authorized'
    await submit(200)
    await expect(panel.getByText('Delivery confirmed')).toBeVisible()
    await expect(panel.getByText('Updated',{exact:true}).locator('..').locator('dd')).toHaveText('1')
    await expect(panel.locator('dd').first()).toHaveText(id)
    assert.equal(posts.length,3)
    await page.getByRole('link',{name:'Inventory',exact:true}).click()
    const row = page.getByRole('row').filter({hasText:'BRK-001'}).filter({hasText:'MEL'})
    await expect(row.locator('.quantity')).toHaveText(String(quantity))
    console.log(JSON.stringify({actionId:posts.at(-1).actionId}))
  } finally { await browser.close() }
} finally { await vite.close() }
