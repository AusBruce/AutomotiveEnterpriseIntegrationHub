// TC-01..04, 06, 08, 09. Every response comes from the native stack.
import assert from 'node:assert/strict'
import { text } from 'node:stream/consumers'
import { chromium, expect } from '@playwright/test'
import { delegatedProxy } from './delegatedProxy.mjs'

const { port, token, stage, rows, variants } = JSON.parse(await text(process.stdin))
const origin = 'http://127.0.0.1:5173'
const pending = new Map()
const syncs = []
const posts = []

async function inventory(page) {
  await page.goto(origin + '/inventory')
  if (stage === 'unavailable') {
    await expect(page.getByRole('alert')).toContainText('API unavailable')
    await expect(page.getByRole('table')).toHaveCount(0)
    return
  }
  const table = page.locator('tbody tr')
  await expect(table).toHaveCount(rows.length)
  const refresh = page.waitForResponse(r => r.url().includes('/operations/supplier-inventory'))
  await page.getByRole('button', {name:'Refresh'}).press('Enter')
  assert.equal((await refresh).status(), 200)
  for (const [partner, sku, warehouse, quantity] of rows) {
    const row = table.filter({hasText:partner}).filter({hasText:sku}).filter({hasText:warehouse})
    await expect(row.locator('.quantity')).toHaveText(String(quantity))
    if (partner === 'oem-a' && sku === 'BRK-001' && stage !== 'seed')
      await expect(row).toContainText('129.99 AUD')
  }
}

async function syncBoth(page) {
  await page.goto(origin + '/dashboard')
  await expect(page.getByText('No runs in this scope')).toBeVisible()
  await page.goto(origin)
  await page.getByRole('link', {name:'Manage suppliers'}).press('Enter')
  await expect(page.getByRole('article')).toHaveCount(2)
  for (const partner of ['oem-a', 'oem-b']) {
    const card = page.getByRole('article').filter({hasText:partner})
    const reply = page.waitForResponse(origin + '/api/v1/inventory/' + partner + '/sync')
    await card.getByRole('button', {name:'Sync now'}).dblclick()
    const response = await reply
    assert.equal(response.status(), 200)
    const summary = await response.json()
    assert.equal(summary.partnerCode, partner)
    await expect(card.locator('.sync-result')).toContainText(summary.syncId)
    await expect(card.locator('.sync-result')).toContainText(summary.correlationId)
    syncs.push({summary, key:response.request().headers()['idempotency-key']})
  }
  assert.equal(posts.length, 2)
}

async function history(page) {
  await page.goto(origin + '/dashboard')
  await expect(page.locator('.dash-summary strong')).toHaveText('5')
  for (const [state, count] of [['delivered', 3], ['no_items', 1], ['not_applicable', 1]])
    await expect(page.locator('a[href="/runs?deliveryState=' + state + '"] strong')).toHaveText(String(count))
  await page.goto(origin + '/runs?partnerCode=oem-a&pageSize=2')
  await expect(page.getByText('Page 1 of 2')).toBeVisible()
  await page.getByRole('button', {name:'Next'}).press('Enter')
  await expect(page.getByText('Page 2 of 2')).toBeVisible()
  const cases = [
    ['partially_succeeded', 'delivered', [3, 1, 1, 1], ['raw', 'canonical', 'rejections']],
    ['succeeded', 'no_items', [0, 0, 0, 0], []],
    ['failed', 'not_applicable', [1, 0, 0, 1], ['raw', 'rejections']],
  ]
  for (const [index, id] of variants.entries()) {
    const [status, state, counts, kinds] = cases[index]
    await page.goto(origin + '/runs?partnerCode=oem-a')
    const row = page.getByRole('row').filter({hasText:id})
    await expect(row.locator('.state')).toHaveText([status, state])
    for (const [i, name] of ['Received', 'Accepted', 'Filtered', 'Rejected'].entries())
      await expect(row).toContainText(name + ' ' + counts[i])
    await row.getByRole('link', {name:id}).press('Enter')
    const facts = page.locator('.facts div')
    for (const [name, value] of [['Sync ID', id], ['Ingestion', status], ['ERP delivery', state]])
      await expect(facts.filter({has:page.getByText(name, {exact:true})}).locator('dd')).toHaveText(value)
    const processing = page.locator('section').filter({has:page.getByText('Inventory processing', {exact:true})})
    await expect(processing.locator('dd')).toHaveText(counts.map(String))
    if (state !== 'delivered') await expect(page.getByText('No confirmed receipt')).toBeVisible()
    for (const kind of kinds) {
      await page.getByRole('button', {name:'Inspect ' + kind}).press('Enter')
      await expect(page.locator('pre[aria-label="' + kind + ' evidence"]')).toBeVisible()
      if (kind === 'rejections') {
        const panel = page.locator('.inspection').filter({has:page.getByRole('button', {name:'Close rejections'})})
        await expect(panel).toContainText('1 records · Page 1')
      }
    }
  }
}

const vite = await delegatedProxy(port, pending)
try {
  const browser = await chromium.launch({channel:'chrome'})
  try {
    const page = await browser.newPage()
    page.setDefaultTimeout(15_000)
    await page.route('**/api/**', route => {
      const request = route.request()
      const url = new URL(request.url())
      const method = request.method()
      const headers = request.headers()
      assert.equal(url.origin, origin)
      assert.ok(!headers.authorization && !headers.cookie)
      if (method === 'POST') {
        assert.equal(stage, 'seed')
        assert.match(url.pathname, /^\/api\/v1\/inventory\/oem-[ab]\/sync$/)
        assert.equal(request.postData(), '{}')
        assert.ok(/^[a-f0-9-]{36}$/.test(headers['idempotency-key']))
        posts.push(url.pathname)
      } else {
        assert.equal(method, 'GET')
        assert.ok(url.pathname.startsWith('/api/v1/operations/'))
      }
      const id = headers['x-correlation-id']
      assert.match(id, /^[a-f0-9-]{36}$/)
      pending.set(id, {token, method, path:url.pathname + url.search})
      return route.continue()
    })
    await inventory(page)
    if (stage === 'variants') await history(page)
    if (stage === 'seed') await syncBoth(page)
    if (stage === 'zero') {
      await page.goto(origin + '/runs/' + variants[0] + '?partnerCode=oem-a')
      const reply = page.waitForResponse(r => r.url().includes('/artifacts/raw?'))
      await page.getByRole('button', {name:'Inspect raw'}).press('Enter')
      const {data} = await (await reply).json()
      assert.ok(data.redacted && !data.text.includes('onerror'))
      const preview = page.locator('pre[aria-label="raw evidence"]')
      await expect(preview).toHaveText(data.text)
      await expect(preview.locator('*')).toHaveCount(0)
    }
    process.stdout.write(JSON.stringify(syncs))
  } finally { await browser.close() }
} finally { await vite.close() }
