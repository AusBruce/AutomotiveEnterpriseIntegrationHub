import { test, expect } from '@playwright/test'

test('TC02 TC07 keyboard, denied request, browser history and direct navigation', async ({ page }) => {
  const requests: string[] = []
  page.on('request', req => requests.push(req.url()))
  await page.route('**/api/**', async route => {
    const request = route.request()
    expect(request.method()).toBe('GET')
    expect(request.headers()).not.toHaveProperty('authorization')
    expect(request.headers()).not.toHaveProperty('cookie')
    const correlationId = request.headers()['x-correlation-id']!
    await route.fulfill({ status: 403, headers: { 'X-Correlation-ID': correlationId },
      json: { code: 'forbidden', message: 'SYNTHETIC_PRIVATE', correlationId } })
  })
  await page.goto('/')
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Operations workspace')
  await page.keyboard.press('Tab')
  await expect(page.getByText('Skip to content')).toBeFocused()
  await page.keyboard.press('Tab')
  await expect(page.getByRole('link', { name: 'Workspace' })).toBeFocused()
  await page.keyboard.press('Tab')
  await page.keyboard.press('Enter')
  await expect(page.getByRole('alert')).toContainText('Access denied')
  await expect(page.locator('body')).not.toContainText('SYNTHETIC_PRIVATE')
  await expect(page.getByRole('heading', { level: 1 })).toBeFocused()
  await page.goBack()
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Operations workspace')
  await page.goForward()
  await expect(page.getByRole('alert')).toContainText('Access denied')
  await page.goto('/connection')
  await expect(page.getByRole('alert')).toContainText('Access denied')
  expect(requests.every(url => new URL(url).origin === 'http://127.0.0.1:5173')).toBe(true)
  const api = requests.filter(url => url.includes('/api/'))
  expect(api.length).toBeGreaterThan(0)
  expect(new Set(api)).toEqual(new Set(['http://127.0.0.1:5173/api/v1/operations/supplier-inventory?page=1&pageSize=1']))
})

test('TC02 mobile navigation and unknown routes do not overflow', async ({ page }) => {
  await page.setViewportSize({ width: 320, height: 700 })
  await page.goto('/unknown/route')
  await page.getByRole('link', { name: 'Back to workspace' }).click()
  await expect(page.getByRole('link', { name: 'Failed deliveries' })).toHaveCount(2)
  await expect(page.getByRole('link', { name: 'Manage suppliers' })).toHaveAttribute('href', '/suppliers')
  await expect(page.getByRole('link', { name: 'Supplier inventory' })).toHaveAttribute('href', '/inventory')
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBe(320)
})

test('TC07 production preview never requests local data', async ({ page }) => {
  const requests: string[] = []
  page.on('request', req => requests.push(req.url()))
  await page.goto('http://127.0.0.1:4173/connection')
  await expect(page.getByText('Local access disabled')).toBeVisible()
  await page.goto('http://127.0.0.1:4173/inventory')
  await expect(page.getByText('Local access disabled')).toBeVisible()
  await page.goto('http://127.0.0.1:4173/suppliers')
  await expect(page.getByText('Local access disabled')).toBeVisible()
  expect(requests.filter(url => url.includes('/api/'))).toHaveLength(0)
})

test('011B TC06 keyboard entry, filter submission and retry keep feedback accessible', async ({ page }) => {
  let denied = true
  await page.route('**/api/**', async route => {
    const id = route.request().headers()['x-correlation-id']!
    await route.fulfill({ status: denied ? 401 : 200, headers: { 'X-Correlation-ID': id },
      json: denied ? { code: 'unauthorized', message: 'SYNTHETIC_PRIVATE', correlationId: id }
        : { page: 1, pageSize: 25, totalPages: 0, totalCount: 0, items: [] } })
  })
  await page.goto('/')
  await page.getByRole('link', { name: 'Supplier inventory' }).press('Enter')
  await expect(page.getByRole('heading', { level: 1 })).toBeFocused()
  await expect(page.getByRole('alert')).toContainText('Authentication required')
  await expect(page.locator('body')).not.toContainText('SYNTHETIC_PRIVATE')
  denied = false
  await page.getByRole('button', { name: 'Retry' }).press('Enter')
  await expect(page.getByRole('status')).toHaveText('No matching inventory')
  const search = page.getByRole('searchbox', { name: 'SKU or description' })
  await search.fill('missing')
  await search.press('Enter')
  await expect(page).toHaveURL(/search=missing/)
  await expect(page.getByRole('region', { name: 'Inventory results' })).toBeFocused()
  await page.keyboard.press('Tab')
  await expect(page.getByRole('combobox', { name: 'Rows per page' })).toBeFocused()
})
