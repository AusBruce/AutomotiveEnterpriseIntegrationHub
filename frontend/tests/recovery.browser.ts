import { expect, test } from '@playwright/test'
import { detail } from './detailFixture'
import { run } from './supplierFixtures'

test('011F TC03/04/06/07 keyboard reconciliation, cancellation and refreshed receipt', async ({ page }, info) => {
  const root = '/api/v1/operations/'
  const path = root+'deliveries/'+run.deliveryId
  const waiting = { ...detail.delivery, deliveryState:'confirmation_unknown', receiptSummary:null,
    autoEnabled:false, attempt:4, automaticCycles:3, nextEligibleAtUtc:run.acceptedAtUtc, code:'lookup_unavailable' }
  let posts = 0
  await page.setViewportSize({width:1360,height:1000})
  await page.route('**/api/**', async route=>{
    const req = route.request()
    const url = new URL(req.url())
    expect(url.origin).toBe('http://127.0.0.1:5173')
    const headers = {'X-Correlation-ID':req.headers()['x-correlation-id']!}
    if (url.pathname === root+'runs') {
      const items = posts ? [] : [run]
      return route.fulfill({headers,json:{items,totalCount:items.length,totalPages:items.length,page:1,pageSize:10}})
    }
    expect(url.search).toBe('?partnerCode=oem-a')
    if (req.method()==='POST') {
      expect(url.pathname).toBe(path+'/recoveries')
      expect(req.postDataJSON().expectedAttempt).toBe(4)
      posts++
      return route.fulfill({headers,json:{...req.postDataJSON(),partnerCode:'oem-a',syncId:run.syncId,
        deliveryId:run.deliveryId,grantedAtUtc:run.acceptedAtUtc,outcome:'granted'}})
    }
    expect(url.pathname).toBe(path)
    return route.fulfill({headers,json:posts ? {...detail.delivery,attempt:5,automaticCycles:3,autoEnabled:false} : waiting})
  })
  await page.goto('/')
  await page.getByRole('navigation').getByRole('link',{name:'Failed deliveries'}).press('Enter')
  const open = page.getByRole('button',{name:'Reconcile',exact:true})
  await expect(open).toBeVisible()
  await page.screenshot({path:info.outputPath('failed-deliveries.png'),fullPage:true})
  await open.press('Enter')
  await expect(page.getByRole('button',{name:'Cancel'})).toBeFocused()
  await page.keyboard.press('Escape')
  await expect(open).toBeFocused()
  expect(posts).toBe(0)
  await open.press('Enter')
  await page.keyboard.press('Tab')
  await page.keyboard.press('Enter')
  await expect(page.getByText('Delivery confirmed')).toBeVisible()
  await expect(page.getByText('No stock changes.')).toBeVisible()
  await expect(page.getByRole('link',{name:run.syncId})).toHaveAttribute('href','/runs/'+run.syncId+'?partnerCode=oem-a')
  expect(posts).toBe(1)
  await page.screenshot({path:info.outputPath('recovery-receipt.png'),fullPage:true})
  await page.setViewportSize({width:320,height:700})
  expect(await page.evaluate(()=>document.documentElement.scrollWidth)).toBe(320)
})
