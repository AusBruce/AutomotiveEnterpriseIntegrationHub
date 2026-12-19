import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'
import { allowRead, localHost, localPort } from './devProxy.ts'

export default defineConfig({
  plugins: [react()],
  envDir: false,
  envPrefix: [],
  publicDir: false,
  server: {
    host: localHost, port: localPort, strictPort: true, cors: false,
    fs: { allow: ['.'] },
    proxy: {
      '/api/': {
        target: 'http://127.0.0.1:7006',
        changeOrigin: true,
        followRedirects: false,
        proxyTimeout: 12_000,
        bypass(req) {
          if (!allowRead(req.method, req.url, req.headers.host)) return false
          delete req.headers.cookie
          delete req.headers.authorization
          delete req.headers['proxy-authorization']
        },
      },
    },
  },
  preview: { host: localHost, strictPort: true, cors: false, proxy: {} },
})
