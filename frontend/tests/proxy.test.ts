import { it, expect } from 'vitest'
import { allowRead } from '../devProxy'

const path = '/api/v1/operations/supplier-inventory?page=1&pageSize=1'
it('TC07 permits only the local inventory read, never an override or a write', () => {
  expect(allowRead('GET', path, '127.0.0.1:5173')).toBe(true)
  expect(allowRead('GET', path, 'external.example')).toBe(false)
  expect(allowRead('POST', path, '127.0.0.1:5173')).toBe(false)
  for (const other of ['/api/health', '/api/v1/suppliers', '/api/v1/operations/../suppliers',
    path + '&url=https://example.org', path + '&page=2', '//other.example' + path]) {
    expect(allowRead('GET', other, '127.0.0.1:5173')).toBe(false)
  }
})
