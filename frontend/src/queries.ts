import { QueryClient, queryOptions } from '@tanstack/react-query'
import { inventory, type InventoryRequest } from './operations'

export function createCache() {
  return new QueryClient({
    defaultOptions: {
      // A loopback host can be reachable with no internet connection.
      queries: { networkMode: 'always', staleTime: 30_000, retry: false, refetchOnWindowFocus: false },
      mutations: { retry: false },
    },
  })
}

export function inventoryQuery(scope: string, params: InventoryRequest) {
  return queryOptions({
    queryKey: ['operations', 'v1', scope, 'supplier-inventory', params] as const,
    queryFn: ({ signal }) => inventory(params, signal),
  })
}
