/// <reference types="vitest/config" />
import path from 'node:path'
import tailwindcss from '@tailwindcss/vite'
import react from '@vitejs/plugin-react'
import { defineConfig, loadEnv, type Plugin } from 'vite'
import { apiOriginFrom, developmentCsp, metaCsp, productionHeaders } from './security-headers.ts'

const DEV_PORT = 5173

/** Adds the production CSP as a <meta> tag to the built index.html. */
function cspMetaTag(content: string): Plugin {
  return {
    name: 'eventflow-csp-meta',
    apply: 'build',
    transformIndexHtml: () => [
      { tag: 'meta', attrs: { 'http-equiv': 'Content-Security-Policy', content }, injectTo: 'head-prepend' },
    ],
  }
}

// https://vite.dev/config/
export default defineConfig(({ mode }) => {
  const env = loadEnv(mode, process.cwd(), 'VITE_')
  const apiOrigin = apiOriginFrom(env.VITE_API_BASE_URL)

  return {
    plugins: [react(), tailwindcss(), cspMetaTag(metaCsp({ apiOrigin }))],
    resolve: {
      alias: {
        '@': path.resolve(import.meta.dirname, './src'),
      },
    },
    build: {
      // Never inline assets as data: URLs (fonts would then need font-src data:).
      assetsInlineLimit: 0,
      rolldownOptions: {
        output: {
          // Long-lived vendor chunks: they change less often than app code and keep each chunk small.
          codeSplitting: {
            groups: [
              {
                name: 'react',
                test: /node_modules[\\/](react|react-dom|react-router|react-router-dom|scheduler)[\\/]/,
              },
              { name: 'forms', test: /node_modules[\\/](zod|react-hook-form|@hookform)[\\/]/ },
              { name: 'radix', test: /node_modules[\\/](radix-ui|@radix-ui|@floating-ui)[\\/]/ },
              // Portal-only libraries: the public pages never load them.
              { name: 'signalr', test: /node_modules[\\/]@microsoft[\\/]signalr[\\/]/ },
              { name: 'qrcode', test: /node_modules[\\/](qrcode|dijkstrajs|pngjs|encode-utf8)[\\/]/ },
              // Recharts and what only it uses: loaded with the organizer dashboard's charts, nowhere else.
              {
                name: 'charts',
                test: /node_modules[\\/](recharts|victory-vendor|d3-[a-z-]+|internmap|@reduxjs|redux|redux-thunk|react-redux|reselect|immer|es-toolkit|decimal\.js-light|eventemitter3)[\\/]/,
              },
              { name: 'vendor', test: /node_modules[\\/]/ },
            ],
          },
        },
      },
    },
    server: {
      // Tests read docs/DATABASE_DESIGN.md (src/test/roles.test.ts), which is outside the project root. Only
      // Vitest gets the extra folder; the dev server keeps Vite's default allow list.
      ...(process.env.VITEST ? { fs: { allow: ['.', '../docs'] } } : {}),
      port: DEV_PORT,
      strictPort: true,
      headers: {
        'Content-Security-Policy': developmentCsp({
          apiOrigin,
          devServerOrigin: `http://localhost:${String(DEV_PORT)}`,
        }),
      },
    },
    preview: {
      headers: productionHeaders({ apiOrigin }),
    },
    test: {
      environment: 'jsdom',
      globals: true,
      // The big organizer pages take 2-4 s to render under coverage or a loaded CI runner; 5 s was a flake budget of zero.
      testTimeout: 20000,
      include: ['src/**/*.test.{ts,tsx}'],
      setupFiles: ['./src/test/setup.ts'],
      css: { include: [/src[\\/]index\.css/] },
      env: { VITE_API_BASE_URL: 'http://localhost:5000' },
      coverage: {
        provider: 'v8',
        include: ['src/**/*.{ts,tsx}'],
        exclude: ['src/**/*.test.{ts,tsx}', 'src/test/**', 'src/lib/api/schema.d.ts', 'src/main.tsx'],
        reporter: ['text-summary', 'json-summary'],
        // Floors under the Phase 18 measurement (see docs/TEST_REPORT.md); raise them, never lower them to pass.
        thresholds: { lines: 70, statements: 70, functions: 65, branches: 58 },
      },
    },
  }
})
