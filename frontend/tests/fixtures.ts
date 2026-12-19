export const price = '12345678901234567890.12345678'
export const row = {
  inventoryId: 1, partnerCode: 'oem-a', sku: '001', warehouseCode: 'MEL',
  availableQuantity: 0, description: null, unitPrice: 129.99, unitPriceText: '129.99',
  currencyCode: 'AUD', sourceUpdatedAtUtc: null, observedAtUtc: '2026-12-17T05:00:00.1234567Z',
  updatedAtUtc: '2026-12-17T06:00:00Z',
}

export const page = { items: [row], totalCount: 1, totalPages: 1, page: 1, pageSize: 1 }
export const empty = { ...page, items: [], totalCount: 0, totalPages: 0 }

export function reply(init: RequestInit, data: unknown, status = 200) {
  const headers = new Headers(init.headers)
  const correlationId = headers.get('X-Correlation-ID')
  return new Response(typeof data === 'string' ? data : JSON.stringify(data), {
    status,
    headers: { 'Content-Type': 'application/json; charset=utf-8', 'X-Correlation-ID': correlationId! },
  })
}
