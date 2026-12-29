import { test, expect } from '@playwright/test'
import { mixed,emptyOverview } from './overviewFixture'

test('011G TC01–06 aggregate, keyboard drill-down, scoped refresh and denial',async({page},info)=>{
  await page.setViewportSize({width:1440,height:1050})
  const reads:string[]=[]
  await page.route('**/api/**',async route=>{
    const req=route.request()
    const url=new URL(req.url())
    expect(req.method()).toBe('GET')
    const headers={'X-Correlation-ID':req.headers()['x-correlation-id']!}
    if (url.pathname==='/api/v1/operations/overview') {
      reads.push(url.search)
      if (url.search==='?partnerCode=oem-b') return route.fulfill({status:403,headers,json:{}})
      return route.fulfill({headers,json:url.search?emptyOverview:mixed})
    }
    expect(url.pathname.startsWith('/api/v1/operations/runs')).toBe(true)
    return route.fulfill({status:404,headers,json:{}})
  })
  await page.goto('/')
  await page.getByRole('navigation').getByRole('link',{name:'Dashboard'}).press('Enter')
  await expect(page.getByRole('heading',{level:1})).toBeFocused()
  await expect(page.getByText('128',{exact:true})).toBeVisible()
  expect(await page.locator('nav a').evaluateAll(links=>new Set(links.map(link=>link.getBoundingClientRect().top)).size)).toBe(1)
  await page.screenshot({path:info.outputPath('dashboard.png'),fullPage:true})
  for (const [name,query] of [['Pending 6','deliveryState=pending'],['Permanent failure 2','deliveryState=failed_permanent'],
    ['Failed 5','ingestionStatus=failed']] as const) {
    await page.getByRole('link',{name,exact:true}).press('Enter')
    await expect(page).toHaveURL('/runs?'+query)
    await page.goBack()
  }
  const row=mixed.recentRuns[0]!
  await page.getByRole('link',{name:row.syncId}).press('Enter')
  await expect(page).toHaveURL('/runs/'+row.syncId+'?partnerCode=oem-a')
  await page.goBack()
  await page.getByLabel('Partner scope').selectOption('oem-a')
  await expect(page.getByText('No runs in this scope')).toBeVisible()
  await expect(page.getByRole('link',{name:'Pending 0',exact:true})).toHaveAttribute('href','/runs?partnerCode=oem-a&deliveryState=pending')
  await page.getByRole('button',{name:'Refresh'}).press('Enter')
  await expect.poll(()=>reads.slice(-2)).toEqual(['?partnerCode=oem-a','?partnerCode=oem-a'])
  await page.getByLabel('Partner scope').selectOption('oem-b')
  await expect(page.getByRole('alert')).toContainText('Access denied')
  await expect(page.getByRole('table')).toHaveCount(0)
  await page.getByLabel('Partner scope').selectOption('')
  await expect(page.getByRole('table')).toBeVisible()
  await page.setViewportSize({width:320,height:740})
  expect(await page.evaluate(()=>document.documentElement.scrollWidth)).toBe(320)
})
