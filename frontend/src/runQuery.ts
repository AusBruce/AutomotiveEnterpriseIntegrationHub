import { queryOptions } from '@tanstack/react-query'
import { z } from 'zod'
import { integer, paging } from './inventoryParams'
import { send } from './operationRequest'
import { OperationsError } from './operations'
import { run, runsPath, serializeRuns, utcKey, type RunParams } from './runParams'

const page = z.strictObject({
  ...paging, items: z.array(run).max(100), totalCount: integer, totalPages: integer,
})

export function runQuery(scope: string, params: RunParams) {
  const { pageSize, partnerCode, ingestionStatus, deliveryState, fromUtc, toUtc } = params
  return queryOptions({
    queryKey: ['operations', 'v1', scope, 'runs', params],
    queryFn: async ({ signal }) => {
      const { body } = await send(runsPath + '?' + serializeRuns(params), { method: 'GET', signal })
      const data = page.safeParse(body).data
      const offset = (params.page - 1) * pageSize
      if (!data || data.page !== params.page || data.pageSize !== pageSize ||
        data.totalPages !== Math.ceil(data.totalCount / pageSize) ||
        data.items.length !== Math.min(pageSize, Math.max(0, data.totalCount - offset)) ||
        new Set(data.items.map(r => r.partnerCode + r.syncId)).size !== data.items.length ||
        data.items.some(r => (partnerCode && partnerCode !== r.partnerCode) ||
          (ingestionStatus && ingestionStatus !== r.ingestionStatus) ||
          (deliveryState && deliveryState !== r.deliveryState) ||
          (fromUtc && utcKey(r.acceptedAtUtc) < utcKey(fromUtc)) ||
          (toUtc && utcKey(r.acceptedAtUtc) >= utcKey(toUtc))))
        throw new OperationsError('invalid')
      return data
    },
  })
}
