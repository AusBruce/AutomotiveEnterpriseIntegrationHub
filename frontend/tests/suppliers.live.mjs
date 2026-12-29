// Private test fixture. The application never receives the delegated credentials.
import assert from 'node:assert/strict'
import { text } from 'node:stream/consumers'
import { chromium, expect } from '@playwright/test'
import { createServer } from 'vite'

const { port, reader, manager, inspector } = JSON.parse(await text(process.stdin))
const origin = 'http://127.0.0.1:5173'
const directory = '/api/v1/operations/suppliers'
const runs = '/api/v1/operations/runs'
const sync = '/api/v1/inventory/oem-a/sync'
const settings = directory + '/oem-a/settings'
const pending = new Map()
const vite = await createServer({
  logLevel: 'error',
  server: { proxy: { '/api/': {
    target: 'http://127.0.0.1:' + port,
    configure(proxy) {
      proxy.on('proxyReq', (outgoing, request) => {
        const id = request.headers['x-correlation-id']
        const grant = pending.get(id)
        if (grant && grant.method === request.method && grant.path === request.url) {
          pending.delete(id)
          outgoing.setHeader('Authorization', 'Bearer ' + grant.token)
        }
      })
    },
  } } },
})
await vite.listen()
try {
  const browser = await chromium.launch({ channel: 'chrome' })
  try {
    const attempts = []
    async function session(token, history = false) {
      const page = await browser.newPage()
      page.setDefaultTimeout(20_000)
      await page.route(origin + '/api/**', async route => {
        const request = route.request()
        const url = new URL(request.url())
        const method = request.method()
        const headers = request.headers()
        assert.ok(!headers.authorization && !headers.cookie)
        if (history) {
          assert.equal(method, 'GET')
          const known = attempts.some(({summary}) => {
            const detail = runs + '/' + summary.syncId
            return url.searchParams.get('partnerCode') === 'oem-a' && (url.pathname === detail ||
              ['raw','canonical','rejections','receipt'].some(kind => url.pathname === detail + '/artifacts/' + kind))
          })
          assert.ok(url.pathname === runs || known)
        } else assert.ok((method === 'GET' && url.pathname === directory) ||
          (method === 'PUT' && url.pathname === settings) || (method === 'POST' && url.pathname === sync))
        const id = headers['x-correlation-id']
        assert.match(id, /^[a-f0-9-]{36}$/)
        pending.set(id, { token, method, path: url.pathname + url.search })
        if (method !== 'POST' || token !== manager) return route.continue()
        assert.equal(request.postData(), '{}')
        const key = headers['idempotency-key']
        assert.ok(/^[a-f0-9-]{36}$/.test(key))
        const response = await route.fetch({ maxRedirects: 0 })
        assert.equal(response.status(), 200)
        const summary = await response.json()
        attempts.push({ key, summary })
        // Lose only the first reply, after the real service committed the result.
        if (attempts.length === 1) return route.abort('failed')
        await route.fulfill({ response })
      })
      if (history) {
        await page.goto(origin + '/runs?partnerCode=oem-a')
        return page
      }
      await page.goto(origin)
      await page.getByRole('link', { name: 'Manage suppliers' }).press('Enter')
      await expect(page.getByRole('heading', { level: 1 })).toBeFocused()
      await expect(page.getByRole('article')).toHaveCount(1)
      await expect(page.getByRole('article')).toContainText('oem-a')
      await expect(page.locator('body')).not.toContainText('oem-b')
      return page
    }

    const denied = await session(reader)
    for (const [name, path] of [['Disable supplier', settings], ['Sync now', sync]]) {
      const response = denied.waitForResponse(origin + path)
      const button = denied.getByRole('button', { name })
      await button.click()
      assert.equal((await response).status(), 403)
      await expect(denied.getByRole('alert').first()).toContainText('Access denied')
      await expect(button).toBeDisabled()
      await expect(denied.getByText('Enabled', { exact: true })).toBeVisible()
    }
    await denied.close()

    // TC05/06. A separate read-only tab observes the existing supplier journey.
    const history = await session(reader, true)
    const initialUrl = history.url()
    await expect(history.getByText(/No matching runs/)).toBeVisible()
    async function refresh(total) {
      const response = history.waitForResponse(r => r.url().startsWith(origin + runs + '?'))
      await history.getByRole('button', { name: 'Refresh' }).click()
      const data = await (await response).json()
      assert.equal(history.url(), initialUrl)
      assert.equal(data.totalCount, total)
      await expect(history.getByRole('status')).toHaveText(total + ' matching run' + (total === 1 ? '' : 's'))
      for (const item of data.items) {
        const row = history.getByRole('row').filter({ hasText: item.syncId })
        assert.equal(item.partnerCode, 'oem-a')
        await expect(row).toContainText(item.ingestionStatus)
        await expect(row).toContainText(item.deliveryState)
        await expect(row).toContainText('Accepted ' + item.counts.accepted)
      }
      return data.items
    }

    const page = await session(manager)
    const button = name => page.getByRole('button', { name, exact: true })
    const search = page.getByRole('searchbox')
    await search.fill('no matches %_')
    await search.press('Enter')
    await expect(page.getByText('No matching suppliers')).toBeVisible()
    await expect(page.getByRole('region', { name: 'Supplier results' })).toBeFocused()
    await page.goBack()
    await expect(search).toHaveValue('')
    await button('Sync now').dblclick()
    await expect(page.getByRole('alert')).toContainText('outcome unknown')
    assert.equal(attempts.length, 1)
    async function firstState() {
      const [first] = await refresh(1)
      assert.equal(first.syncId, attempts[0].summary.syncId)
      return first.deliveryState
    }
    const polling = { timeout: 30000, intervals: [500, 1000] }
    await expect.poll(firstState, polling).toBe('confirmation_unknown')
    process.stdout.write('confirmation_unknown\n')
    await expect.poll(firstState, polling).toBe('delivered')
    await page.reload()
    await button('Retry same sync').press('Enter')
    const status = page.locator('.sync-result')
    await expect(status).toContainText(attempts[0].summary.syncId)
    await expect(status).toContainText(attempts[0].summary.correlationId)
    assert.equal(attempts.length, 2)
    await button('New sync').click()
    await button('Confirm new sync').click()
    await expect(status).toContainText('Ingestion succeeded')
    await expect(status).not.toContainText(attempts[0].summary.syncId)
    await expect(status).toContainText(attempts[2].summary.syncId)
    const latest = await refresh(2)
    assert.equal(latest[0].syncId, attempts[2].summary.syncId)
    let confirmed
    await expect.poll(async () => {
      confirmed = await refresh(2)
      return confirmed.map(r => r.deliveryState)
    },
      { timeout: 30000, intervals: [1000] }).toEqual(['delivered', 'delivered'])
    await history.getByRole('link', { name: latest[0].syncId }).press('Enter')
    await history.getByRole('button', { name: 'Inspect raw' }).click()
    await expect(history.getByRole('alert')).toContainText('Access denied')
    const inspect = await session(inspector, true)
    await inspect.getByRole('link', { name: latest[0].syncId }).press('Enter')
    await expect(inspect.getByText(latest[0].correlationId, { exact:true })).toBeVisible()
    for (const kind of ['raw','canonical','rejections','receipt']) {
      await inspect.getByRole('button', { name: 'Inspect ' + kind }).press('Enter')
      await expect(inspect.locator('pre[aria-label="' + kind + ' evidence"]')).toBeVisible()
    }
    const delivered = confirmed.find(row => row.syncId === latest[0].syncId)
    assert.ok(delivered?.deliveryId)
    await expect(inspect.locator('pre[aria-label="receipt evidence"]')).toContainText(delivered.deliveryId)
    const refreshed = inspect.waitForResponse(response => {
      const url = new URL(response.url())
      return url.pathname === runs + '/' + latest[0].syncId && url.searchParams.get('partnerCode') === 'oem-a'
    })
    await inspect.getByRole('button', { name:'Refresh details' }).click()
    assert.equal((await refreshed).status(), 200)
    await expect(inspect.locator('pre')).toHaveCount(0)
    await expect(inspect.getByText(latest[0].correlationId, { exact:true })).toBeVisible()
    await inspect.getByRole('link', { name:'Back to run history' }).click()
    await expect(inspect).toHaveURL(initialUrl)
    await inspect.close()
    await history.goto(origin + '/runs?partnerCode=oem-b')
    await expect(history.getByRole('alert')).toContainText('Access denied')
    await expect(history.getByRole('table')).toHaveCount(0)
    await history.close()
    await button('Disable supplier').click()
    await expect(page.getByText('Disabled', { exact: true })).toBeVisible()
    await expect(button('Sync now')).toBeDisabled()
    await page.reload()
    await expect(button('Sync now')).toBeDisabled()
    await page.setViewportSize({ width: 320, height: 720 })
    assert.equal(await page.evaluate(() => document.documentElement.scrollWidth), 320)
    console.error('Scoped Chrome list, denied 403s, search, lost reply, replay, new sync and settings verified')
    process.stdout.write(JSON.stringify(attempts))
  } finally {
    await browser.close()
  }
} finally {
  await vite.close()
}
