// Test driver only. The browser makes the normal same-origin GET. Only this
// isolated page's request IDs may receive the fixture's delegated read role.
import assert from 'node:assert/strict'
import { createInterface } from 'node:readline'
import { chromium, expect } from '@playwright/test'
import { createServer } from 'vite'

const lines = createInterface({ input: process.stdin })[Symbol.asyncIterator]()
const receive = async () => JSON.parse((await lines.next()).value)
const { port, reader } = await receive()
const inspect = process.argv.includes('--inspect')
const pending = new Set()
const origin = 'http://127.0.0.1:5173'
const path = '/api/v1/operations/supplier-inventory'
const vite = await createServer({
  logLevel: 'error',
  server: {
    proxy: {
      '/api/': {
        target: 'http://127.0.0.1:' + port,
        configure(proxy) {
          proxy.on('proxyReq', (outgoing, request) => {
            if (request.method === 'GET' && request.url.startsWith(path + '?') &&
                pending.delete(request.headers['x-correlation-id'])) {
              outgoing.setHeader('Authorization', 'Bearer ' + reader)
            }
          })
        },
      },
    },
  },
})
await vite.listen()
try {
  const browser = await chromium.launch({ channel: 'chrome', headless: !inspect })
  try {
    const page = await browser.newPage({ viewport: { width: 1360, height: 900 } })
    page.setDefaultTimeout(15_000)
    const anonymous = await page.request.get(origin + path + '?page=1&pageSize=1')
    assert.equal(anonymous.status(), 401)
    await page.route(origin + '/api/**', async route => {
      const req = route.request()
      assert.equal(new URL(req.url()).pathname, path)
      assert.equal(req.method(), 'GET')
      assert.equal(req.headers().authorization, undefined)
      const correlation = req.headers()['x-correlation-id']
      assert.match(correlation, /^[a-f0-9-]{36}$/)
      pending.add(correlation)
      await route.continue()
    })
    const table = page.getByRole('table')
    const rows = table.locator('tbody tr')
    const button = name => page.getByRole('button', { name, exact: true })
    const brake = rows.filter({ hasText: 'oem-a' }).filter({ hasText: 'BRK-001' }).filter({ hasText: 'MEL' })
    async function quantity(expected, trigger) {
      const response = page.waitForResponse(r => r.url().startsWith(origin + path + '?'))
      await trigger()
      const result = await response
      assert.equal(result.status(), 200)
      const records = (await result.json()).items.filter(i =>
        i.partnerCode === 'oem-a' && i.sku === 'BRK-001' && i.warehouseCode === 'MEL')
      assert.deepEqual(records.map(i => i.availableQuantity), [expected])
      await expect(brake.getByRole('cell', { name: String(expected), exact: true })).toHaveCount(1)
      await expect(brake.getByText('80', { exact: true })).toHaveCount(0)
      await expect(page.getByText(/delivered/i)).toHaveCount(0)
    }

    await quantity(30, () => page.goto(origin + '/inventory?pageSize=2&sort=availableQuantity&direction=desc'))
    await expect(page.getByText('Page 1 of 3')).toBeVisible()
    await button('Next page').click()
    await expect(page.getByText('Page 2 of 3')).toBeVisible()
    await expect(rows.locator('.quantity')).toHaveText(['10', '2'])
    await page.getByLabel('Rows per page').selectOption('10')
    await expect(rows).toHaveCount(5)
    await expect(rows.filter({ hasText: 'BRK-001' })).toHaveCount(3)
    await expect(rows.locator('strong:not(.quantity)')).toHaveText(['BRK-001', 'BRK-001', 'BRK-001', '00AB', '00ab'])
    await button('Sort by Available').press('Enter')
    await expect(rows.locator('.quantity')).toHaveText(['2', '2', '10', '30', '45'])
    await expect(table.locator('th[aria-sort=ascending]')).toHaveText(/Available/)
    await page.getByRole('combobox', { name: 'Supplier', exact: true }).selectOption('oem-a')
    await page.getByLabel('Warehouse', { exact: true }).fill('per')
    await page.getByLabel('SKU or description').fill('100%_ &')
    const filtered = page.waitForResponse(r => r.url().startsWith(origin + path + '?'))
    await page.getByLabel('SKU or description').press('Enter')
    await expect(rows).toHaveCount(1)
    await expect(rows.getByText('00ab', { exact: true })).toBeVisible()
    const url = new URL(page.url())
    const result = await filtered
    assert.equal(new URL(result.url()).search, url.search)
    assert.equal((await result.json()).totalCount, 1)
    assert.equal(url.searchParams.get('partnerCode'), 'oem-a')
    assert.equal(url.searchParams.get('search'), '100%_ &')
    assert.equal(url.searchParams.get('warehouseCode'), 'PER')
    assert.equal(url.searchParams.get('page'), '1')
    await page.goBack()
    await expect(rows).toHaveCount(5)
    await expect(page.getByLabel('SKU or description')).toHaveValue('')
    await page.setViewportSize({ width: 320, height: 700 })
    assert.equal(await page.evaluate(() => document.documentElement.scrollWidth), 320)
    await page.setViewportSize({ width: 1360, height: 900 })
    console.log('seeded')

    assert.equal((await receive()).stage, 'pending')
    await quantity(30, () => button('Refresh').click())
    console.log('pending')

    assert.equal((await receive()).stage, 'confirmed')
    await quantity(50, () => button('Refresh').click())
    await expect(brake.getByText('129.99 AUD')).toBeVisible()
    await quantity(50, () => page.reload())
    console.error('Chrome verified 30 → 30 pending → 50 confirmed → 50 after reload')
    if (inspect) {
      console.error('Close this page to finish the synthetic session.')
      await page.waitForEvent('close', { timeout: 0 })
    }
    console.log('confirmed')
  } finally {
    await browser.close()
  }
} finally {
  await vite.close()
  process.stdin.destroy()
}
