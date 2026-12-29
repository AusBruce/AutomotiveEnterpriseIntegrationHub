import { expect,test } from '@playwright/test'
import { detail } from './detailFixture'

test('011E TC02/04/07 inspect rejection by keyboard, refresh and reload direct URL',async({page})=>{
  const path='/runs/'+detail.syncId+'?partnerCode=oem-a'
  let reads=0
  await page.route('**/api/**',async route=>{
    const req=route.request(), url=new URL(req.url())
    expect(req.method()).toBe('GET')
    expect(url.searchParams.get('partnerCode')).toBe('oem-a')
    const rejection=url.pathname.endsWith('/artifacts/rejections')
    expect(url.pathname).toBe('/api/v1/operations/runs/'+detail.syncId+(rejection?'/artifacts/rejections':''))
    if (!rejection) reads++
    await route.fulfill({headers:{'X-Correlation-ID':req.headers()['x-correlation-id']!},json:rejection?
      {partnerCode:'oem-a',syncId:detail.syncId,deliveryId:detail.deliveryId,kind:'rejections',data:{page:1,pageSize:25,
        totalCount:1,totalPages:1,items:[{index:3,wireErrors:[],validationErrors:['MissingSku']}]}}:detail})
  })
  await page.goto(path)
  await page.getByRole('button',{name:'Inspect rejections'}).press('Enter')
  await expect(page.locator('pre')).toContainText('MissingSku')
  await expect(page.locator('pre')).toContainText('"index": 3')
  await page.screenshot({path:test.info().outputPath('details.png'),fullPage:true})
  await page.getByRole('button',{name:'Refresh details'}).click()
  await expect(page.getByText(detail.correlationId)).toBeVisible()
  await page.reload()
  await expect(page.getByText(detail.correlationId)).toBeVisible()
  expect(reads).toBe(3)
  expect(page.url()).toContain(path)
})

test('011E TC04/05 only fetch selected evidence and preserve malformed text and decimal precision', async ({page}) => {
  const base = '/api/v1/operations/runs/' + detail.syncId
  const observedAtUtc = detail.acceptedAtUtc
  const preview = '<img src=x onerror="window.alert(1)">{'
  const row = {partnerCode:'oem-a',sku:'SKU-1',locationCode:'A',availableQuantity:1,
    description:null,unitPrice:1.25,currencyCode:'AUD',sourceUpdatedAtUtc:null}
  const canonical = {sha256:'a'.repeat(64),observedAtUtc,counts:detail.counts,
    items:{page:1,pageSize:25,totalCount:2,totalPages:1,items:[row,{...row,sku:'SKU-2'}]}}
  const requests: string[] = []
  await page.route('**/api/**', async route => {
    const request = route.request()
    const resource = new URL(request.url()).pathname
    requests.push(resource)
    const kind = resource.endsWith('/raw') ? 'raw' : 'canonical'
    const data = kind === 'canonical' ? canonical :
      {sha256:'b'.repeat(64),byteLength:20000,text:preview,truncated:true,redacted:true}
    const body = resource === base ? {...detail,observedAtUtc} :
      {partnerCode:'oem-a',syncId:detail.syncId,deliveryId:detail.deliveryId,kind,data}
    await route.fulfill({headers:{'X-Correlation-ID':request.headers()['x-correlation-id']!},
      contentType:'application/json',body:JSON.stringify(body).replaceAll('"unitPrice":1.25','"unitPrice":1.250000000000000001')})
  })
  await page.goto('/runs/'+detail.syncId+'?partnerCode=oem-a')
  await expect(page.getByText(detail.correlationId)).toBeVisible()
  expect(requests).toEqual([base])
  await page.getByRole('button',{name:'Inspect raw'}).click()
  await expect(page.locator('pre')).toHaveText(preview)
  await expect(page.locator('pre img')).toHaveCount(0)
  await expect(page.getByText(/Truncated/)).toBeVisible()
  await page.getByRole('button',{name:'Inspect canonical'}).click()
  await expect(page.locator('pre[aria-label="canonical evidence"]')).toHaveText(
    JSON.stringify(canonical,null,2).replaceAll('"unitPrice": 1.25','"unitPrice": 1.250000000000000001'))
  expect(requests).toEqual([base,base+'/artifacts/raw',base+'/artifacts/canonical'])
})
