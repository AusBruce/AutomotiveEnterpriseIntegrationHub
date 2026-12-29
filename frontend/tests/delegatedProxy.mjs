import { createServer } from 'vite'

export async function delegatedProxy(port, pending) {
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
  return vite
}
