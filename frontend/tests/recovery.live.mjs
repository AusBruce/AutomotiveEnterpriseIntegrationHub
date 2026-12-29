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
    const page = await browser.newPage({viewport:{width:1440,height:1050}})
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
        assert.ok([root+'runs',delivery,root+'supplier-inventory',root+'overview'].includes(url.pathname))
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
    // 011G TC01/03/05/06. Read the scoped aggregate before and after recovery
    // in the same session. Returning after mutation must refetch even a fresh cache.
    const dashboard = page.getByRole('link',{name:'Dashboard',exact:true})
    async function overview(trigger,expected) {
      const response = page.waitForResponse(origin+root+'overview')
      await trigger()
      const result = await response
      assert.equal(result.status(),200)
      const data = await result.json()
      assert.ok(data.recentRuns.every(row=>row.partnerCode==='oem-a'))
      assert.equal(data.recentRuns.find(row=>row.syncId===sync).deliveryState,expected)
      await expect(page.locator('.dash-summary strong')).toHaveText(String(data.totalRuns))
      for (const [key,counts] of [['ingestionStatus',data.ingestionCounts],['deliveryState',data.deliveryCounts]]) {
        for (const [value,n] of Object.entries(counts)) {
          await expect(page.locator('a[href="/runs?'+key+'='+value+'"] strong')).toHaveText(String(n))
        }
      }
      for (const stamp of [data.readAtUtc,data.lastSuccessfulObservationUtc,data.lastReceiptCompletedAtUtc])
        await expect(page.locator('time[datetime="'+stamp+'"]').first()).toBeVisible()
      await expect(page.getByRole('link',{name:sync})).toBeVisible()
      return data
    }
    await overview(()=>dashboard.click(),state)
    const before = await overview(()=>button('Refresh').press('Enter'),state)
    await page.getByRole('link',{name:'Failed deliveries',exact:true}).click()
    if (state!=='confirmation_unknown') await page.getByLabel('Delivery state').selectOption(state)
    await submit(200)
    await expect(panel.getByText('Delivery confirmed')).toBeVisible()
    await expect(panel.getByText('Updated',{exact:true}).locator('..').locator('dd')).toHaveText('1')
    await expect(panel.locator('dd').first()).toHaveText(id)
    assert.equal(posts.length,3)
    const after = await overview(()=>dashboard.click(),'delivered')
    assert.equal(after.totalRuns,before.totalRuns)
    assert.deepEqual(after.ingestionCounts,before.ingestionCounts)
    assert.equal(after.deliveryCounts.delivered,before.deliveryCounts.delivered+1)
    assert.equal(after.deliveryCounts[state],before.deliveryCounts[state]-1)
    if (!process.env.CI) await page.screenshot({path:'test-results/overview-live.png',fullPage:true})
    await page.getByLabel('Partner scope').selectOption('oem-b')
    await expect(page.getByRole('alert')).toContainText('Access denied')
    await expect(page.getByRole('table')).toHaveCount(0)
    console.error('011G scoped overview, UTC, refresh, recovery and denial passed',state,after.totalRuns)
    await page.getByRole('link',{name:'Inventory',exact:true}).click()
    const row = page.getByRole('row').filter({hasText:'BRK-001'}).filter({hasText:'MEL'})
    await expect(row.locator('.quantity')).toHaveText(String(quantity))
    console.log(JSON.stringify({actionId:posts.at(-1).actionId}))
  } finally { await browser.close() }
} finally { await vite.close() }
