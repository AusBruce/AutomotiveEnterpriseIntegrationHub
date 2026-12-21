// Private test fixture. The application never receives the delegated credentials.
import assert from 'node:assert/strict'
import { text } from 'node:stream/consumers'
import { chromium, expect } from '@playwright/test'
import { createServer } from 'vite'

const { port, reader, manager } = JSON.parse(await text(process.stdin))
const origin = 'http://127.0.0.1:5173'
const directory = '/api/v1/operations/suppliers'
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
    async function session(token) {
      const page = await browser.newPage()
      page.setDefaultTimeout(20_000)
      await page.route(origin + '/api/**', async route => {
        const request = route.request()
        const url = new URL(request.url())
        const method = request.method()
        const headers = request.headers()
        assert.ok(!headers.authorization && !headers.cookie)
        assert.ok((method === 'GET' && url.pathname === directory) ||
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
